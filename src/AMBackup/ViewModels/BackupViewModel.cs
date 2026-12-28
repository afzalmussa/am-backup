using System.IO;
using System.Collections.ObjectModel;
using AMBackup.Core.Automatic;
using AMBackup.Core.Backup;
using AMBackup.Core.Extras;
using AMBackup.Core.Locking;
using AMBackup.Core.Logging;
using AMBackup.Core.Network;
using AMBackup.Core.Status;
using AMBackup.Core.Platform;
using AMBackup.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AMBackup.ViewModels;

/// <summary>Details of this PC that go into the backup.</summary>
/// <param name="AppPath">This app's .exe, copied to the drive so files can be got back on another PC.</param>
/// <param name="DataFolder">The app's own folder on this PC, where the note of the last backup is kept. Null in tests that don't need it.</param>
public sealed record BackupEnvironment(string PcName, string UserName, string? AppPath, TimeProvider Clock, string? DataFolder = null);

/// <summary>The services the Back up screen uses. Real ones in the app, fakes in the tests.</summary>
public sealed record BackupServices(
    IFolderSource Folders,
    IFolderScanner Scanner,
    IDriveList Drives,
    IBackupWriter Writer,
    IExtrasFinder? Extras = null,
    IAutoBackupScheduler? Scheduler = null,
    IProAccess? Pro = null,
    INetworkSpace? Network = null,
    AMBackup.Core.Locking.IPasswordStore? Passwords = null);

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
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(ForgetNetworkFolderCommand))]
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

    [ObservableProperty]
    private StatusLevel _statusLevel = StatusLevel.Overdue;

    [ObservableProperty]
    private string _statusHeading = "";

    [ObservableProperty]
    private string _statusDetail = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOfferClear))]
    private ClearingPlan? _clearingPlan;

    [ObservableProperty]
    private string _clearOfferText = "";

    /// <summary>The drive is too full, and clearing the oldest older copies would make enough room.</summary>
    public bool CanOfferClear => ClearingPlan is { Versions.Count: > 0 } plan && _space is { } space && plan.IsEnough(space.ShortBy);

    /// <summary>Shows how up to date the backup is, from the note on this PC, so it works with the drive unplugged.</summary>
    public void UpdateStatus()
    {
        var note = environment.DataFolder is null ? null : LastBackupNote.Load(environment.DataFolder, log);
        var status = StatusText.For(note, environment.Clock.GetLocalNow());
        StatusLevel = status.Level;
        StatusHeading = status.Heading;
        StatusDetail = status.Detail;
        var autoNote = environment.DataFolder is null ? null : AutoRunNote.Load(environment.DataFolder, log);
        AutoNoteText = autoNote is null ? "" : AutoText.Note(autoNote, environment.Clock.GetLocalNow());
        OnPropertyChanged(nameof(HasAutoNote));
    }

    // Pro: backing up by itself.

    public bool IsPro => services.Pro?.IsPro ?? false;

    public bool CanGetPro => services.Pro?.CanGetPro ?? false;

    /// <summary>Shown when the person can't switch it on: Pro is off, or there's no Task Scheduler (tests).</summary>
    public bool ShowsProOffer => !IsPro;

    public bool CanUseAutomatic => IsPro && services.Scheduler is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomaticText))]
    private bool _automaticIsOn;

    [ObservableProperty]
    private bool _isHourly;

    public string AutomaticText => AutomaticIsOn ? AutoText.OnText : AutoText.OffText;

    [ObservableProperty]
    private string _autoNoteText = "";

    public bool HasAutoNote => AutoNoteText.Length > 0;

    private AutoBackupSettings Settings => environment.DataFolder is null ? new() : AutoBackupSettings.Load(environment.DataFolder, log);

    private void SaveSettings(AutoBackupSettings settings)
    {
        if (environment.DataFolder is not null && !IsDryRun)
        {
            settings.Save(environment.DataFolder, log);
        }
    }

    /// <summary>Call once, so the Pro parts follow the licence.</summary>
    public void FollowPro()
    {
        if (services.Pro is { } pro)
        {
            pro.Changed += RefreshPro;
        }

        RefreshPro();
    }

    private void RefreshPro()
    {
        var settings = Settings;
        AutomaticIsOn = CanUseAutomatic && settings.Automatic;
        IsHourly = settings.Frequency == AutoBackupFrequency.Hourly;
        OnPropertyChanged(nameof(IsPro));
        OnPropertyChanged(nameof(CanGetPro));
        OnPropertyChanged(nameof(ShowsProOffer));
        OnPropertyChanged(nameof(CanUseAutomatic));
        OnPropertyChanged(nameof(CanUseNetwork));
        RefreshLock();
        TurnOnAutomaticCommand.NotifyCanExecuteChanged();
        AddNetworkFolderCommand.NotifyCanExecuteChanged();
    }

    // Pro: locking a backup with a password.

    /// <summary>A new backup on the chosen drive can be locked with a password.</summary>
    public bool CanOfferLock => IsPro && SelectedDrive is not null && _details is null;

    /// <summary>The backup on the chosen drive is locked with a password.</summary>
    public bool IsLockedBackup => _details?.IsLocked ?? false;

    /// <summary>Locked, and this PC doesn't remember the password.</summary>
    public bool NeedsPassword => IsLockedBackup && RememberedPassword() is null;

    public bool ShowsPasswordBoxes => (CanOfferLock && LockNewBackup) || NeedsPassword;

    public bool ShowsRepeatBox => CanOfferLock && LockNewBackup;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPasswordBoxes), nameof(ShowsRepeatBox))]
    private bool _lockNewBackup;

    [ObservableProperty]
    private bool _rememberPassword = true;

    /// <summary>Set from the window's code, because password boxes can't be bound. Never logged or saved unless remembered.</summary>
    public string Password { get; set; } = "";

    public string PasswordAgain { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPasswordMessage))]
    private string _passwordMessage = "";

    public bool HasPasswordMessage => PasswordMessage.Length > 0;

    public string LockOffer => LockText.Offer;

    public string LockedNote => LockText.LockedNote;

    private string? RememberedPassword() =>
        _details?.Lock is { } locked && services.Passwords?.Get(locked) is { } known && locked.Matches(known) ? known : null;

    private void RefreshLock()
    {
        OnPropertyChanged(nameof(CanOfferLock));
        OnPropertyChanged(nameof(IsLockedBackup));
        OnPropertyChanged(nameof(NeedsPassword));
        OnPropertyChanged(nameof(ShowsPasswordBoxes));
        OnPropertyChanged(nameof(ShowsRepeatBox));
    }

    /// <summary>The password to use for this backup, or why not. Null password with no problem means no lock.</summary>
    private (string? Password, string? Problem) ChoosePassword()
    {
        if (_details?.Lock is { } locked)
        {
            var password = RememberedPassword() ?? Password;
            return locked.Matches(password) ? (password, null) : (null, LockText.WrongPassword);
        }

        if (!CanOfferLock || !LockNewBackup)
        {
            return (null, null);
        }

        if (Password.Length < AMBackup.Core.Locking.BackupLock.MinimumLength)
        {
            return (null, LockText.TooShort);
        }

        if (!BackupLock.IsAllowed(Password))
        {
            return (null, LockText.NotPlain);
        }

        return Password == PasswordAgain ? (Password, null) : (null, LockText.DoNotMatch);
    }

    // Pro: network folders.

    public bool CanUseNetwork => IsPro && services.Network is not null && environment.DataFolder is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddNetworkFolderCommand))]
    private string _networkPath = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNetworkMessage))]
    private string _networkMessage = "";

    public bool HasNetworkMessage => NetworkMessage.Length > 0;

    private bool CanAddNetworkFolder() => CanUseNetwork && NetworkPath.Trim().Length > 0;

    /// <summary>Checks the folder can be reached and written to, then adds it to the list of places to back up to.</summary>
    [RelayCommand(CanExecute = nameof(CanAddNetworkFolder))]
    private async Task AddNetworkFolderAsync()
    {
        var folder = NetworkFolder.Normalise(NetworkPath);
        if (folder is null)
        {
            NetworkMessage = NetworkText.NotAnAddress;
            return;
        }

        var settings = Settings;
        if (settings.NetworkFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            NetworkMessage = NetworkText.AlreadyAdded;
            return;
        }

        log.Info($"The person added the network folder {folder}.");
        NetworkMessage = "Checking the folder";
        var problem = await Task.Run(() => NetworkFolder.Describe(folder, services.Network!) is null ? NetworkText.CantReach : NetworkFolder.CheckCanWrite(folder, log));
        if (problem is not null)
        {
            NetworkMessage = problem;
            return;
        }

        Settings.WithNetworkFolder(folder).Save(environment.DataFolder!, log);
        NetworkPath = "";
        NetworkMessage = "";
        RefreshDrives();
        Drives.FirstOrDefault(d => string.Equals(d.Drive.Root, folder, StringComparison.OrdinalIgnoreCase))?.Select();
    }

    private bool CanForgetNetworkFolder() => SelectedDrive is { Drive.IsNetwork: true };

    /// <summary>Takes the chosen network folder off the list. The backup in it is left as it is.</summary>
    [RelayCommand(CanExecute = nameof(CanForgetNetworkFolder))]
    private void ForgetNetworkFolder()
    {
        var folder = SelectedDrive!.Drive.Root;
        log.Info($"The person took the network folder {folder} off the list.");
        var settings = Settings;
        (settings with { NetworkFolders = settings.NetworkFolders.Where(f => !string.Equals(f, folder, StringComparison.OrdinalIgnoreCase)).ToList() })
            .Save(environment.DataFolder!, log);
        RefreshDrives();
    }

    private bool CanTurnOnAutomatic() => CanUseAutomatic && !AutomaticIsOn;

    [RelayCommand(CanExecute = nameof(CanTurnOnAutomatic))]
    private void TurnOnAutomatic()
    {
        log.Info("The person switched on backing up by itself.");
        if (IsDryRun)
        {
            log.Info("Test mode: the task wasn't added.");
            return;
        }

        if (!services.Scheduler!.TurnOn())
        {
            dialogs.ShowMessage(AutoText.Heading, AutoText.CouldNotTurnOn);
            return;
        }

        SaveSettings(Settings with { Automatic = true });
        RememberTicked();
        AutomaticIsOn = true;
        TurnOnAutomaticCommand.NotifyCanExecuteChanged();
        TurnOffAutomaticCommand.NotifyCanExecuteChanged();
    }

    private bool CanTurnOffAutomatic() => AutomaticIsOn;

    [RelayCommand(CanExecute = nameof(CanTurnOffAutomatic))]
    private void TurnOffAutomatic()
    {
        log.Info("The person switched off backing up by itself.");
        if (services.Scheduler is { } scheduler && !IsDryRun && !scheduler.TurnOff())
        {
            dialogs.ShowMessage(AutoText.Heading, AutoText.CouldNotTurnOff);
            return;
        }

        SaveSettings(Settings with { Automatic = false });
        AutomaticIsOn = false;
        TurnOnAutomaticCommand.NotifyCanExecuteChanged();
        TurnOffAutomaticCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsHourlyChanged(bool value)
    {
        var settings = Settings;
        var frequency = value ? AutoBackupFrequency.Hourly : AutoBackupFrequency.Daily;
        if (settings.Frequency != frequency)
        {
            log.Info($"The person chose to back up by itself {(value ? "every hour" : "once a day")}.");
            SaveSettings(settings with { Frequency = frequency });
        }
    }

    [RelayCommand]
    private void GetPro() => services.Pro?.GetPro();

    /// <summary>Remembers which folders are unticked, so backing up by itself copies the same ones.</summary>
    private void RememberTicked()
    {
        if (Folders.Count == 0 || IsLooking)
        {
            return;
        }

        SaveSettings(Settings with { Unticked = Folders.Where(f => !f.IsChecked).Select(f => f.Folder.Name).ToList() });
    }

    /// <summary>Lists the folders and drives, then looks through each folder in the background.</summary>
    public async Task LoadAsync()
    {
        UpdateStatus();
        Folders.Clear();
        var personal = services.Folders.GetFolders();
        // The same folders as last time stay unticked.
        var remembered = Settings;
        foreach (var folder in personal)
        {
            Folders.Add(new FolderChoiceViewModel(folder, UpdatePlan) { IsChecked = remembered.Wants(folder) });
        }

        RefreshDrives();
        // One more for the extras, which are looked for once the folders are done.
        FoldersStillLooking = Folders.Count + (services.Extras is null ? 0 : 1);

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

        if (services.Extras is { } extras)
        {
            try
            {
                foreach (var extra in await Task.Run(() => extras.Find(personal)))
                {
                    Folders.Add(new FolderChoiceViewModel(extra.Folder, UpdatePlan) { Scan = extra, IsChecked = remembered.Wants(extra.Folder) });
                }
            }
            catch (Exception ex)
            {
                log.Error("Couldn't look for Outlook email, game saves and bookmarks.", ex);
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
        PasswordMessage = "";
        RefreshLock();
    }

    /// <summary>
    /// The ticked folders. Files in an extra that sit inside a ticked folder, such as Documents\My Games
    /// when Documents is ticked, are left out of the extra so they're only copied once.
    /// </summary>
    private IReadOnlyList<FolderScan> ChosenScans() =>
        ExtrasOverlap.Trim(Folders.Where(f => f.IsChecked && f.Scan is not null).Select(f => f.Scan!).ToList());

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

        ClearingPlan = _space is { Verdict: SpaceVerdict.NotEnoughSpace } full && _details is { OlderVersions.Count: > 0 }
            ? OlderVersionsCleaner.Plan(_details, full.ShortBy)
            : null;
        ClearOfferText = ClearingPlan is { Versions.Count: > 0 } offer && _space is not null ? BackupText.ClearOfferText(offer, _space.ShortBy) : "";
        OnPropertyChanged(nameof(CanOfferClear));
        StartCommand.NotifyCanExecuteChanged();
        ClearOlderVersionsCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Only after the person says yes: deletes the oldest older copies on the drive to make room.</summary>
    [RelayCommand(CanExecute = nameof(CanOfferClear))]
    private void ClearOlderVersions()
    {
        if (ClearingPlan is not { } plan || _details is null || SelectedDrive is null)
        {
            return;
        }

        if (!dialogs.Confirm(BackupText.ClearHeading, BackupText.ClearBody(plan), BackupText.ClearYes, BackupText.ConfirmNo))
        {
            log.Info("The person chose not to clear older copies.");
            return;
        }

        if (IsDryRun)
        {
            log.Info($"Test mode: would clear {plan.Versions.Count} older copies ({plan.Bytes} bytes). Nothing was deleted.");
            return;
        }

        try
        {
            OlderVersionsCleaner.Clear(PcFolder(SelectedDrive.Drive), _details, plan, log);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error("Couldn't clear older copies.", ex);
            dialogs.ShowMessage("Older copies weren't all cleared", "Some older copies couldn't be cleared from the drive. The details are in the log.");
        }

        // Reads the drive's free space and the details file again.
        RefreshDrives();
    }

    private bool CanStart() =>
        Screen == BackupScreen.Choosing && !IsLooking && SelectedDrive is not null && _space is { CanStart: true } && _plan is not null && ChosenScans().Count > 0;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        var drive = SelectedDrive!.Drive;
        var scans = ChosenScans();
        var plan = _plan!;
        var (password, passwordProblem) = ChoosePassword();
        if (passwordProblem is not null)
        {
            log.Info("The backup didn't start: the password wasn't right.");
            PasswordMessage = passwordProblem;
            return;
        }

        PasswordMessage = "";
        if (password is not null && _details is null && !dialogs.Confirm(LockText.ConfirmHeading, LockText.ConfirmBody, LockText.ConfirmYes, BackupText.ConfirmNo))
        {
            log.Info("The person chose not to lock the new backup after all.");
            return;
        }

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

        var request = new BackupRequest(drive, scans, environment.PcName, environment.UserName, environment.Clock.GetLocalNow(), environment.AppPath,
            KeepOlderVersions: IsPro, Password: password);
        RememberTicked();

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

        if (password is not null && RememberPassword && !result.DryRun && services.Passwords is { } passwords
            && BackupStore.LoadDetails(PcFolder(drive), log)?.Lock is { } made && made.Matches(password))
        {
            passwords.Remember(made, password);
            log.Info("The backup's password is remembered on this PC.");
        }

        if (!result.DryRun && environment.DataFolder is { } data && result.BackupFolder.Length > 0)
        {
            var fresh = services.Drives.GetDrives().FirstOrDefault(d => string.Equals(d.Root, drive.Root, StringComparison.OrdinalIgnoreCase)) ?? drive;
            var complete = result.Outcome is BackupOutcome.Done or BackupOutcome.DoneWithProblems;
            new LastBackupNote(request.When, complete, fresh.Label, fresh.Root, fresh.FreeBytes, fresh.TotalBytes).Save(data, log);
            if (result.Outcome == BackupOutcome.Done)
            {
                AutoRunNote.Clear(data, log);
            }

            UpdateStatus();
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
