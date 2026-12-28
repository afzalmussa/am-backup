using AMBackup.Core.Backup;
using AMBackup.Core.Extras;
using AMBackup.Core.Restore;
using AMBackup.Tests.Support;

namespace AMBackup.Tests.Extras;

public sealed class ExtrasFinderTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly MemoryLog _log = new();

    public void Dispose() => _temp.Dispose();

    private string Write(string relative, string content)
    {
        var path = _temp.Combine(relative.Split('/'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private sealed class Locations(ExtraLocations locations) : IExtraLocations
    {
        public ExtraLocations Get() => locations;
    }

    private ExtraLocations OldPc() => new(
        SavedGames: _temp.Combine("Old", "Saved Games"),
        LocalAppData: _temp.Combine("Old", "Local"),
        RoamingAppData: _temp.Combine("Old", "Roaming"));

    private SourceFolder OldDocuments => new(FolderKind.Documents, "Documents", _temp.Combine("Old", "Documents"), false);

    private IReadOnlyList<FolderScan> Find(ExtraLocations where) =>
        new ExtrasFinder(new Locations(where), new FolderScanner(_log), _log, _temp.Combine("Staging")).Find([OldDocuments]);

    [Fact]
    public void Finds_Outlook_files_but_not_the_copies_Outlook_makes_again()
    {
        Write("Old/Documents/Outlook Files/archive.pst", "old mail");
        Write("Old/Local/Microsoft/Outlook/archive.pst", "more old mail");
        Write("Old/Local/Microsoft/Outlook/jo@example.com.ost", "copy of online mail");

        var email = Assert.Single(Find(OldPc()), s => s.Folder.Kind == FolderKind.Email);

        Assert.Equal(["archive (2).pst", "archive.pst"], email.Files.Select(f => f.RelativePath).Order(StringComparer.Ordinal));
        Assert.Equal(ExtrasFinder.EmailName, email.Folder.Name);
    }

    [Fact]
    public void Finds_game_saves_in_both_places()
    {
        Write("Old/Saved Games/Quest/slot1.sav", "level 9");
        Write("Old/Documents/My Games/Racer/save.dat", "lap 3");

        var games = Assert.Single(Find(OldPc()), s => s.Folder.Kind == FolderKind.GameSaves);

        Assert.Equal([Path.Combine("My Games", "Racer", "save.dat"), Path.Combine("Saved Games", "Quest", "slot1.sav")],
            games.Files.Select(f => f.RelativePath).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Saves_bookmarks_as_files_and_clears_out_last_time()
    {
        Write("Old/Local/Google/Chrome/User Data/Default/Bookmarks", BookmarkReaderTests.ChromeJson);
        Write("Staging/left over.html", "old");

        var bookmarks = Assert.Single(Find(OldPc()), s => s.Folder.Kind == FolderKind.Bookmarks);

        Assert.Equal(["Chrome bookmarks.html", BookmarksExporter.GuideFileName], bookmarks.Files.Select(f => f.RelativePath).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Bookmarks_that_have_not_changed_keep_their_date_so_they_are_not_copied_again()
    {
        Write("Old/Local/Google/Chrome/User Data/Default/Bookmarks", BookmarkReaderTests.ChromeJson);
        var first = Find(OldPc()).Single(s => s.Folder.Kind == FolderKind.Bookmarks).Files.Single(f => f.RelativePath == "Chrome bookmarks.html");
        var older = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(first.FullPath, older);

        var second = Find(OldPc()).Single(s => s.Folder.Kind == FolderKind.Bookmarks).Files.Single(f => f.RelativePath == "Chrome bookmarks.html");

        Assert.Equal(older, second.LastWriteUtc);
        Assert.False(Directory.Exists(_temp.Combine("Staging (new)")));
    }

    [Fact]
    public void Finds_nothing_on_a_PC_without_any_extras() => Assert.Empty(Find(OldPc()));

    [Fact]
    public void Takes_out_files_that_a_ticked_folder_already_copies()
    {
        Write("Old/Saved Games/Quest/slot1.sav", "level 9");
        Write("Old/Documents/My Games/Racer/save.dat", "lap 3");
        var games = Find(OldPc()).Single(s => s.Folder.Kind == FolderKind.GameSaves);

        var trimmed = ScanOverlap.Without(games, [OldDocuments.Path]);

        Assert.Equal(Path.Combine("Saved Games", "Quest", "slot1.sav"), Assert.Single(trimmed.Files).RelativePath);
        Assert.Equal(7, trimmed.TotalBytes);
        Assert.Same(games, ScanOverlap.Without(games, [_temp.Combine("Old", "Desktop")]));
    }

    [Fact]
    public async Task Backs_up_the_extras_and_gets_them_back_in_a_new_folder_on_the_Desktop()
    {
        Write("Old/Saved Games/Quest/slot1.sav", "level 9");
        Write("Old/Documents/Outlook Files/archive.pst", "old mail");
        Write("Old/Documents/letter.txt", "dear sam");
        Write("Old/Local/Microsoft/Edge/User Data/Default/Bookmarks", BookmarkReaderTests.ChromeJson);
        var usb = _temp.Combine("USB");
        Directory.CreateDirectory(usb);
        var scans = Find(OldPc()).Append(new FolderScanner(_log).Scan(OldDocuments)).ToList();
        Assert.Equal(4, scans.Count);
        var drive = new BackupDrive(usb, "USB drive", 10_000_000_000, 16_000_000_000, "exFAT", true);
        var when = new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);
        await new BackupWriter(_log, false).RunAsync(new BackupRequest(drive, scans, "OLD-PC", "jo", when), null, default);
        var backup = Assert.Single(BackupCatalogue.Find([drive], _log));
        var desktop = _temp.Combine("New", "Desktop");
        Directory.CreateDirectory(desktop);
        var files = BackupCatalogue.FilesAt(backup, new RestorePoint(null));

        var result = await new RestoreWriter(_log, false).RunAsync(
            new RestoreRequest(backup, files, RestoreDestination.WhereTheyWere, [OldDocuments], desktop, when.AddHours(1)), null, default);

        Assert.Equal(RestoreOutcome.Done, result.Outcome);
        Assert.True(result.ExtrasInNewFolder);
        Assert.Equal("level 9", File.ReadAllText(Path.Combine(result.Folder!, ExtrasFinder.GameSavesName, "Saved Games", "Quest", "slot1.sav")));
        Assert.Equal("old mail", File.ReadAllText(Path.Combine(result.Folder!, ExtrasFinder.EmailName, "archive.pst")));
        Assert.True(File.Exists(Path.Combine(result.Folder!, ExtrasFinder.BookmarksName, "Edge bookmarks.html")));
        // The letter went back where it was, beside the original.
        Assert.Equal("dear sam", File.ReadAllText(_temp.Combine("Old", "Documents", "letter (restored).txt")));
        Assert.Contains("Outlook email, game saves and bookmarks", RestoreText.ResultBody(result), StringComparison.Ordinal);
    }

    [Fact]
    public void Each_extra_has_a_note_saying_what_it_is()
    {
        foreach (var kind in ExtrasFinder.Kinds)
        {
            Assert.NotEqual("", BackupText.ExtraNote(kind));
        }
    }
}
