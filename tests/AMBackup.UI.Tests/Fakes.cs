using AMBackup.Core.Backup;
using AMBackup.Core.Automatic;
using AMBackup.Core.Extras;
using AMBackup.Core.Logging;
using AMBackup.Core.Platform;
using AMBackup.Core.Restore;
using AMBackup.Services;
using AMBackup.ViewModels;

namespace AMBackup.UI.Tests;

internal sealed class MemoryLog : IAppLog
{
    public List<string> Lines { get; } = [];

    public string LogDirectory => "logs";

    public string CurrentLogFile => Path.Combine(LogDirectory, "backup-2026-12-27.log");

    public void Write(LogLevel level, string message, Exception? exception = null) => Lines.Add(message);
}

internal sealed class FakeDialogs : IDialogService
{
    public bool Answer { get; set; } = true;

    public List<string> Asked { get; } = [];

    public List<string> Messages { get; } = [];

    public void ShowMessage(string title, string message) => Messages.Add(message);

    public bool Confirm(string heading, string body, string yesText, string noText)
    {
        Asked.Add(body);
        return Answer;
    }

    public int LicenceShown { get; private set; }

    public void ShowLicence() => LicenceShown++;
}

internal sealed class FakeShell : IShell
{
    public List<string> Opened { get; } = [];

    public void OpenFolder(string path) => Opened.Add(path);

    public void OpenFile(string path) => Opened.Add(path);

    public void OpenWebsite(string address) => Opened.Add(address);

    public int Awake { get; private set; }

    public IDisposable StayAwake()
    {
        Awake++;
        return new Released(() => Awake--);
    }

    private sealed class Released(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}

internal sealed class FakeFolders(params SourceFolder[] folders) : IFolderSource
{
    public IReadOnlyList<SourceFolder> GetFolders() => folders;
}

/// <summary>Pretends each folder holds the files given for it.</summary>
internal sealed class FakeScanner(Dictionary<string, long[]> sizes) : IFolderScanner
{
    public FolderScan Scan(SourceFolder folder, CancellationToken cancellationToken = default) =>
        new(folder,
            sizes.GetValueOrDefault(folder.Name, []).Select((size, i) => new ScannedFile($@"{folder.Path}\f{i}", $"f{i}", size, DateTime.UtcNow)).ToList(),
            folder.Name == "Desktop" ? [new SkippedItem(@"C:\Users\Jo\Desktop\Word.lnk", SkipReason.Shortcut)] : []);
}

internal sealed class FakeDrives : IDriveList
{
    public List<BackupDrive> Drives { get; } = [];

    public IReadOnlyList<BackupDrive> GetDrives() => Drives.ToList();
}

internal sealed class FakeWriter : IBackupWriter
{
    public BackupRequest? Request { get; private set; }

    public BackupOutcome Outcome { get; set; } = BackupOutcome.Done;

    public TaskCompletionSource? Gate { get; set; }

    /// <summary>The folder the result says the backup is in.</summary>
    public string Folder { get; set; } = Path.GetTempPath();

    public async Task<BackupResult> RunAsync(BackupRequest request, IProgress<BackupProgress>? progress, CancellationToken cancellationToken)
    {
        Request = request;
        progress?.Report(new BackupProgress(BackupStage.Copying, 0, 2, 0, 100, "f0"));
        if (Gate is not null)
        {
            await Gate.Task;
        }

        var outcome = cancellationToken.IsCancellationRequested ? BackupOutcome.Stopped : Outcome;
        IReadOnlyList<FileProblem> problems = outcome == BackupOutcome.DoneWithProblems
            ? [new FileProblem("Documents", "accounts.pst", BackupText.ProblemInUse)]
            : [];
        return new BackupResult(outcome, Folder, 2, 0, 0, 0, 100, problems, false);
    }
}

internal sealed class FakeExtras(params FolderScan[] scans) : IExtrasFinder
{
    public IReadOnlyList<FolderScan> Find(IReadOnlyList<SourceFolder> personal, CancellationToken cancellationToken = default) => scans;
}

internal sealed class FakeScheduler : IAutoBackupScheduler
{
    public bool On { get; private set; }

    public bool Works { get; set; } = true;

    public bool TurnOn() => On = Works;

    public bool TurnOff()
    {
        On = false;
        return true;
    }

    public bool IsOn() => On;
}

internal sealed class FakePro(bool isPro, bool canGetPro = true) : IProAccess
{
    public bool IsPro { get; private set; } = isPro;

    public bool CanGetPro => !IsPro && canGetPro;

    public int CheckoutsOpened { get; private set; }

    public void GetPro() => CheckoutsOpened++;

    public event Action? Changed;

    public void Switch(bool on)
    {
        IsPro = on;
        Changed?.Invoke();
    }
}

internal sealed class FakePasswords : AMBackup.Core.Locking.IPasswordStore
{
    public Dictionary<string, string> Known { get; } = [];

    public string? Get(AMBackup.Core.Locking.BackupLock backup) => Known.GetValueOrDefault(backup.Salt);

    public void Remember(AMBackup.Core.Locking.BackupLock backup, string password) => Known[backup.Salt] = password;
}

internal sealed class FakeNetworkSpace : AMBackup.Core.Network.INetworkSpace
{
    public (long Free, long Total)? GetSpace(string folder) => null;
}

internal static class Samples
{
    public const long GB = 1024L * 1024 * 1024;

    public static readonly SourceFolder Desktop = new(FolderKind.Desktop, "Desktop", @"C:\Users\Jo\Desktop", false);
    public static readonly SourceFolder Documents = new(FolderKind.Documents, "Documents", @"C:\Users\Jo\OneDrive\Documents", true);
    public static readonly SourceFolder Pictures = new(FolderKind.Pictures, "Pictures", @"C:\Users\Jo\Pictures", false);

    public static BackupDrive Usb(long free = 32 * GB, string format = "exFAT", string root = @"E:\") => new(root, "SANDISK", free, 64 * GB, format, true);

    public static (BackupViewModel Model, FakeDrives Drives, FakeWriter Writer, FakeDialogs Dialogs, FakeShell Shell) Backup(bool dryRun = false, FakeExtras? extras = null, string? dataFolder = null, FakeScheduler? scheduler = null, FakePro? pro = null, FakeNetworkSpace? network = null, FakePasswords? passwords = null)
    {
        var drives = new FakeDrives();
        var writer = new FakeWriter();
        var dialogs = new FakeDialogs();
        var shell = new FakeShell();
        var model = new BackupViewModel(
            new BackupServices(
                new FakeFolders(Desktop, Documents, Pictures),
                new FakeScanner(new() { ["Desktop"] = [1000, 2000], ["Documents"] = [5000], ["Pictures"] = [3 * GB] }),
                drives,
                writer,
                extras,
                scheduler,
                pro,
                network,
                passwords),
            new BackupEnvironment("KITCHEN-PC", "jo", null, TimeProvider.System, dataFolder),
            dialogs,
            shell,
            new MemoryLog(),
            dryRun);
        return (model, drives, writer, dialogs, shell);
    }
}

internal sealed class FakeRestoreWriter : IRestoreWriter
{
    public RestoreRequest? Request { get; private set; }

    public Task<RestoreResult> RunAsync(RestoreRequest request, IProgress<RestoreProgress>? progress, CancellationToken cancellationToken)
    {
        Request = request;
        var restored = request.Files.Select(f => new RestoredFile(f, Path.Combine(request.DesktopPath, f.Path))).ToList();
        return Task.FromResult(new RestoreResult(RestoreOutcome.Done, restored, [], null, false));
    }
}

internal static class RestoreSamples
{
    /// <summary>A drive in a temp folder holding a backup of KITCHEN-PC with the files given.</summary>
    public static BackupDrive DriveWithBackup(TempFolder temp, string pcName, params string[] files) => DriveWithBackup(temp, pcName, null, files);

    public static BackupDrive DriveWithBackup(TempFolder temp, string pcName, AMBackup.Core.Locking.BackupLock? locked, params string[] files)
    {
        var drive = Samples.Usb(root: temp.Combine("USB") + Path.DirectorySeparatorChar);
        var pc = BackupStore.PcFolder(drive.Root, pcName, "jo");
        Directory.CreateDirectory(pc);
        var when = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        BackupStore.SaveDetails(pc, new BackupDetails
        {
            AppVersion = "0.3.0", PcName = pcName, UserName = "jo", FirstBackup = when, LastBackup = when, LastBackupComplete = true,
            LastCompleteBackup = when,
            Folders = [new DetailsFolder(FolderKind.Desktop, "Desktop", @"C:\Users\jo\Desktop")],
            Files = files.Select(f => new DetailsFile("Desktop", f, 10, "aa", when.UtcDateTime, when)).ToList(),
            Lock = locked,
        });
        return drive;
    }

    public static (RestoreViewModel Model, FakeDrives Drives, FakeRestoreWriter Writer, FakeDialogs Dialogs) Restore(string pcName = "KITCHEN-PC",
        FakePasswords? passwords = null)
    {
        var drives = new FakeDrives();
        var writer = new FakeRestoreWriter();
        var dialogs = new FakeDialogs();
        var model = new RestoreViewModel(
            new RestoreServices(drives, new FakeFolders(Samples.Desktop), writer, passwords),
            new RestoreEnvironment(pcName, @"C:\Users\jo\Desktop", TimeProvider.System),
            dialogs,
            new FakeShell(),
            new MemoryLog());
        return (model, drives, writer, dialogs);
    }
}

internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ambackup-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
