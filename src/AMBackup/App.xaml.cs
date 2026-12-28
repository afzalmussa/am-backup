using System.Windows;
using System.Windows.Threading;
using AMBackup.Core.Automatic;
using AMBackup.Core.Backup;
using AMBackup.Core.Configuration;
using AMBackup.Core.Extras;
using AMBackup.Core.Logging;
using AMBackup.Core.Network;
using AMBackup.Core.Restore;
using AMBackup.Services;
using AMBackup.ViewModels;
using AMBackup.Views;
using AMBackup.Core.Licensing;
using AMBackup.Windows.Licensing;
using AMBackup.Windows.Locking;
using AMBackup.Windows.Network;
using AMBackup.Windows.Automatic;
using AMBackup.Windows.Backup;
using AMBackup.Windows.Extras;
using AMBackup.Windows.Platform;

namespace AMBackup;

public partial class App : Application
{
    // Two copies backing up to the same drive at once would get in each other's way, so only one is allowed.
    // "Local" keeps it per signed-in account.
    private const string SingleInstanceName = @"Local\AMSoftware.Backup.SingleInstance";

    // Held only while backing up by itself, so opening the window then can say so.
    private const string AutomaticRunName = @"Local\AMSoftware.Backup.Automatic";

    private Mutex? _singleInstance;
    private IAppLog? _log;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var options = AppOptions.Parse(e.Args);
        _log = new FileAppLog(FileAppLog.DefaultDirectory, options.DryRun);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        _singleInstance = new Mutex(initiallyOwned: true, SingleInstanceName, out var isFirstInstance);
        if (options.Automatic)
        {
            // Started by the task to back up by itself. If the window is open, the person is using it, so leave it be.
            if (!isFirstInstance)
            {
                _singleInstance.Dispose();
                _singleInstance = null;
                Shutdown();
                return;
            }

            _ = RunAutomaticAsync(options);
            return;
        }

        if (!isFirstInstance)
        {
            var automaticRunning = Mutex.TryOpenExisting(AutomaticRunName, out var running);
            running?.Dispose();
            if (automaticRunning)
            {
                _log.Info("AM Backup was opened while it was backing up by itself.");
                MessageWindow.Show(
                    null,
                    "AM Backup is backing up",
                    "AM Backup is backing up by itself right now. Try opening it again in a few minutes.");
                _singleInstance.Dispose();
                _singleInstance = null;
                Shutdown();
                return;
            }

            _log.Info("A second copy was started while AM Backup was already open. Closing the second copy.");
            MessageWindow.Show(
                null,
                "AM Backup is already open",
                "AM Backup is already running. Look for it on the taskbar at the bottom of your screen.");
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        _log.Info($"{AppInfo.ProductName} {AppInfo.Version} started on {Environment.OSVersion.VersionString} as {Environment.UserName} " +
                  $"from {Environment.ProcessPath}. Dry run: {(options.DryRun ? "yes, nothing will be written" : "no")}.");
        if (options.UnknownArguments.Count > 0)
        {
            _log.Warning($"Ignored unrecognised command-line arguments: {string.Join(' ', options.UnknownArguments)}");
        }

        var shell = new WindowsShell(_log);
        var dialogs = new DialogService();

        var settings = AppSettings.LoadEmbedded();
        var licence = CreateLicence(settings);
        _log.Info($"Licence: {licence.Current.State}.");
        dialogs.Licence = new LicenceViewModel(licence, dialogs, shell, settings);

        // USB and external drives, plus network folders the person added (Pro).
        var pro = new LicenceProAccess(licence, settings, shell, _log);
        var network = new WindowsNetworkSpace(_log);
        var drives = new WithNetworkFolders(new WindowsDriveList(_log), network, () => pro.IsPro, AppPaths.DataRoot, _log);

        // Passwords for locked backups (Pro), kept only if the person asks, encrypted for this Windows account.
        var passwords = new DpapiPasswordStore(AppPaths.Passwords, _log);

        // Backing up by itself (Pro): a Task Scheduler task for this account only. Keeps its copy of the app up to date.
        var scheduler = new WindowsAutoBackupScheduler(_log, AppPaths.DataRoot, Environment.UserName, Environment.ProcessPath);
        _ = Task.Run(scheduler.KeepAppUpToDate);

        // Everything here only reads from this PC. The backup writer only writes to the chosen drive.
        var backup = new BackupViewModel(
            new BackupServices(
                new WindowsFolderSource(_log),
                new FolderScanner(_log),
                drives,
                new BackupWriter(_log, options.DryRun),
                new ExtrasFinder(new WindowsExtraLocations(_log), new FolderScanner(_log), _log, AppPaths.Bookmarks),
                scheduler,
                pro,
                network,
                passwords),
            new BackupEnvironment(Environment.MachineName, Environment.UserName, Environment.ProcessPath, TimeProvider.System, AppPaths.DataRoot),
            dialogs,
            shell,
            _log,
            options.DryRun);

        // Getting files back only reads from the drive and only adds files to this PC. It never replaces anything.
        var restore = new RestoreViewModel(
            new RestoreServices(drives, new WindowsFolderSource(_log), new RestoreWriter(_log, options.DryRun), passwords),
            new RestoreEnvironment(Environment.MachineName, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), TimeProvider.System),
            dialogs,
            shell,
            _log);

        var viewModel = new MainViewModel(_log, shell, options, backup, restore, licence, dialogs, settings);
        viewModel.FollowLicence();
        backup.FollowPro();
        var window = new MainWindow { DataContext = viewModel };
        MainWindow = window;
        window.Closing += (_, args) =>
        {
            if (backup.IsRunning && !dialogs.Confirm(
                    "Stop the backup and close?",
                    "The backup hasn't finished. If you close AM Backup now, the files copied so far are kept and the next backup carries on from there. Nothing on this PC will be changed.",
                    "Stop and close",
                    "Keep going"))
            {
                args.Cancel = true;
                return;
            }

            if (backup.IsRunning)
            {
                backup.StopCommand.Execute(null);
            }

            if (restore.IsRunning && !dialogs.Confirm(
                    "Stop getting files back and close?",
                    "Not all your files have been put back yet. If you close AM Backup now, the rest won't be. Files already put back stay where they are.",
                    "Stop and close",
                    "Keep going"))
            {
                args.Cancel = true;
                return;
            }

            if (restore.IsRunning)
            {
                restore.StopCommand.Execute(null);
            }
        };
        window.ContentRendered += async (_, _) =>
        {
            _ = viewModel.CheckLicenceInBackground();

            try
            {
                await backup.LoadAsync();
            }
            catch (Exception ex)
            {
                _log.Error("Couldn't get the Back up screen ready.", ex);
            }
        };
        window.Show();
    }

    private LicenceManager CreateLicence(AppSettings settings)
    {
        // Checking a licence sends only the key, AM Software's Polar organisation id and a random
        // id for this PC's activation. Nothing about the PC or its files.
        var polar = settings.Polar ?? new PolarSettings();
        return new LicenceManager(
            new PolarLicenceService(PolarLicenceService.CreateHttpClient(polar), polar),
            new DpapiLicenceStore(AppPaths.Licence),
            _log!,
            DeveloperMode.IsOn());
    }

    /// <summary>Backs up by itself with no window, then closes. Anything the person needs to know is left for the Back up screen.</summary>
    private async Task RunAutomaticAsync(AppOptions options)
    {
        var log = _log!;
        using var running = new Mutex(initiallyOwned: true, AutomaticRunName, out _);
        try
        {
            var licence = CreateLicence(AppSettings.LoadEmbedded());
            await licence.CheckIfDueAsync();
            var isPro = licence.Current.IsPro;
            var runner = new AutoBackupRunner(
                new AutoBackupServices(
                    new WindowsFolderSource(log),
                    new FolderScanner(log),
                    new WithNetworkFolders(new WindowsDriveList(log), new WindowsNetworkSpace(log), () => isPro, AppPaths.DataRoot, log),
                    new BackupWriter(log, options.DryRun),
                    new ExtrasFinder(new WindowsExtraLocations(log), new FolderScanner(log), log, AppPaths.Bookmarks),
                    new DpapiPasswordStore(AppPaths.Passwords, log)),
                log, AppPaths.DataRoot, Environment.MachineName, Environment.UserName, Environment.ProcessPath);
            using var stayAwake = new WindowsShell(log).StayAwake();
            await Task.Run(() => runner.RunAsync(isPro, DateTimeOffset.Now, CancellationToken.None));
        }
        catch (Exception ex)
        {
            log.Error("The automatic backup failed unexpectedly.", ex);
        }
        finally
        {
            running.ReleaseMutex();
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _log?.Info($"{AppInfo.ProductName} closed.");
        if (_singleInstance is not null)
        {
            _singleInstance.ReleaseMutex();
            _singleInstance.Dispose();
        }

        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _log?.Error("Something unexpected went wrong.", e.Exception);
        e.Handled = true;
        MessageWindow.Show(
            MainWindow is { IsVisible: true } ? MainWindow : null,
            "Something went wrong",
            "AM Backup ran into a problem it didn't expect. Nothing on this PC was changed. " +
            "The details have been saved in the log, which you can open with \"View log\" at the bottom of the window.");
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e) =>
        _log?.Error("A serious error closed the app.", e.ExceptionObject as Exception);

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _log?.Error("A background task failed.", e.Exception);
        e.SetObserved();
    }
}
