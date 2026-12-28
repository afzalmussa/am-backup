using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AMBackup.Core.Configuration;
using AMBackup.ViewModels;
using AMBackup.Views;

namespace AMBackup.UI.Tests;

/// <summary>
/// Loads each window the way the app does. A missing style, broken binding source or bad
/// image path in the XAML throws here instead of on a customer's PC.
/// </summary>
public class WindowSmokeTests
{
    [Fact]
    public void Theme_resources_are_available()
    {
        WpfHost.Run(() =>
        {
            foreach (var key in new[] { "DarkBrush", "MintBrush", "LightBrush", "TextBrush", "HeadingFont", "BodyFont",
                                         "PrimaryButton", "SecondaryButton", "LinkButton", "Card", "ChoiceCheckBox", "ChoiceRadio",
                                         "AppProgressBar", "AppWindowStyle", "MainTabControl", "MainTabItem", "BoolToVisibility" })
            {
                Assert.NotNull(Application.Current.TryFindResource(key));
            }
        });
    }

    [Fact]
    public async Task Main_window_loads_with_the_Back_up_tab()
    {
        var (backup, drives, _, _, _) = Samples.Backup();
        drives.Drives.Add(Samples.Usb());

        await WpfHost.RunAsync(async () =>
        {
            await backup.LoadAsync();
            var window = new MainWindow { DataContext = new MainViewModel(new MemoryLog(), new FakeShell(), AppOptions.Default, backup, RestoreSamples.Restore().Model) };
            var content = (FrameworkElement)window.Content;
            content.Measure(new Size(1040, 760));
            content.Arrange(new Rect(0, 0, 1040, 760));
            content.UpdateLayout();

            // A window that isn't on screen has no template of its own, so search from its content.
            Assert.Equal(["Back up", "Get files back"], FindAll<TabItem>(content).Select(t => t.Header?.ToString()));
            Assert.Contains(FindAll<CheckBox>(content), c => c.IsChecked == true);
            Assert.Contains(FindAll<RadioButton>(content), r => r.IsChecked == true);
        });
    }

    [Fact]
    public async Task Backup_screen_loads_in_every_state()
    {
        var (backup, drives, writer, _, _) = Samples.Backup();
        drives.Drives.Add(Samples.Usb());
        writer.Outcome = AMBackup.Core.Backup.BackupOutcome.DoneWithProblems;

        await WpfHost.RunAsync(async () =>
        {
            var view = new BackupView { DataContext = backup };
            void Layout()
            {
                view.Measure(new Size(1040, 760));
                view.Arrange(new Rect(0, 0, 1040, 760));
                view.UpdateLayout();
            }

            Layout();
            await backup.LoadAsync();
            Layout();
            Assert.Contains(FindAll<TextBlock>(view), t => t.Text == "This PC hasn't been backed up to this drive yet.");

            await backup.StartCommand.ExecuteAsync(null);
            Layout();
            Assert.Contains(FindAll<TextBlock>(view), t => t.Text == "Your backup is finished, but some files aren't in it");
        });
    }

    [Fact]
    public async Task Restore_screen_loads_in_every_state()
    {
        using var temp = new TempFolder();
        var (restore, drives, _, _) = RestoreSamples.Restore();

        await WpfHost.RunAsync(async () =>
        {
            var view = new RestoreView { DataContext = restore };
            void Layout()
            {
                view.Measure(new Size(1040, 760));
                view.Arrange(new Rect(0, 0, 1040, 760));
                view.UpdateLayout();
            }

            await restore.LoadAsync();
            Layout();
            Assert.True(restore.HasNoBackups);

            drives.Drives.Add(RestoreSamples.DriveWithBackup(temp, "KITCHEN-PC", "letter.txt", "photo.jpg"));
            await restore.LoadAsync();
            Layout();
            Assert.Contains(FindAll<TextBlock>(view), t => t.Text == "letter.txt");

            restore.TickAllShownCommand.Execute(null);
            await restore.StartCommand.ExecuteAsync(null);
            Layout();
            Assert.Contains(FindAll<TextBlock>(view), t => t.Text == "Your files are back");
        });
    }

    [Fact]
    public void Licence_window_loads()
    {
        WpfHost.Run(() =>
        {
            var manager = new AMBackup.Core.Licensing.LicenceManager(new ScriptedLicenceService(), new MemoryStore(), new MemoryLog(), false);
            var window = new LicenceWindow { DataContext = new LicenceViewModel(manager, new FakeDialogs(), new FakeShell(), new AppSettings()) };
            window.Show();
            Assert.Contains(FindAll<TextBlock>(window), t => t.Text.Contains("AM Backup Pro", StringComparison.Ordinal));
            window.Close();
        });
    }

    [Fact]
    public void Message_and_choice_windows_load()
    {
        WpfHost.Run(() =>
        {
            _ = new MessageWindow("Heading", "Message");
            _ = new ChoiceWindow(new Choice("Heading", "Body", "No", "Yes"));
        });
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in FindAll<T>(child))
            {
                yield return nested;
            }
        }
    }
}
