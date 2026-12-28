using System.IO;
using System.Collections.ObjectModel;
using AMBackup.Core.Backup;
using AMBackup.Core.Logging;
using AMBackup.Core.Platform;
using AMBackup.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AMBackup.ViewModels;

/// <summary>Details of this PC that go into the backup.</summary>
/// <param name="AppPath">This app's .exe, copied to the drive so files can be got back on another PC.</param>
public sealed record BackupEnvironment(string PcName, string UserName, string? AppPath, TimeProvider Clock);

/// <summary>The services the Back up screen uses. Real ones in the app, fakes in the tests.</summary>
public sealed record BackupServices(
    IFolderSource Folders,
    IFolderScanner Scanner,
    IDriveList Drives,
    IBackupWriter Writer);

public enum BackupScreen
{
    Choosing,
    Running,
    Finished,
}

/// <summary>The Back up tab: choose folders, choose a drive, confirm, copy and check, then show what happened.</summary>
public sealed partial class BackupViewModel(BackupServices services, BackupEnvironment environment, IDialogService dialogs, IShell shell, IAppLog log, bool dryRun)
    : ObservableObject
{
    private CancellationTokenSource? _stop;

    /// <summary>The details file on the chosen drive, read once when the drive is chosen. Null if there's no backup there yet.</summary>
    private BackupDetails? _details;

    private BackupPlan? _plan;
    private SpaceCheckResult? _space;

    public bool IsDryRun { get; } = dryRun;

    public ObservableCollection<FolderChoiceViewModel> Folders { get; } = [];

    public ObservableCollection<DriveChoiceViewModel> Drives { get; } = [];

    public ObservableCollection<FileProblem> Problems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChoosing), nameof(IsRunning), nameof(IsFinished))]
    private BackupScreen _screen = BackupScreen.Choosing;

    public bool IsChoosing => Screen == BackupScreen.Choosing;

    public bool IsRunning => Screen == BackupScreen.Running;

    public bool IsFinished => Screen == BackupScreen.Finished;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLooking))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private int _foldersStillLooking;

    public bool IsLooking => FoldersStillLooking > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoDrives))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private DriveChoiceViewModel? _selectedDrive;

    public bool HasNoDrives => Drives.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastBackupText))]
    private string _lastBackupText = "";

    public bool HasLastBackupText => LastBackupText.Length > 0;

    [ObservableProperty]
    private string _planText = "";

    [ObservableProperty]
    private string _spaceText = "";

    [ObservableProperty]
    private bool _spaceIsAProblem;

    [ObservableProperty]
    private string _progressText = "";

    [ObservableProperty]
    private string _currentFile = "";

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _resultHeading = "";

    [ObservableProperty]
    private string _resultBody = "";

    [ObservableProperty]
    private bool _resultIsGood;

    [ObservableProperty]
    private string? _backupFolder;

    public bool HasProblems => Problems.Count > 0;

    /// <summary>Lists the folders and drives, then looks through each folder in the background.</summary>
    public async Task LoadAsync()
    {
        Folders.Clear();
        foreach (var folder in services.Folders.GetFolders())
        {
            Folders.Add(new FolderChoiceViewModel(folder, UpdatePlan));
        }

        RefreshDrives();
        FoldersStillLooking = Folders.Count;

        foreach (var folder in Folders)
        {
            try
            {
                folder.Scan = await Task.Run(() => services.Scanner.Scan(folder.Folder));
            }
            catch (Exception ex)
            {
                log.Error($"Couldn't look through {folder.Folder.Path}.", ex);
                folder.Scan = new FolderScan(folder.Folder, [], [new SkippedItem(folder.Folder.Path, SkipReason.CantRead)]);
            }

            FoldersStillLooking--;
            UpdatePlan();
        }
    }

    [RelayCommand]
    private void RefreshDrives()
    {
        var previous = SelectedDrive?.Drive.Root;
        SelectedDrive = null;
        Drives.Clear();
        foreach (var drive in services.Drives.GetDrives())
        {
            Drives.Add(new DriveChoiceViewModel(drive, OnDriveSelected));
        }

        // Keep the same drive chosen, or choose the only one there is, or the one already holding this PC's backup.
        var keep = Drives.FirstOrDefault(d => string.Equals(d.Drive.Root, previous, StringComparison.OrdinalIgnoreCase))
                   ?? (Drives.Count == 1 ? Drives[0] : null)
                   ?? Drives.FirstOrDefault(d => File.Exists(BackupStore.DetailsPath(PcFolder(d.Drive))));
        if (keep is not null)
        {
            keep.IsSelected = true;
        }
        else
        {
            LoadDetails();
        }

        OnPropertyChanged(nameof(HasNoDrives));
        UpdatePlan();
    }

    private void OnDriveSelected(DriveChoiceViewModel drive)
    {
        foreach (var other in Drives.Where(d => d != drive))
        {
            other.IsSelected = false;
        }

        SelectedDrive = drive;
        LoadDetails();
        UpdatePlan();
    }

    private string PcFolder(BackupDrive drive) => BackupStore.PcFolder(drive.Root, environment.PcName, environment.UserName);

    private void LoadDetails()
    {
        if (SelectedDrive is null)
        {
            _details = null;
            LastBackupText = "";
            return;
        }

        _details = BackupStore.LoadDetails(PcFolder(SelectedDrive.Drive), log);
        LastBackupText = BackupText.LastBackup(_details, environment.Clock.GetLocalNow());
    }

    private IReadOnlyList<FolderScan> ChosenScans() =>
        Folders.Where(f => f.IsChecked && f.Scan is not null).Select(f => f.Scan!).Where(s => s.FileCount > 0).ToList();

    private void UpdatePlan()
    {
        var scans = ChosenScans();
        if (SelectedDrive is null || scans.Count == 0)
        {
            _plan = null;
            _space = null;
            PlanText = scans.Count == 0 ? "Tick at least one folder to back up." : "Choose a drive to save the backup to.";
            SpaceText = "";
            SpaceIsAProblem = false;
        }
        else
        {
            var drive = SelectedDrive.Drive;
            _plan = BackupPlanner.Plan(scans, _details, drive, PcFolder(drive));
            _space = SpaceCheck.Check(drive, _plan);
            PlanText = BackupText.Plan(_plan, drive);
            SpaceText = _plan.ToCopy.Count == 0 && _plan.TooBig.Count == 0 ? "" : BackupText.Space(_space);
            SpaceIsAProblem = _space.Verdict != SpaceVerdict.Fits;
        }

        StartCommand.NotifyCanExecuteChanged();
    }

    private bool CanStart() =>
        Screen == BackupScreen.Choosing && !IsLooking && SelectedDrive is not null && _space is { CanStart: true } && _plan is not null && ChosenScans().Count > 0;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        var drive = SelectedDrive!.Drive;
        var scans = ChosenScans();
        var plan = _plan!;

        if (plan.ToCopy.Count > 0 && !dialogs.Confirm(BackupText.ConfirmHeading, BackupText.ConfirmBody(plan, drive), BackupText.ConfirmYes, BackupText.ConfirmNo))
        {
            log.Info("The person chose not to start the backup.");
            return;
        }

        log.Info($"The person started a backup of {string.Join(", ", scans.Select(s => s.Folder.Name))} to {drive.Root}.");
        Screen = BackupScreen.Running;
        ProgressPercent = 0;
        ProgressText = "Getting ready";
        CurrentFile = "";
        _stop = new CancellationTokenSource();
        StopCommand.NotifyCanExecuteChanged();

        var progress = new Progress<BackupProgress>(p =>
        {
            ProgressText = BackupText.Progress(p);
            CurrentFile = p.CurrentFile;
            ProgressPercent = p.Stage switch
            {
                BackupStage.Copying => p.BytesTotal == 0 ? 100.0 * p.FilesDone / Math.Max(1, p.FilesTotal) : 98.0 * p.BytesDone / p.BytesTotal,
                _ => 100,
            };
        });

        var request = new BackupRequest(drive, scans, environment.PcName, environment.UserName, environment.Clock.GetLocalNow(), environment.AppPath);

        BackupResult result;
        try
        {
            using (shell.StayAwake())
            {
                result = await services.Writer.RunAsync(request, progress, _stop.Token);
            }
        }
        catch (Exception ex)
        {
            log.Error("The backup failed unexpectedly.", ex);
            result = new BackupResult(BackupOutcome.DriveProblem, "", 0, 0, 0, 0, 0, [], IsDryRun);
        }
        finally
        {
            _stop.Dispose();
            _stop = null;
            StopCommand.NotifyCanExecuteChanged();
        }

        ShowResult(result);
    }

    private void ShowResult(BackupResult result)
    {
        Problems.Clear();
        foreach (var problem in result.Problems)
        {
            Problems.Add(problem);
        }

        OnPropertyChanged(nameof(HasProblems));
        ResultHeading = BackupText.ResultHeading(result.Outcome);
        ResultBody = result.DryRun ? BackupText.DryRunResult : BackupText.ResultBody(result);
        ResultIsGood = result.Outcome == BackupOutcome.Done;
        var latest = BackupStore.LatestFolder(result.BackupFolder);
        BackupFolder = !result.DryRun && result.BackupFolder.Length > 0 && Directory.Exists(latest) ? latest : null;
        OpenBackupCommand.NotifyCanExecuteChanged();
        Screen = BackupScreen.Finished;
    }

    private bool CanStop() => _stop is not null;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        log.Info("The person asked to stop the backup.");
        ProgressText = "Stopping after this file";
        _stop?.Cancel();
    }

    private bool HasBackupFolder() => BackupFolder is not null;

    [RelayCommand(CanExecute = nameof(HasBackupFolder))]
    private void OpenBackup() => shell.OpenFolder(BackupFolder!);

    [RelayCommand]
    private async Task BackUpAgainAsync()
    {
        Screen = BackupScreen.Choosing;
        // Look through the folders again, so files changed since are noticed.
        await LoadAsync();
    }
}
