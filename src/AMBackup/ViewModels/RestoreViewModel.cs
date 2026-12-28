using System.Collections.ObjectModel;
using System.IO;
using AMBackup.Core.Backup;
using AMBackup.Core.Logging;
using AMBackup.Core.Platform;
using AMBackup.Core.Restore;
using AMBackup.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AMBackup.ViewModels;

/// <summary>The services the Get files back screen uses. Real ones in the app, fakes in the tests.</summary>
/// <param name="Passwords">Passwords remembered on this PC for locked backups, so they needn't be typed again.</param>
public sealed record RestoreServices(IDriveList Drives, IFolderSource Folders, IRestoreWriter Writer, AMBackup.Core.Locking.IPasswordStore? Passwords = null);

/// <param name="DesktopPath">Where a new folder of restored files goes.</param>
public sealed record RestoreEnvironment(string PcName, string DesktopPath, TimeProvider Clock);

/// <summary>One backup in the "Choose a backup" list.</summary>
public sealed partial class BackupChoiceViewModel(FoundBackup backup, string summary, Action<BackupChoiceViewModel> selected) : ObservableObject
{
    public FoundBackup Backup { get; } = backup;

    public string Summary { get; } = summary;

    [ObservableProperty]
    private bool _isSelected;

    partial void OnIsSelectedChanged(bool value)
    {
        if (value)
        {
            selected(this);
        }
    }
}

/// <summary>One date in the "Choose a date" list.</summary>
public sealed record PointChoice(RestorePoint Point, string Name);

/// <summary>One file in the list to tick.</summary>
public sealed partial class RestoreFileChoiceViewModel(RestorableFile file, bool isChecked, Action<RestoreFileChoiceViewModel> changed) : ObservableObject
{
    public RestorableFile File { get; } = file;

    public string Name => File.Path;

    public string Summary => RestoreText.FileSummary(File);

    [ObservableProperty]
    private bool _isChecked = isChecked;

    partial void OnIsCheckedChanged(bool value) => changed(this);
}

/// <summary>The Get files back tab: choose a backup and a date, tick files, choose where they go, then copy them back.</summary>
public sealed partial class RestoreViewModel(RestoreServices services, RestoreEnvironment environment, IDialogService dialogs, IShell shell, IAppLog log)
    : ObservableObject
{
    /// <summary>Only this many files are shown at once, so a backup of 100,000 photos doesn't freeze the screen.</summary>
    public const int MostShown = 500;

    private readonly HashSet<string> _ticked = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<RestorableFile> _files = [];
    private CancellationTokenSource? _stop;

    public ObservableCollection<BackupChoiceViewModel> Backups { get; } = [];

    public ObservableCollection<PointChoice> Points { get; } = [];

    public ObservableCollection<RestoreFileChoiceViewModel> Shown { get; } = [];

    public ObservableCollection<FileProblem> Problems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChoosing), nameof(IsRunning), nameof(IsFinished))]
    private BackupScreen _screen = BackupScreen.Choosing;

    public bool IsChoosing => Screen == BackupScreen.Choosing;

    public bool IsRunning => Screen == BackupScreen.Running;

    public bool IsFinished => Screen == BackupScreen.Finished;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackup))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private BackupChoiceViewModel? _selectedBackup;

    public bool HasBackup => SelectedBackup is not null;

    public bool HasNoBackups => Backups.Count == 0;

    [ObservableProperty]
    private PointChoice? _selectedPoint;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private string _shownText = "";

    [ObservableProperty]
    private string _chosenText = RestoreText.Chosen(0, 0);

    [ObservableProperty]
    private bool _putWhereTheyWere = true;

    [ObservableProperty]
    private string _progressText = "";

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _resultHeading = "";

    [ObservableProperty]
    private string _resultBody = "";

    [ObservableProperty]
    private bool _resultIsGood;

    [ObservableProperty]
    private string? _resultFolder;

    public bool HasProblems => Problems.Count > 0;

    public int TickedCount => _ticked.Count;

    /// <summary>Looks for backups on every drive plugged in.</summary>
    [RelayCommand]
    public async Task LoadAsync()
    {
        var drives = services.Drives.GetDrives();
        var found = await Task.Run(() => BackupCatalogue.Find(drives, log));
        var previous = SelectedBackup?.Backup.PcFolder;
        SelectedBackup = null;
        Backups.Clear();
        var now = environment.Clock.GetLocalNow();
        foreach (var backup in found)
        {
            Backups.Add(new BackupChoiceViewModel(backup, RestoreText.BackupSummary(backup, now), OnBackupSelected));
        }

        OnPropertyChanged(nameof(HasNoBackups));
        var keep = Backups.FirstOrDefault(b => string.Equals(b.Backup.PcFolder, previous, StringComparison.OrdinalIgnoreCase))
                   ?? Backups.FirstOrDefault(b => string.Equals(b.Backup.Details.PcName, environment.PcName, StringComparison.OrdinalIgnoreCase))
                   ?? Backups.FirstOrDefault();
        if (keep is not null)
        {
            keep.IsSelected = true;
        }
        else
        {
            Points.Clear();
            _files = [];
            Refresh();
        }
    }

    private void OnBackupSelected(BackupChoiceViewModel choice)
    {
        foreach (var other in Backups.Where(b => b != choice))
        {
            other.IsSelected = false;
        }

        SelectedBackup = choice;
        log.Info($"The person chose the backup at {choice.Backup.PcFolder}.");

        // On another PC the old folders may not be there, so a new folder on the Desktop is the safer start.
        PutWhereTheyWere = string.Equals(choice.Backup.Details.PcName, environment.PcName, StringComparison.OrdinalIgnoreCase);
        Points.Clear();
        foreach (var point in BackupCatalogue.Points(choice.Backup.Details))
        {
            Points.Add(new PointChoice(point, RestoreText.PointName(point)));
        }

        SelectedPoint = Points.FirstOrDefault();
        PasswordMessage = "";
        OnPropertyChanged(nameof(IsLocked));
        OnPropertyChanged(nameof(NeedsPassword));
    }

    /// <summary>The chosen backup is locked with a password (made with Pro). Getting files back from it is still free.</summary>
    public bool IsLocked => SelectedBackup?.Backup.Details.IsLocked ?? false;

    /// <summary>Locked, and this PC doesn't remember its password.</summary>
    public bool NeedsPassword => IsLocked && Remembered() is null;

    /// <summary>Typed into the password box. Set from the window's code, because password boxes can't be bound.</summary>
    public string Password { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPasswordMessage))]
    private string _passwordMessage = "";

    public bool HasPasswordMessage => PasswordMessage.Length > 0;

    public string LockedNote => RestoreText.LockedNote;

    private string? Remembered() =>
        SelectedBackup?.Backup.Details.Lock is { } locked && services.Passwords?.Get(locked) is { } known && locked.Matches(known) ? known : null;

    partial void OnSelectedPointChanged(PointChoice? value)
    {
        _ticked.Clear();
        _files = SelectedBackup is null || value is null ? [] : BackupCatalogue.FilesAt(SelectedBackup.Backup, value.Point);
        Refresh();
    }

    partial void OnSearchTextChanged(string value) => Refresh();

    private void Refresh()
    {
        var words = SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var matches = _files.Where(f => words.All(w => f.Key.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        Shown.Clear();
        foreach (var file in matches.Take(MostShown))
        {
            Shown.Add(new RestoreFileChoiceViewModel(file, _ticked.Contains(file.Key), OnFileTicked));
        }

        ShownText = _files.Count == 0 ? "" : RestoreText.Shown(Shown.Count, matches.Count);
        UpdateChosen();
    }

    private void OnFileTicked(RestoreFileChoiceViewModel choice)
    {
        if (choice.IsChecked)
        {
            _ticked.Add(choice.File.Key);
        }
        else
        {
            _ticked.Remove(choice.File.Key);
        }

        UpdateChosen();
    }

    private void UpdateChosen()
    {
        var chosen = Chosen();
        ChosenText = RestoreText.Chosen(chosen.Count, chosen.Sum(f => f.Size));
        OnPropertyChanged(nameof(TickedCount));
        StartCommand.NotifyCanExecuteChanged();
    }

    private List<RestorableFile> Chosen() => _files.Where(f => _ticked.Contains(f.Key)).ToList();

    /// <summary>Ticks every file shown, so a whole folder can be ticked by typing its name.</summary>
    [RelayCommand]
    private void TickAllShown()
    {
        foreach (var file in Shown)
        {
            file.IsChecked = true;
        }
    }

    [RelayCommand]
    private void UntickAll()
    {
        _ticked.Clear();
        foreach (var file in Shown)
        {
            file.IsChecked = false;
        }

        UpdateChosen();
    }

    private bool CanStart() => Screen == BackupScreen.Choosing && SelectedBackup is not null && _ticked.Count > 0;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        var files = Chosen();
        var destination = PutWhereTheyWere ? RestoreDestination.WhereTheyWere : RestoreDestination.NewFolderOnDesktop;
        string? password = null;
        if (SelectedBackup!.Backup.Details.Lock is { } locked)
        {
            password = Remembered() ?? Password;
            if (!locked.Matches(password))
            {
                log.Info("The password typed for the locked backup isn't the right one.");
                PasswordMessage = RestoreText.WrongPassword;
                return;
            }

            PasswordMessage = "";
        }
        if (!dialogs.Confirm(RestoreText.ConfirmHeading, RestoreText.ConfirmBody(files.Count, destination), RestoreText.ConfirmYes, RestoreText.ConfirmNo))
        {
            log.Info("The person chose not to get the files back.");
            return;
        }

        log.Info($"The person asked to get back {files.Count} files to {destination}.");
        Screen = BackupScreen.Running;
        ProgressPercent = 0;
        ProgressText = "Getting ready";
        _stop = new CancellationTokenSource();
        StopCommand.NotifyCanExecuteChanged();
        var progress = new Progress<RestoreProgress>(p =>
        {
            ProgressText = RestoreText.Progress(p);
            ProgressPercent = 100.0 * p.FilesDone / Math.Max(1, p.FilesTotal);
        });

        RestoreResult result;
        try
        {
            var request = new RestoreRequest(SelectedBackup!.Backup, files, destination, services.Folders.GetFolders(), environment.DesktopPath,
                environment.Clock.GetLocalNow(), password);
            result = await services.Writer.RunAsync(request, progress, _stop.Token);
        }
        catch (Exception ex)
        {
            log.Error("Getting files back failed unexpectedly.", ex);
            result = new RestoreResult(RestoreOutcome.DoneWithProblems, [], [new FileProblem("", "", BackupText.ProblemCouldNotCopy)], null, false);
        }
        finally
        {
            _stop.Dispose();
            _stop = null;
            StopCommand.NotifyCanExecuteChanged();
        }

        Problems.Clear();
        foreach (var problem in result.Problems)
        {
            Problems.Add(problem);
        }

        OnPropertyChanged(nameof(HasProblems));
        ResultHeading = RestoreText.ResultHeading(result.Outcome);
        ResultBody = RestoreText.ResultBody(result);
        ResultIsGood = result.Outcome == RestoreOutcome.Done;
        ResultFolder = result.DryRun ? null : result.Folder ?? result.Restored.Select(r => Path.GetDirectoryName(r.Target)).FirstOrDefault();
        OpenResultCommand.NotifyCanExecuteChanged();
        Screen = BackupScreen.Finished;
    }

    private bool CanStop() => _stop is not null;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        log.Info("The person asked to stop getting files back.");
        ProgressText = "Stopping after this file";
        _stop?.Cancel();
    }

    private bool HasResultFolder() => ResultFolder is not null;

    [RelayCommand(CanExecute = nameof(HasResultFolder))]
    private void OpenResult() => shell.OpenFolder(ResultFolder!);

    [RelayCommand]
    private void StartAgain()
    {
        Screen = BackupScreen.Choosing;
        UntickAll();
    }
}
