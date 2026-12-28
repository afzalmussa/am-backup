using System.Windows;
using System.Windows.Controls;
using AMBackup.ViewModels;

namespace AMBackup.Views;

public partial class RestoreView : UserControl
{
    public RestoreView() => InitializeComponent();

    // A password box can't be bound, so its words are passed on here. They're never written anywhere.
    private void RestorePassword_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is RestoreViewModel model)
        {
            model.Password = RestorePassword.Password;
        }
    }
}
