using System.Security.Cryptography;
using System.Text;
using AMBackup.Core.Automatic;
using AMBackup.Core.Backup;
using AMBackup.Core.Locking;
using AMBackup.Core.Restore;
using AMBackup.Core.Wording;
using AMBackup.Tests.Support;

namespace AMBackup.Tests.Locking;

public sealed class LockingTests : IDisposable
{
    private const string Password = "blue kettle 42";
    private static readonly DateTimeOffset Day1 = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory _temp = new();
    private readonly MemoryLog _log = new();

    public void Dispose() => _temp.Dispose();

    private static (byte[] Zip, string Hash) Lock(byte[] data, string name, string password = Password)
    {
        using var output = new MemoryStream();
        var hash = AesZip.Write(new MemoryStream(data), output, name, password, new DateTime(2026, 12, 28, 10, 0, 0), default);
        return (output.ToArray(), hash);
    }

    private static byte[] Unlock(byte[] zip, string password = Password)
    {
        var output = new MemoryStream();
        AesZip.Read(new MemoryStream(zip), password, output, default);
        return output.ToArray();
    }

    [Theory]
    [InlineData("letter.txt", 200_000)]
    [InlineData("photo.jpg", 3_000_001)]
    [InlineData("empty.txt", 0)]
    [InlineData("tiny.txt", 5)]
    public void Files_come_back_exactly_as_they_were(string name, int size)
    {
        var data = name.EndsWith(".txt", StringComparison.Ordinal)
            ? Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("Dear Sam. ", size / 10 + 1)))[..size]
            : RandomNumberGenerator.GetBytes(size);

        var (zip, hash) = Lock(data, name);

        Assert.Equal(data, Unlock(zip));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(data)), hash);
        Assert.Equal(0x04034b50u, BitConverter.ToUInt32(zip, 0));
    }

    [Fact]
    public void The_wrong_password_is_turned_away_and_a_changed_byte_is_noticed()
    {
        var (zip, _) = Lock(Encoding.UTF8.GetBytes("private letter"), "letter.txt");

        Assert.Throws<WrongPasswordException>(() => Unlock(zip, "blue kettle 43"));
        Assert.DoesNotContain("private letter", Encoding.UTF8.GetString(zip), StringComparison.Ordinal);

        zip[zip.Length - 120] ^= 1;
        Assert.Throws<InvalidDataException>(() => Unlock(zip));
    }

    [Theory]
    [InlineData("blue kettle 42", true)]
    [InlineData("Tr0ub4dor&3 ~!@#$%^*()_+{}|:<>?", true)]
    [InlineData("blue kettle £42", false)]
    [InlineData("café au lait", false)]
    public void Passwords_keep_to_characters_7_Zip_reads_the_same_on_every_PC(string password, bool allowed) =>
        Assert.Equal(allowed, BackupLock.IsAllowed(password));

    [Fact]
    public void A_backup_lock_checks_the_password_without_keeping_it()
    {
        var made = BackupLock.Make(Password, iterations: 1000);

        Assert.True(made.Matches(Password));
        Assert.False(made.Matches("Blue kettle 42"));
        Assert.False(made.Matches(null));
        Assert.DoesNotContain(Password, made.ToString(), StringComparison.Ordinal);
    }

    private string Desktop => _temp.Combine("PC", "Desktop");

    private BackupDrive Drive => new(_temp.Combine("USB"), "USB drive", 10_000_000_000, 16_000_000_000, "exFAT", true);

    private string PcFolder => BackupStore.PcFolder(Drive.Root, "KITCHEN-PC", "jo");

    private string Write(string name, string content, int minutesLater = 0)
    {
        Directory.CreateDirectory(Desktop);
        var path = Path.Combine(Desktop, name);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(minutesLater));
        return path;
    }

    private Task<BackupResult> BackUp(DateTimeOffset when, string? password, bool keepOlder = false)
    {
        Directory.CreateDirectory(Drive.Root);
        return new BackupWriter(_log, false).RunAsync(
            new BackupRequest(Drive, [new FolderScanner(_log).Scan(new SourceFolder(FolderKind.Desktop, "Desktop", Desktop, false))], "KITCHEN-PC", "jo", when,
                KeepOlderVersions: keepOlder, Password: password), null, default);
    }

    [Fact]
    public async Task A_locked_backup_keeps_every_file_as_a_locked_zip_and_only_copies_changes()
    {
        var letter = Write("letter.txt", "v1");
        Write("photo.jpg", "sand");

        Assert.Equal(BackupOutcome.Done, (await BackUp(Day1, Password)).Outcome);

        var zip = BackupStore.LatestPath(PcFolder, "Desktop", "letter.txt", locked: true);
        Assert.EndsWith("letter.txt.zip", zip, StringComparison.Ordinal);
        Assert.False(File.Exists(BackupStore.LatestPath(PcFolder, "Desktop", "letter.txt")));
        Assert.Equal("v1", Encoding.UTF8.GetString(Unlock(File.ReadAllBytes(zip))));
        var details = BackupStore.LoadDetails(PcFolder, _log)!;
        Assert.True(details.IsLocked);
        Assert.DoesNotContain(Password, File.ReadAllText(BackupStore.DetailsPath(PcFolder)), StringComparison.Ordinal);
        Assert.Contains("7-Zip", File.ReadAllText(Path.Combine(PcFolder, BackupStore.ReadMeFileName)), StringComparison.Ordinal);

        // Nothing changed: nothing copied.
        Assert.Equal(0, (await BackUp(Day1.AddDays(1), Password)).FilesCopied);

        File.WriteAllText(letter, "v2");
        File.SetLastWriteTimeUtc(letter, DateTime.UtcNow.AddMinutes(10));
        var third = await BackUp(Day1.AddDays(2), Password, keepOlder: true);
        Assert.Equal(1, third.FilesChanged);
        Assert.Equal(1, third.OlderVersionsKept);
        var older = Assert.Single(BackupStore.LoadDetails(PcFolder, _log)!.OlderVersions!);
        Assert.EndsWith("letter.txt.zip", older.Location, StringComparison.Ordinal);
        Assert.Equal("v1", Encoding.UTF8.GetString(Unlock(File.ReadAllBytes(Path.Combine(PcFolder, older.Location)))));
    }

    [Fact]
    public async Task A_locked_backup_needs_its_password_and_an_unlocked_one_stays_unlocked()
    {
        Write("letter.txt", "v1");
        await BackUp(Day1, Password);
        Write("new.txt", "new");

        foreach (var wrong in new[] { null, "not it" })
        {
            var result = await BackUp(Day1.AddDays(1), wrong);
            Assert.Equal(BackupOutcome.PasswordNeeded, result.Outcome);
            Assert.False(File.Exists(BackupStore.LatestPath(PcFolder, "Desktop", "new.txt", locked: true)));
            Assert.True(WordingRules.Passes(BackupText.ResultBody(result)));
        }

        // A backup made without a password isn't locked later, which would mean copying everything again.
        var plain = new BackupDrive(_temp.Combine("Plain"), "Plain", 10_000_000_000, 16_000_000_000, "exFAT", true);
        Directory.CreateDirectory(plain.Root);
        var scan = new FolderScanner(_log).Scan(new SourceFolder(FolderKind.Desktop, "Desktop", Desktop, false));
        await new BackupWriter(_log, false).RunAsync(new BackupRequest(plain, [scan], "KITCHEN-PC", "jo", Day1), null, default);
        await new BackupWriter(_log, false).RunAsync(new BackupRequest(plain, [scan], "KITCHEN-PC", "jo", Day1.AddDays(1), Password: Password), null, default);
        Assert.False(BackupStore.LoadDetails(BackupStore.PcFolder(plain.Root, "KITCHEN-PC", "jo"), _log)!.IsLocked);
    }

    [Fact]
    public async Task Files_are_got_back_from_a_locked_backup_with_the_password_only()
    {
        Write("letter.txt", "dear sam");
        await BackUp(Day1, Password);
        var backup = Assert.Single(BackupCatalogue.Find([Drive], _log));
        var files = BackupCatalogue.FilesAt(backup, new RestorePoint(null));
        var desktop = _temp.Combine("Elsewhere", "Desktop");
        Directory.CreateDirectory(desktop);

        var wrong = await new RestoreWriter(_log, false).RunAsync(
            new RestoreRequest(backup, files, RestoreDestination.NewFolderOnDesktop, [], desktop, Day1.AddHours(1), "not it"), null, default);
        Assert.Equal(RestoreOutcome.PasswordNeeded, wrong.Outcome);
        Assert.Empty(Directory.GetFileSystemEntries(desktop));

        var right = await new RestoreWriter(_log, false).RunAsync(
            new RestoreRequest(backup, files, RestoreDestination.NewFolderOnDesktop, [], desktop, Day1.AddHours(1), Password), null, default);
        Assert.Equal(RestoreOutcome.Done, right.Outcome);
        Assert.Equal("dear sam", File.ReadAllText(Path.Combine(right.Folder!, "Desktop", "letter.txt")));
        Assert.True(WordingRules.Passes(RestoreText.ResultBody(wrong)));
    }

    private sealed class Remembered(Dictionary<string, string> passwords) : IPasswordStore
    {
        public string? Get(BackupLock backup) => passwords.GetValueOrDefault(backup.Salt);

        public void Remember(BackupLock backup, string password) => passwords[backup.Salt] = password;
    }

    private sealed class OneFolder(SourceFolder folder) : IFolderSource
    {
        public IReadOnlyList<SourceFolder> GetFolders() => [folder];
    }

    private sealed class OneDrive(BackupDrive drive) : IDriveList
    {
        public IReadOnlyList<BackupDrive> GetDrives() => [drive];
    }

    [Fact]
    public async Task Backing_up_by_itself_uses_the_remembered_password_or_leaves_a_note()
    {
        Write("letter.txt", "v1");
        await BackUp(Day1, Password);
        Write("new.txt", "new", minutesLater: 5);
        var data = _temp.Combine("Data");
        new AutoBackupSettings { Automatic = true }.Save(data, _log);
        var passwords = new Dictionary<string, string>();
        AutoBackupRunner Runner() => new(
            new AutoBackupServices(new OneFolder(new SourceFolder(FolderKind.Desktop, "Desktop", Desktop, false)), new FolderScanner(_log), new OneDrive(Drive),
                new BackupWriter(_log, false), null, new Remembered(passwords)),
            _log, data, "KITCHEN-PC", "jo", null);

        Assert.Equal(AutoRunOutcome.Problem, await Runner().RunAsync(true, Day1.AddDays(1), default));
        Assert.Contains("password", AutoRunNote.Load(data, _log)!.Message, StringComparison.Ordinal);

        passwords[BackupStore.LoadDetails(PcFolder, _log)!.Lock!.Salt] = Password;
        Assert.Equal(AutoRunOutcome.BackedUp, await Runner().RunAsync(true, Day1.AddDays(1).AddMinutes(15), default));
        Assert.True(File.Exists(BackupStore.LatestPath(PcFolder, "Desktop", "new.txt", locked: true)));
    }

    [Fact]
    public void Locking_wording_passes_the_rules()
    {
        foreach (var text in new[] { LockText.Offer, LockText.OfferDetail, LockText.LockedNote, LockText.Remember, LockText.TooShort, LockText.NotPlain, LockText.DoNotMatch,
                     LockText.WrongPassword, LockText.ConfirmHeading, LockText.ConfirmBody, LockText.ConfirmYes, BackupText.LockedReadMe, BackupText.PasswordNeededBody, RestoreText.LockedNote, RestoreText.WrongPassword,
                     AutoText.PasswordNeeded(Drive), BackupText.ResultHeading(BackupOutcome.PasswordNeeded), RestoreText.ResultHeading(RestoreOutcome.PasswordNeeded) })
        {
            Assert.True(WordingRules.Passes(text), text);
        }
    }
}
