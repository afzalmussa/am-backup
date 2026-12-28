using System.IO;
using AMBackup.Core.Configuration;
using AMBackup.Core.Licensing;
using AMBackup.Core.Logging;
using AMBackup.Core.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AMBackup.Services;

namespace AMBackup.ViewModels;

public sealed partial class MainViewModel(IAppLog log, IShell shell, AppOptions options, BackupViewModel backup, RestoreViewModel restore,
    LicenceManager? licence = null, IDialogService? dialogs = null, AppSettings? settings = null) : ObservableObject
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

    /// <summary>"Free version" or "Pro", shown in the header.</summary>
    public string LicenceStatusText => licence is null ? "Free version" : LicenceText.Badge(licence.Current);

    public bool IsPro => licence?.Current.IsPro ?? false;

    public bool CanGetPro => !IsPro && (settings?.HasCheckoutUrl ?? false);

    /// <summary>Call once the window is ready, so the header follows the licence.</summary>
    public void FollowLicence()
    {
        if (licence is not null)
        {
            licence.Changed += () =>
            {
                OnPropertyChanged(nameof(LicenceStatusText));
                OnPropertyChanged(nameof(IsPro));
                OnPropertyChanged(nameof(CanGetPro));
            };
        }
    }

    [RelayCommand]
    private void EnterLicenceKey()
    {
        log.Info("The person opened the licence window.");
        dialogs?.ShowLicence();
    }

    [RelayCommand]
    private void GetPro()
    {
        if (settings is { HasCheckoutUrl: true })
        {
            log.Info("The person opened the Pro checkout page.");
            shell.OpenWebsite(settings.CheckoutUrl!.Trim());
        }
    }

    /// <summary>Checks the licence online if it's due (every 7 days), in the background so the window isn't held up.</summary>
    public Task CheckLicenceInBackground() => licence is null
        ? Task.CompletedTask
        : Task.Run(async () =>
        {
            try
            {
                await licence.CheckIfDueAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                log.Warning("The licence check didn't finish.", ex);
            }
        });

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
