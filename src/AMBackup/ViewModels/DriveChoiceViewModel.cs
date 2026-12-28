using AMBackup.Core.Backup;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AMBackup.ViewModels;

/// <summary>One drive in the "Choose where to save it" list.</summary>
public sealed partial class DriveChoiceViewModel(BackupDrive drive, Action<DriveChoiceViewModel> selected) : ObservableObject
{
    public BackupDrive Drive { get; } = drive;

    public string Summary => BackupText.DriveSummary(Drive);

    public string Kind => Drive.IsNetwork ? AMBackup.Core.Network.NetworkText.Kind : Drive.IsRemovable ? "USB drive" : "Hard drive";

    /// <summary>Chooses this drive, as if the person clicked it.</summary>
    public void Select() => IsSelected = true;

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
