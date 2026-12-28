using System.IO;
using AMBackup.Core.Configuration;
using AMBackup.Core.Logging;
using AMBackup.Core.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AMBackup.ViewModels;

public sealed partial class MainViewModel(IAppLog log, IShell shell, AppOptions options, BackupViewModel backup, RestoreViewModel restore) : ObservableObject
{
    public const int BackUpTab = 0;
    public const int RestoreTab = 1;

    public const string WebsiteAddress = "https://www.amsoftware.uk";

    public string ProductName => AppInfo.ProductName;

    public string VersionText => $"Version {AppInfo.Version}";

    public bool IsDryRun { get; } = options.DryRun;

    /// <summary>The Back up tab.</summary>
    public BackupViewModel Backup { get; } = backup;

    /// <summary>The Get files back tab.</summary>
    public RestoreViewModel Restore { get; } = restore;

    [ObservableProperty]
    private int _selectedTab;

    /// <summary>Looks for backups again each time Get files back is opened, in case a drive was plugged in.</summary>
    partial void OnSelectedTabChanged(int value)
    {
        if (value == RestoreTab && Restore.IsChoosing)
        {
            _ = Restore.LoadAsync();
        }
    }

    [RelayCommand]
    private void OpenWebsite() => shell.OpenWebsite(WebsiteAddress);

    [RelayCommand]
    private void ViewLog()
    {
        log.Info("The person opened the log.");
        if (File.Exists(log.CurrentLogFile))
        {
            shell.OpenFile(log.CurrentLogFile);
        }
        else
        {
            shell.OpenFolder(log.LogDirectory);
        }
    }
}
