using AMBackup.Core.Backup;
using AMBackup.Core.Restore;
using AMBackup.Core.Wording;
using AMBackup.Tests.Support;

namespace AMBackup.Tests.Restore;

public sealed class RestoreTests : IDisposable
{
    private static readonly DateTimeOffset Day1 = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Day2 = Day1.AddDays(1);
    private static readonly DateTimeOffset Day3 = Day1.AddDays(2);

    private readonly TempDirectory _temp = new();
    private readonly MemoryLog _log = new();

    public void Dispose() => _temp.Dispose();

    private BackupDrive Drive => new(_temp.Combine("USB") + Path.DirectorySeparatorChar, "USB drive", 10_000_000_000, 16_000_000_000, "exFAT", true);

    private SourceFolder Desktop => new(FolderKind.Desktop, "Desktop", _temp.Combine("PC", "Desktop"), false);

    private string Write(string name, string content)
    {
        var path = Path.Combine([Desktop.Path, .. name.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private async Task BackUp(DateTimeOffset when, bool pro = true)
    {
        Directory.CreateDirectory(_temp.Combine("USB"));
        var scan = new FolderScanner(_log).Scan(Desktop);
        var result = await new BackupWriter(_log, false).RunAsync(new BackupRequest(Drive, [scan], "KITCHEN-PC", "jo", when, KeepOlderVersions: pro), null, default);
        Assert.Equal(BackupOutcome.Done, result.Outcome);
    }

    private FoundBackup Found() => Assert.Single(BackupCatalogue.Find([Drive], _log));

    private Task<RestoreResult> Restore(IReadOnlyList<RestorableFile> files, RestoreDestination destination = RestoreDestination.WhereTheyWere, bool dryRun = false) =>
        new RestoreWriter(_log, dryRun).RunAsync(
            new RestoreRequest(Found(), files, destination, [Desktop], _temp.Combine("PC", "Desktop"), Day3.AddHours(1)), null, default);

    [Fact]
    public async Task Finds_the_backup_on_the_drive()
    {
        Directory.CreateDirectory(Desktop.Path);
        Write("a.txt", "a");
        await BackUp(Day1);

        var found = Found();

        Assert.Equal("KITCHEN-PC", found.Details.PcName);
        Assert.Equal("jo", found.Details.UserName);
        Assert.Contains("jo on KITCHEN-PC", RestoreText.BackupSummary(found, Day2));
    }

    [Fact]
    public void A_drive_with_no_backup_has_none()
    {
        Directory.CreateDirectory(_temp.Combine("USB"));

        Assert.Empty(BackupCatalogue.Find([Drive], _log));
    }

    [Fact]
    public async Task Each_date_shows_the_files_as_they_were_then()
    {
        var letter = Write("letter.txt", "day 1");
        await BackUp(Day1);
        File.WriteAllText(letter, "day 2 words");
        Write("new.txt", "new on day 2");
        await BackUp(Day2);
        File.WriteAllText(letter, "day 3, the last words");
        await BackUp(Day3);
        var found = Found();

        var points = BackupCatalogue.Points(found.Details);

        Assert.Equal([null, Day2, Day1], points.Select(p => p.When));
        var newest = BackupCatalogue.FilesAt(found, points[0]);
        Assert.Equal("day 3, the last words", File.ReadAllText(Assert.Single(newest, f => f.Path == "letter.txt").Source));
        var onDay2 = BackupCatalogue.FilesAt(found, points[1]);
        Assert.Equal("day 2 words", File.ReadAllText(Assert.Single(onDay2, f => f.Path == "letter.txt").Source));
        Assert.Contains(onDay2, f => f.Path == "new.txt");
        var onDay1 = BackupCatalogue.FilesAt(found, points[2]);
        Assert.Equal("day 1", File.ReadAllText(Assert.Single(onDay1).Source));
    }

    [Fact]
    public async Task A_deleted_file_comes_back_under_its_own_name()
    {
        var photo = Write("Holiday/beach.jpg", "sand");
        await BackUp(Day1);
        File.Delete(photo);
        await BackUp(Day2);
        var file = Assert.Single(BackupCatalogue.FilesAt(Found(), new RestorePoint(null)));
        Assert.False(file.OnPc);

        var result = await Restore([file]);

        Assert.Equal(RestoreOutcome.Done, result.Outcome);
        Assert.Equal("sand", File.ReadAllText(photo));
        Assert.Equal(photo, Assert.Single(result.Restored).Target);
    }

    [Fact]
    public async Task Never_replaces_a_file_on_the_PC()
    {
        var letter = Write("letter.txt", "old words");
        await BackUp(Day1);
        File.WriteAllText(letter, "new words");
        Write("letter (restored).txt", "an earlier restore");

        var result = await Restore(BackupCatalogue.FilesAt(Found(), new RestorePoint(null)));

        Assert.Equal("new words", File.ReadAllText(letter));
        Assert.Equal("an earlier restore", File.ReadAllText(Path.Combine(Desktop.Path, "letter (restored).txt")));
        Assert.Equal("old words", File.ReadAllText(Path.Combine(Desktop.Path, "letter (restored 2).txt")));
        Assert.Contains("(restored)", RestoreText.ResultBody(result));
    }

    [Fact]
    public async Task Can_put_files_in_a_new_folder_on_the_Desktop()
    {
        Write("Letters/gas.txt", "bill");
        await BackUp(Day1);

        var result = await Restore(BackupCatalogue.FilesAt(Found(), new RestorePoint(null)), RestoreDestination.NewFolderOnDesktop);

        Assert.Equal(_temp.Combine("PC", "Desktop", "Restored files 2026-12-03 1100"), result.Folder);
        Assert.Equal("bill", File.ReadAllText(Path.Combine(result.Folder!, "Desktop", "Letters", "gas.txt")));
    }

    [Fact]
    public async Task A_damaged_copy_in_the_backup_is_caught_and_not_put_back()
    {
        var letter = Write("letter.txt", "good");
        await BackUp(Day1);
        File.Delete(letter);
        var file = Assert.Single(BackupCatalogue.FilesAt(Found(), new RestorePoint(null)));
        File.WriteAllText(file.Source, "BAD!");

        var result = await Restore([file]);

        Assert.Equal(RestoreOutcome.DoneWithProblems, result.Outcome);
        Assert.Equal(RestoreText.ProblemDamaged, Assert.Single(result.Problems).Reason);
        Assert.False(File.Exists(letter));
        Assert.Empty(Directory.GetFiles(Desktop.Path, "*.partial"));
    }

    [Fact]
    public async Task Getting_files_back_never_changes_the_backup()
    {
        Write("letter.txt", "words");
        await BackUp(Day1);
        var before = File.ReadAllText(BackupStore.DetailsPath(Found().PcFolder));

        await Restore(BackupCatalogue.FilesAt(Found(), new RestorePoint(null)), RestoreDestination.NewFolderOnDesktop);

        Assert.Equal(before, File.ReadAllText(BackupStore.DetailsPath(Found().PcFolder)));
    }

    [Fact]
    public async Task Test_mode_puts_nothing_back()
    {
        var letter = Write("letter.txt", "words");
        await BackUp(Day1);
        File.Delete(letter);

        var result = await Restore(BackupCatalogue.FilesAt(Found(), new RestorePoint(null)), dryRun: true);

        Assert.True(result.DryRun);
        Assert.False(File.Exists(letter));
    }

    [Fact]
    public void The_wording_passes_the_rules()
    {
        var drive = new BackupDrive(@"E:\", "SANDISK", 1, 2, "NTFS", true);
        var details = new BackupDetails
        {
            AppVersion = "1", PcName = "PC", UserName = "jo", FirstBackup = Day1, LastBackup = Day2, LastBackupComplete = true, Folders = [], Files = [],
        };
        var file = new RestorableFile("Desktop", "a.txt", 10, "x", DateTime.UtcNow, Day1, "s", false);
        var texts = new List<string>
        {
            RestoreText.BackupSummary(new FoundBackup(drive, "x", details), Day3),
            RestoreText.PointName(new RestorePoint(null)),
            RestoreText.PointName(new RestorePoint(Day1)),
            RestoreText.FileSummary(file),
            RestoreText.Shown(500, 2000),
            RestoreText.Chosen(0, 0),
            RestoreText.Chosen(3, 3000),
            RestoreText.ProblemNoFolder("Music"),
            RestoreText.Progress(new RestoreProgress(1, 3, "a.txt")),
        };
        foreach (var destination in Enum.GetValues<RestoreDestination>())
        {
            texts.Add(RestoreText.ConfirmBody(3, destination));
        }

        foreach (var outcome in Enum.GetValues<RestoreOutcome>())
        {
            texts.Add(RestoreText.ResultHeading(outcome));
            texts.Add(RestoreText.ResultBody(new RestoreResult(outcome, [new RestoredFile(file, "a (restored).txt")], [new FileProblem("Desktop", "b", RestoreText.ProblemDamaged)], null, false)));
        }

        foreach (var text in texts)
        {
            Assert.True(WordingRules.Passes(text), $"\"{text}\" -> {string.Join(", ", WordingRules.Check(text))}");
        }
    }
}
