using System.Windows;
using System.Windows.Controls;
using AMBackup.ViewModels;

namespace AMBackup.Views;

public partial class BackupView : UserControl
{
    public BackupView() => InitializeComponent();

    // Password boxes can't be bound, so their words are passed on here. They're never written anywhere.
    private void BackupPassword_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is BackupViewModel model)
        {
            model.Password = BackupPassword.Password;
        }
    }

    private void BackupPasswordAgain_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is BackupViewModel model)
        {
            model.PasswordAgain = BackupPasswordAgain.Password;
        }
    }
}
