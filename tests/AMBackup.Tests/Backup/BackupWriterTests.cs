using System.Security.Cryptography;
using AMBackup.Core.Backup;
using AMBackup.Tests.Support;

namespace AMBackup.Tests.Backup;

public sealed class BackupWriterTests : IDisposable
{
    private static readonly DateTimeOffset When = new(2026, 12, 27, 15, 30, 0, TimeSpan.Zero);

    private readonly TempDirectory _temp = new();
    private readonly MemoryLog _log = new();

    public BackupWriterTests()
    {
        Directory.CreateDirectory(_temp.Combine("PC"));
        Directory.CreateDirectory(_temp.Combine("USB"));
    }

    public void Dispose() => _temp.Dispose();

    private BackupDrive Drive => new(_temp.Combine("USB"), "USB drive", 10_000_000_000, 16_000_000_000, "exFAT", true);

    private string PcFolder => _temp.Combine("USB", BackupStore.RootFolderName, "KITCHEN-PC (jo)");

    private string Latest(params string[] parts) => Path.Combine([PcFolder, BackupStore.LatestFolderName, .. parts]);

    private string Write(string relative, string content)
    {
        var path = _temp.Combine(["PC", .. relative.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private FolderScan Scan(string name, FolderKind kind = FolderKind.Desktop) =>
        new FolderScanner(_log).Scan(new SourceFolder(kind, name, _temp.Combine("PC", name), false));

    private BackupRequest Request(params FolderScan[] scans) => new(Drive, scans, "KITCHEN-PC", "jo", When);

    private static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private BackupDetails Details() => BackupDetails.FromJson(File.ReadAllText(BackupStore.DetailsPath(PcFolder)))!;

    private Task<BackupResult> Run(BackupRequest request, bool dryRun = false, CancellationToken token = default) =>
        new BackupWriter(_log, dryRun).RunAsync(request, null, token);

    [Fact]
    public async Task The_first_backup_copies_every_file_into_the_Latest_folder()
    {
        Write("Desktop/letter.txt", "Dear Sam");
        Write("Desktop/Holiday/beach.jpg", "sand");
        Write("Documents/tax.pdf", "numbers");

        var result = await Run(Request(Scan("Desktop"), Scan("Documents", FolderKind.Documents)));

        Assert.Equal(BackupOutcome.Done, result.Outcome);
        Assert.Equal(PcFolder, result.BackupFolder);
        Assert.Equal("Dear Sam", File.ReadAllText(Latest("Desktop", "letter.txt")));
        Assert.Equal("sand", File.ReadAllText(Latest("Desktop", "Holiday", "beach.jpg")));
        Assert.Equal("numbers", File.ReadAllText(Latest("Documents", "tax.pdf")));
        Assert.Equal(3, result.FilesNew);
        Assert.Equal(0, result.FilesChanged);
        Assert.Empty(result.Problems);
        Assert.False(File.Exists(Path.Combine(PcFolder, BackupStore.NotFinishedFileName)));
        Assert.Empty(Directory.GetFiles(PcFolder, "*.partial", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Keeps_each_files_date()
    {
        var source = Write("Desktop/old.txt", "x");
        var date = new DateTime(2019, 5, 1, 9, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(source, date);

        await Run(Request(Scan("Desktop")));

        Assert.Equal(date, File.GetLastWriteTimeUtc(Latest("Desktop", "old.txt")));
    }

    [Fact]
    public async Task Never_changes_anything_on_the_PC()
    {
        var a = Write("Desktop/a.txt", "one");
        var b = Write("Desktop/Sub/b.txt", "two");
        var before = (Sha(a), File.GetLastWriteTimeUtc(a), Sha(b));

        await Run(Request(Scan("Desktop")));

        Assert.Equal(before, (Sha(a), File.GetLastWriteTimeUtc(a), Sha(b)));
        Assert.Equal(2, Directory.GetFiles(_temp.Combine("PC"), "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task Saves_a_details_file_with_every_files_fingerprint()
    {
        var letter = Write("Desktop/letter.txt", "Dear Sam");

        await Run(Request(Scan("Desktop")));

        var details = Details();
        Assert.True(details.LastBackupComplete);
        Assert.Equal(When, details.FirstBackup);
        Assert.Equal(When, details.LastCompleteBackup);
        Assert.Equal("KITCHEN-PC", details.PcName);
        var file = Assert.Single(details.Files);
        Assert.Equal(("Desktop", "letter.txt", Sha(letter), true), (file.Folder, file.Path, file.Sha256, file.OnPc));
        Assert.Equal(_temp.Combine("PC", "Desktop"), Assert.Single(details.Folders).OriginalPath);
        Assert.True(File.Exists(Path.Combine(PcFolder, BackupStore.ReadMeFileName)));
    }

    [Fact]
    public async Task The_next_backup_only_copies_new_and_changed_files()
    {
        Write("Desktop/same.txt", "same");
        var changing = Write("Desktop/letter.txt", "first draft");
        await Run(Request(Scan("Desktop")));
        // Marks the unchanged file's copy, keeping its size and date, to show it isn't copied again.
        var sameCopy = Latest("Desktop", "same.txt");
        var sameCopyTime = File.GetLastWriteTimeUtc(sameCopy);
        File.WriteAllText(sameCopy, "SAME");
        File.SetLastWriteTimeUtc(sameCopy, sameCopyTime);

        File.WriteAllText(changing, "second draft, longer");
        Write("Desktop/new.txt", "new");
        var later = Request(Scan("Desktop")) with { When = When.AddDays(1) };
        var result = await Run(later);

        Assert.Equal(BackupOutcome.Done, result.Outcome);
        Assert.Equal((1, 1, 1), (result.FilesNew, result.FilesChanged, result.FilesUnchanged));
        Assert.Equal("second draft, longer", File.ReadAllText(Latest("Desktop", "letter.txt")));
        Assert.Equal("new", File.ReadAllText(Latest("Desktop", "new.txt")));
        Assert.Equal("SAME", File.ReadAllText(sameCopy));
        Assert.Equal(When, Details().FirstBackup);
        Assert.Equal(When.AddDays(1), Details().LastBackup);
    }

    [Fact]
    public async Task Files_deleted_from_the_PC_stay_in_the_backup()
    {
        var doomed = Write("Desktop/photo.jpg", "smile");
        await Run(Request(Scan("Desktop")));
        File.Delete(doomed);

        var result = await Run(Request(Scan("Desktop")));

        Assert.Equal(1, result.FilesKept);
        Assert.Equal("smile", File.ReadAllText(Latest("Desktop", "photo.jpg")));
        Assert.False(Assert.Single(Details().Files).OnPc);
    }

    [Fact]
    public async Task Unticking_a_folder_keeps_its_files_in_the_backup()
    {
        Write("Desktop/a.txt", "a");
        Write("Music/song.mp3", "la");
        await Run(Request(Scan("Desktop"), Scan("Music", FolderKind.Music)));

        var result = await Run(Request(Scan("Desktop")));

        Assert.Equal(0, result.FilesKept);
        var song = Assert.Single(Details().Files, f => f.Folder == "Music");
        Assert.True(song.OnPc);
        Assert.Contains(Details().Folders, f => f.Name == "Music");
        Assert.True(File.Exists(Latest("Music", "song.mp3")));
    }

    [Fact]
    public async Task A_copy_missing_from_the_drive_is_copied_again()
    {
        Write("Desktop/a.txt", "a");
        await Run(Request(Scan("Desktop")));
        File.Delete(Latest("Desktop", "a.txt"));

        var result = await Run(Request(Scan("Desktop")));

        Assert.Equal(1, result.FilesChanged);
        Assert.Equal("a", File.ReadAllText(Latest("Desktop", "a.txt")));
    }

    [Fact]
    public async Task A_damaged_details_file_means_everything_is_checked_and_copied_again()
    {
        Write("Desktop/a.txt", "a");
        await Run(Request(Scan("Desktop")));
        File.WriteAllText(BackupStore.DetailsPath(PcFolder), "{ not json");

        var result = await Run(Request(Scan("Desktop")));

        Assert.Equal(BackupOutcome.Done, result.Outcome);
        Assert.Equal(1, result.FilesNew);
        Assert.Single(Details().Files);
    }

    [Fact]
    public async Task A_half_copied_file_left_by_a_stopped_backup_is_cleared_and_never_counts()
    {
        Write("Desktop/a.txt", "whole file");
        Directory.CreateDirectory(Latest("Desktop"));
        File.WriteAllText(Latest("Desktop", "a.txt.partial"), "wh");

        var result = await Run(Request(Scan("Desktop")));

        Assert.Equal(BackupOutcome.Done, result.Outcome);
        Assert.Equal("whole file", File.ReadAllText(Latest("Desktop", "a.txt")));
        Assert.False(File.Exists(Latest("Desktop", "a.txt.partial")));
    }

    [Fact]
    public async Task Each_person_on_each_PC_has_their_own_folder()
    {
        Write("Desktop/a.txt", "a");

        await Run(Request(Scan("Desktop")));
        await Run(Request(Scan("Desktop")) with { UserName = "sam" });

        Assert.True(Directory.Exists(_temp.Combine("USB", BackupStore.RootFolderName, "KITCHEN-PC (jo)")));
        Assert.True(Directory.Exists(_temp.Combine("USB", BackupStore.RootFolderName, "KITCHEN-PC (sam)")));
    }

    [Fact]
    public async Task Puts_a_copy_of_the_app_on_the_drive_once()
    {
        Write("Desktop/a.txt", "a");
        var app = _temp.Combine("AMBackup.exe");
        File.WriteAllText(app, "app");
        var request = Request(Scan("Desktop")) with { AppPath = app };

        await Run(request);
        File.WriteAllText(app, "newer app");
        await Run(request);

        Assert.Equal("app", File.ReadAllText(_temp.Combine("USB", BackupStore.RootFolderName, "AMBackup.exe")));
    }

    [Fact]
    public async Task A_file_deleted_after_it_was_found_is_listed_with_the_reason_and_the_rest_carries_on()
    {
        var gone = Write("Desktop/gone.txt", "x");
        Write("Desktop/kept.txt", "y");
        var scan = Scan("Desktop");
        File.Delete(gone);

        var result = await Run(Request(scan));

        Assert.Equal(BackupOutcome.DoneWithProblems, result.Outcome);
        var problem = Assert.Single(result.Problems);
        Assert.Equal("gone.txt", problem.Path);
        Assert.Equal(BackupText.ProblemGone, problem.Reason);
        Assert.Equal("y", File.ReadAllText(Latest("Desktop", "kept.txt")));
        Assert.DoesNotContain(Details().Files, f => f.Path == "gone.txt");
    }

    [Fact]
    public async Task Test_mode_writes_nothing_to_the_drive()
    {
        Write("Desktop/letter.txt", "x");

        var result = await Run(Request(Scan("Desktop")), dryRun: true);

        Assert.True(result.DryRun);
        Assert.Equal(1, result.FilesNew);
        Assert.Empty(Directory.GetFileSystemEntries(_temp.Combine("USB")));
    }

    [Fact]
    public async Task Stopping_leaves_a_note_and_the_next_backup_carries_on()
    {
        Write("Desktop/letter.txt", "x");
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        var result = await Run(Request(Scan("Desktop")), token: stop.Token);

        Assert.Equal(BackupOutcome.Stopped, result.Outcome);
        Assert.True(File.Exists(Path.Combine(PcFolder, BackupStore.NotFinishedFileName)));
        Assert.False(Details().LastBackupComplete);
        Assert.Null(Details().LastCompleteBackup);

        var again = await Run(Request(Scan("Desktop")));

        Assert.Equal(BackupOutcome.Done, again.Outcome);
        Assert.False(File.Exists(Path.Combine(PcFolder, BackupStore.NotFinishedFileName)));
        Assert.True(Details().LastBackupComplete);
    }

    [Fact]
    public async Task Reports_progress_while_copying()
    {
        Write("Desktop/a.txt", "1");
        Write("Desktop/b.txt", "2");
        var seen = new List<BackupProgress>();

        await new BackupWriter(_log, false).RunAsync(Request(Scan("Desktop")), new SyncProgress(seen.Add), default);

        Assert.Equal(2, seen.Count(p => p.Stage == BackupStage.Copying));
        Assert.Equal(BackupStage.Finishing, seen[^1].Stage);
    }

    [Fact]
    public async Task Without_Pro_a_changed_file_replaces_its_old_copy()
    {
        var letter = Write("Desktop/letter.txt", "first");
        await Run(Request(Scan("Desktop")));
        File.WriteAllText(letter, "second draft");

        var result = await Run(Request(Scan("Desktop")) with { When = When.AddDays(1) });

        Assert.Equal(0, result.OlderVersionsKept);
        Assert.Equal("second draft", File.ReadAllText(Latest("Desktop", "letter.txt")));
        Assert.False(Directory.Exists(BackupStore.OlderVersionsFolder(PcFolder)));
    }

    [Fact]
    public async Task With_Pro_a_changed_files_old_copy_moves_to_a_dated_folder_in_Older_versions()
    {
        var letter = Write("Desktop/Letters/gas.txt", "first");
        await Run(Request(Scan("Desktop")) with { KeepOlderVersions = true });
        File.WriteAllText(letter, "second draft");
        var second = When.AddDays(1);

        var result = await Run(Request(Scan("Desktop")) with { When = second, KeepOlderVersions = true });

        Assert.Equal(BackupOutcome.Done, result.Outcome);
        Assert.Equal(1, result.OlderVersionsKept);
        Assert.Equal("second draft", File.ReadAllText(Latest("Desktop", "Letters", "gas.txt")));
        var old = BackupStore.OlderVersionPath(PcFolder, When, "Desktop", Path.Combine("Letters", "gas.txt"));
        Assert.EndsWith(Path.Combine("Older versions", "2026-12-27 1530", "Desktop", "Letters", "gas.txt"), old, StringComparison.Ordinal);
        Assert.Equal("first", File.ReadAllText(old));
        var version = Assert.Single(Details().OlderVersions!);
        Assert.Equal((When, second, "first".Length), (version.BackedUp, version.Replaced, (int)version.Size));
        Assert.Equal(old, Path.Combine(PcFolder, version.Location));
        Assert.Contains("Older versions", BackupText.ResultBody(result));
    }

    [Fact]
    public async Task Every_change_keeps_another_older_version()
    {
        var letter = Write("Desktop/a.txt", "1");
        for (var day = 0; day < 3; day++)
        {
            File.WriteAllText(letter, new string('x', day + 1));
            await Run(Request(Scan("Desktop")) with { When = When.AddDays(day), KeepOlderVersions = true });
        }

        Assert.Equal(2, Details().OlderVersions!.Count);
        Assert.Equal("xxx", File.ReadAllText(Latest("Desktop", "a.txt")));
        Assert.Equal("x", File.ReadAllText(BackupStore.OlderVersionPath(PcFolder, When, "Desktop", "a.txt")));
        Assert.Equal("xx", File.ReadAllText(BackupStore.OlderVersionPath(PcFolder, When.AddDays(1), "Desktop", "a.txt")));
    }

    [Fact]
    public async Task An_older_version_never_replaces_one_already_there()
    {
        var letter = Write("Desktop/a.txt", "one");
        await Run(Request(Scan("Desktop")) with { KeepOlderVersions = true });
        var clash = BackupStore.OlderVersionPath(PcFolder, When, "Desktop", "a.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(clash)!);
        File.WriteAllText(clash, "already here");
        File.WriteAllText(letter, "two!");

        await Run(Request(Scan("Desktop")) with { When = When.AddDays(1), KeepOlderVersions = true });

        Assert.Equal("already here", File.ReadAllText(clash));
        Assert.Equal("one", File.ReadAllText(Path.Combine(Path.GetDirectoryName(clash)!, "a (2).txt")));
    }

    [Theory]
    [InlineData("KITCHEN-PC (jo)", "KITCHEN-PC (jo)")]
    [InlineData("A:B (jo)", "A-B (jo)")]
    [InlineData("  ", "Backup")]
    public void Folder_names_are_safe_for_any_drive(string name, string expected) =>
        Assert.Equal(expected, BackupStore.SafeName(name));

    [Fact]
    public void Reasons_are_in_everyday_words()
    {
        Assert.Equal(BackupText.ProblemNotAllowed, BackupWriter.ReasonFor(new UnauthorizedAccessException()));
        Assert.Equal(BackupText.ProblemGone, BackupWriter.ReasonFor(new FileNotFoundException()));
        Assert.Equal(BackupText.ProblemNameTooLong, BackupWriter.ReasonFor(new PathTooLongException()));
        Assert.Equal(BackupText.ProblemCouldNotCopy, BackupWriter.ReasonFor(new IOException("odd")));
    }

    private sealed class SyncProgress(Action<BackupProgress> report) : IProgress<BackupProgress>
    {
        public void Report(BackupProgress value) => report(value);
    }
}
