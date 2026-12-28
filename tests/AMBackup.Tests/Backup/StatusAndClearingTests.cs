using AMBackup.Core.Backup;
using AMBackup.Core.Status;
using AMBackup.Core.Wording;
using AMBackup.Tests.Support;

namespace AMBackup.Tests.Backup;

public sealed class StatusAndClearingTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory _temp = new();
    private readonly MemoryLog _log = new();

    public void Dispose() => _temp.Dispose();

    private static LastBackupNote Note(int daysAgo, bool complete = true) =>
        new(Now.AddDays(-daysAgo), complete, "SANDISK", @"E:\", 10_000_000_000, 32_000_000_000);

    [Theory]
    [InlineData(0, StatusLevel.Good)]
    [InlineData(7, StatusLevel.Good)]
    [InlineData(8, StatusLevel.DueSoon)]
    [InlineData(30, StatusLevel.DueSoon)]
    [InlineData(31, StatusLevel.Overdue)]
    public void Green_amber_or_red_by_how_long_ago(int daysAgo, StatusLevel expected) =>
        Assert.Equal(expected, StatusText.For(Note(daysAgo), Now).Level);

    [Fact]
    public void Never_backed_up_is_red_and_a_backup_that_did_not_finish_is_amber()
    {
        Assert.Equal(StatusLevel.Overdue, StatusText.For(null, Now).Level);
        Assert.Equal(StatusLevel.DueSoon, StatusText.For(Note(0, complete: false), Now).Level);
    }

    [Fact]
    public void The_note_is_saved_and_read_back()
    {
        Note(2).Save(_temp.Path, _log);

        Assert.Equal(Note(2), LastBackupNote.Load(_temp.Path, _log));
        Assert.Null(LastBackupNote.Load(_temp.Combine("missing"), _log));
    }

    [Fact]
    public void Status_wording_passes_the_rules()
    {
        foreach (var status in new[] { StatusText.For(null, Now), StatusText.For(Note(0), Now), StatusText.For(Note(20), Now), StatusText.For(Note(90), Now), StatusText.For(Note(1, false), Now) })
        {
            Assert.True(WordingRules.Passes(status.Heading), status.Heading);
            Assert.True(WordingRules.Passes(status.Detail), status.Detail);
        }
    }

    private static OlderVersion Version(string path, int daysAgo, long size) =>
        new("Desktop", path, size, "aa", DateTime.UtcNow, Now.AddDays(-daysAgo - 1), Now.AddDays(-daysAgo), Path.Combine("Older versions", $"day{daysAgo}", "Desktop", path));

    private static BackupDetails Details(params OlderVersion[] versions) => new()
    {
        AppVersion = "1", PcName = "PC", UserName = "jo", FirstBackup = Now, LastBackup = Now, LastBackupComplete = true,
        Folders = [], Files = [], OlderVersions = versions,
    };

    [Fact]
    public void Clearing_picks_the_oldest_older_copies_first_until_there_is_room()
    {
        var details = Details(Version("new.txt", 1, 100), Version("oldest.txt", 30, 100), Version("middle.txt", 10, 100));

        var plan = OlderVersionsCleaner.Plan(details, 150);

        Assert.Equal(["oldest.txt", "middle.txt"], plan.Versions.Select(v => v.Path));
        Assert.True(plan.IsEnough(150));
        Assert.False(OlderVersionsCleaner.Plan(details, 1000).IsEnough(1000));
        foreach (var text in new[] { BackupText.ClearOfferText(plan, 150), BackupText.ClearOfferText(plan, 1000), BackupText.ClearBody(plan) })
        {
            Assert.True(WordingRules.Passes(text), text);
        }
    }

    [Fact]
    public void Clearing_only_deletes_inside_Older_versions_and_updates_the_details_file()
    {
        var pc = _temp.Combine("PC");
        var old = Version("a.txt", 5, 3);
        var sneaky = old with { Path = "b.txt", Location = Path.Combine("Latest", "Desktop", "b.txt") };
        foreach (var v in new[] { old, sneaky })
        {
            var path = Path.Combine(pc, v.Location);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "abc");
        }

        var details = Details(old, sneaky);
        Directory.CreateDirectory(pc);
        BackupStore.SaveDetails(pc, details);

        var cleared = OlderVersionsCleaner.Clear(pc, details, new ClearingPlan([old, sneaky], 6), _log);

        Assert.Equal(1, cleared);
        Assert.False(File.Exists(Path.Combine(pc, old.Location)));
        Assert.True(File.Exists(Path.Combine(pc, sneaky.Location)));
        Assert.False(Directory.Exists(Path.Combine(pc, "Older versions", "day5")));
        Assert.Equal([sneaky], BackupStore.LoadDetails(pc, _log)!.OlderVersions);
    }
}
