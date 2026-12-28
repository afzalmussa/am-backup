using System.Xml.Linq;
using AMBackup.Core.Automatic;
using AMBackup.Core.Backup;
using AMBackup.Core.Configuration;
using AMBackup.Core.Status;
using AMBackup.Core.Wording;
using AMBackup.Tests.Support;

namespace AMBackup.Tests.Automatic;

public sealed class AutoBackupRunnerTests : IDisposable
{
    private static readonly DateTimeOffset Day1 = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory _temp = new();
    private readonly MemoryLog _log = new();
    private readonly List<BackupDrive> _drives = [];

    public void Dispose() => _temp.Dispose();

    private sealed class Folders(params SourceFolder[] folders) : IFolderSource
    {
        public IReadOnlyList<SourceFolder> GetFolders() => folders;
    }

    private sealed class Drives(List<BackupDrive> drives) : IDriveList
    {
        public IReadOnlyList<BackupDrive> GetDrives() => drives;
    }

    private string Data => _temp.Combine("Data");

    private SourceFolder Desktop => new(FolderKind.Desktop, "Desktop", _temp.Combine("PC", "Desktop"), false);

    private SourceFolder Videos => new(FolderKind.Videos, "Videos", _temp.Combine("PC", "Videos"), false);

    private string Write(string relative, string content)
    {
        var path = _temp.Combine(["PC", .. relative.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private BackupDrive AddDrive(string name, long free = 10_000_000_000)
    {
        var drive = new BackupDrive(_temp.Combine(name), name, free, 16_000_000_000, "exFAT", true);
        Directory.CreateDirectory(drive.Root);
        _drives.Add(drive);
        return drive;
    }

    private string Latest(BackupDrive drive, params string[] parts) =>
        Path.Combine([BackupStore.PcFolder(drive.Root, "KITCHEN-PC", "jo"), BackupStore.LatestFolderName, .. parts]);

    private Task<BackupResult> BackUpByHand(BackupDrive drive, DateTimeOffset when) =>
        new BackupWriter(_log, false).RunAsync(
            new BackupRequest(drive, [new FolderScanner(_log).Scan(Desktop)], "KITCHEN-PC", "jo", when), null, default);

    private Task<AutoRunOutcome> RunAuto(DateTimeOffset now, bool isPro = true) =>
        new AutoBackupRunner(new AutoBackupServices(new Folders(Desktop, Videos), new FolderScanner(_log), new Drives(_drives), new BackupWriter(_log, false), null),
            _log, Data, "KITCHEN-PC", "jo", null).RunAsync(isPro, now, default);

    private void SwitchOn(AutoBackupFrequency frequency = AutoBackupFrequency.Daily, params string[] unticked) =>
        new AutoBackupSettings { Automatic = true, Frequency = frequency, Unticked = unticked }.Save(Data, _log);

    [Fact]
    public async Task Does_nothing_without_Pro_or_when_switched_off()
    {
        var usb = AddDrive("USB");
        Write("Desktop/letter.txt", "v1");
        await BackUpByHand(usb, Day1);

        Assert.Equal(AutoRunOutcome.NotOn, await RunAuto(Day1.AddDays(2)));
        SwitchOn();
        Assert.Equal(AutoRunOutcome.NotOn, await RunAuto(Day1.AddDays(2), isPro: false));
    }

    [Fact]
    public async Task Never_starts_a_first_backup_on_a_drive()
    {
        SwitchOn();
        var usb = AddDrive("USB");
        Write("Desktop/letter.txt", "v1");

        Assert.Equal(AutoRunOutcome.NoDrive, await RunAuto(Day1));
        Assert.Empty(Directory.GetFileSystemEntries(usb.Root));
    }

    [Fact]
    public async Task Backs_up_once_a_day_and_keeps_the_older_version()
    {
        SwitchOn(AutoBackupFrequency.Daily, "Videos");
        var usb = AddDrive("USB");
        var letter = Write("Desktop/letter.txt", "v1");
        Write("Videos/film.mp4", "big");
        await BackUpByHand(usb, Day1);
        File.WriteAllText(letter, "v2");
        File.SetLastWriteTimeUtc(letter, DateTime.UtcNow.AddMinutes(5));

        Assert.Equal(AutoRunOutcome.NotDue, await RunAuto(Day1.AddHours(19)));
        Assert.Equal(AutoRunOutcome.BackedUp, await RunAuto(Day1.AddHours(21)));

        Assert.Equal("v2", File.ReadAllText(Latest(usb, "Desktop", "letter.txt")));
        Assert.False(Directory.Exists(Latest(usb, "Videos")));
        var details = BackupStore.LoadDetails(BackupStore.PcFolder(usb.Root, "KITCHEN-PC", "jo"), _log)!;
        Assert.Equal("letter.txt", Assert.Single(details.OlderVersions!).Path);
        Assert.Equal(Day1.AddHours(21), LastBackupNote.Load(Data, _log)!.When);
    }

    [Fact]
    public async Task Every_hour_means_again_after_an_hour()
    {
        SwitchOn(AutoBackupFrequency.Hourly);
        var usb = AddDrive("USB");
        Write("Desktop/letter.txt", "v1");
        await BackUpByHand(usb, Day1);

        Assert.Equal(AutoRunOutcome.NotDue, await RunAuto(Day1.AddMinutes(30)));
        Assert.Equal(AutoRunOutcome.BackedUp, await RunAuto(Day1.AddMinutes(60)));
    }

    [Fact]
    public async Task Backs_up_to_every_drive_that_has_this_PCs_backup()
    {
        SwitchOn();
        var first = AddDrive("USB");
        var second = AddDrive("Second");
        AddDrive("Someone else's");
        var letter = Write("Desktop/letter.txt", "v1");
        await BackUpByHand(first, Day1);
        await BackUpByHand(second, Day1);
        File.WriteAllText(letter, "v2");
        File.SetLastWriteTimeUtc(letter, DateTime.UtcNow.AddMinutes(5));

        Assert.Equal(AutoRunOutcome.BackedUp, await RunAuto(Day1.AddDays(1)));

        Assert.Equal("v2", File.ReadAllText(Latest(first, "Desktop", "letter.txt")));
        Assert.Equal("v2", File.ReadAllText(Latest(second, "Desktop", "letter.txt")));
        Assert.Empty(Directory.GetFileSystemEntries(_temp.Combine("Someone else's")));
    }

    [Fact]
    public async Task A_full_drive_leaves_a_note_and_clears_nothing()
    {
        SwitchOn();
        var usb = AddDrive("USB");
        Write("Desktop/letter.txt", "v1");
        await BackUpByHand(usb, Day1);
        _drives[0] = usb with { FreeBytes = 1000 };
        Write("Desktop/new.txt", "new");

        Assert.Equal(AutoRunOutcome.Problem, await RunAuto(Day1.AddDays(1)));

        var note = AutoRunNote.Load(Data, _log)!;
        Assert.Contains("more free space", note.Message, StringComparison.Ordinal);
        Assert.True(WordingRules.Passes(note.Message), note.Message);
        Assert.False(File.Exists(Latest(usb, "Desktop", "new.txt")));

        // Room again: the next run clears the note.
        _drives[0] = usb;
        Assert.Equal(AutoRunOutcome.BackedUp, await RunAuto(Day1.AddDays(1).AddMinutes(15)));
        Assert.Null(AutoRunNote.Load(Data, _log));
    }

    [Fact]
    public void Settings_are_saved_and_a_damaged_file_means_the_usual_ones()
    {
        SwitchOn(AutoBackupFrequency.Hourly, "Videos");
        var loaded = AutoBackupSettings.Load(Data, _log);
        Assert.True(loaded.Automatic);
        Assert.Equal(AutoBackupFrequency.Hourly, loaded.Frequency);
        Assert.False(loaded.Wants(Videos));
        Assert.True(loaded.Wants(Desktop));

        File.WriteAllText(Path.Combine(Data, AutoBackupSettings.FileName), "{ not json");
        Assert.False(AutoBackupSettings.Load(Data, _log).Automatic);
    }

    [Fact]
    public void The_task_runs_every_15_minutes_as_this_person_without_administrator_rights()
    {
        var xml = XDocument.Parse(ScheduledTaskXml.Build(@"C:\Users\Jo\AppData\Local\AMSoftware\Backup\app\AMBackup.exe", new DateTime(2026, 12, 28, 9, 0, 0)));
        XNamespace t = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        Assert.Equal("PT15M", xml.Descendants(t + "Interval").Single().Value);
        Assert.Equal("LeastPrivilege", xml.Descendants(t + "RunLevel").Single().Value);
        Assert.Equal("InteractiveToken", xml.Descendants(t + "LogonType").Single().Value);
        Assert.Equal("false", xml.Descendants(t + "DisallowStartIfOnBatteries").Single().Value);
        Assert.Equal(AutoBackupRunner.AutomaticFlag, xml.Descendants(t + "Arguments").Single().Value);
        Assert.Equal("AM Backup (jo)", ScheduledTaskXml.TaskName("jo"));
        Assert.True(AppOptions.Parse([AutoBackupRunner.AutomaticFlag]).Automatic);
        Assert.False(AppOptions.Parse([]).Automatic);
    }

    [Fact]
    public void Automatic_wording_passes_the_rules()
    {
        var drive = new BackupDrive(@"E:\", "SANDISK", 0, 0, "exFAT", true);
        foreach (var text in new[]
                 {
                     AutoText.ProOffer, AutoText.OnText, AutoText.OffText, AutoText.CouldNotTurnOn, AutoText.CouldNotTurnOff,
                     AutoText.DriveFull(drive, 2_000_000_000),
                     AutoText.ResultNote(new BackupResult(BackupOutcome.DoneWithProblems, "x", 0, 0, 0, 0, 0, [new FileProblem("Desktop", "a", "in use")], false), drive),
                     AutoText.ResultNote(new BackupResult(BackupOutcome.DriveProblem, "x", 0, 0, 0, 0, 0, [], false), drive),
                 })
        {
            Assert.True(WordingRules.Passes(text), text);
        }
    }
}
