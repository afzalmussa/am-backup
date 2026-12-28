using AMBackup.Core.Restore;
using AMBackup.ViewModels;

namespace AMBackup.UI.Tests;

public class RestoreViewModelTests
{
    [Fact]
    public async Task Says_so_when_no_backup_is_plugged_in()
    {
        var (model, _, _, _) = RestoreSamples.Restore();

        await model.LoadAsync();

        Assert.True(model.HasNoBackups);
        Assert.False(model.HasBackup);
        Assert.False(model.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Chooses_this_PCs_backup_and_lists_its_files_with_the_newest_copies()
    {
        using var temp = new TempFolder();
        var (model, drives, _, _) = RestoreSamples.Restore();
        drives.Drives.Add(RestoreSamples.DriveWithBackup(temp, "KITCHEN-PC", "letter.txt", "Holiday\\beach.jpg"));

        await model.LoadAsync();

        Assert.True(model.HasBackup);
        Assert.True(model.PutWhereTheyWere);
        Assert.True(model.SelectedPoint!.Point.IsNewest);
        Assert.Equal(2, model.Shown.Count);
        Assert.Equal("2 files.", model.ShownText);
        Assert.False(model.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_backup_from_another_PC_starts_with_a_new_folder_on_the_Desktop()
    {
        using var temp = new TempFolder();
        var (model, drives, _, _) = RestoreSamples.Restore(pcName: "NEW-LAPTOP");
        drives.Drives.Add(RestoreSamples.DriveWithBackup(temp, "KITCHEN-PC", "letter.txt"));

        await model.LoadAsync();

        Assert.False(model.PutWhereTheyWere);
    }

    [Fact]
    public async Task Finding_a_file_keeps_what_was_already_ticked()
    {
        using var temp = new TempFolder();
        var (model, drives, writer, _) = RestoreSamples.Restore();
        drives.Drives.Add(RestoreSamples.DriveWithBackup(temp, "KITCHEN-PC", "letter.txt", "Holiday\\beach.jpg", "Holiday\\sea.jpg"));
        await model.LoadAsync();

        model.Shown.Single(f => f.Name == "letter.txt").IsChecked = true;
        model.SearchText = "holiday";
        Assert.Equal(2, model.Shown.Count);
        model.TickAllShownCommand.Execute(null);
        model.SearchText = "";

        Assert.Equal(3, model.TickedCount);
        Assert.StartsWith("3 files ticked", model.ChosenText, StringComparison.Ordinal);
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(3, writer.Request!.Files.Count);
        Assert.Equal(RestoreDestination.WhereTheyWere, writer.Request.Destination);
        Assert.True(model.IsFinished);
    }

    [Fact]
    public async Task Nothing_is_put_back_unless_the_person_says_yes()
    {
        using var temp = new TempFolder();
        var (model, drives, writer, dialogs) = RestoreSamples.Restore();
        drives.Drives.Add(RestoreSamples.DriveWithBackup(temp, "KITCHEN-PC", "letter.txt"));
        await model.LoadAsync();
        model.TickAllShownCommand.Execute(null);
        dialogs.Answer = false;

        await model.StartCommand.ExecuteAsync(null);

        Assert.Null(writer.Request);
        Assert.True(model.IsChoosing);
        Assert.Contains("(restored)", Assert.Single(dialogs.Asked));
    }

    [Fact]
    public async Task Shows_at_most_500_files_at_once()
    {
        using var temp = new TempFolder();
        var (model, drives, _, _) = RestoreSamples.Restore();
        drives.Drives.Add(RestoreSamples.DriveWithBackup(temp, "KITCHEN-PC", Enumerable.Range(0, 600).Select(i => $"photo{i}.jpg").ToArray()));

        await model.LoadAsync();

        Assert.Equal(RestoreViewModel.MostShown, model.Shown.Count);
        Assert.StartsWith("Showing the first 500 of 600 files", model.ShownText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_locked_backup_needs_its_password_unless_this_PC_remembers_it()
    {
        using var temp = new TempFolder();
        var locked = AMBackup.Core.Locking.BackupLock.Make("blue kettle 42", iterations: 1000);
        var passwords = new FakePasswords();
        var (model, drives, writer, _) = RestoreSamples.Restore(passwords: passwords);
        drives.Drives.Add(RestoreSamples.DriveWithBackup(temp, "KITCHEN-PC", locked, "letter.txt"));
        await model.LoadAsync();
        model.TickAllShownCommand.Execute(null);

        Assert.True(model.NeedsPassword);
        model.Password = "not it";
        await model.StartCommand.ExecuteAsync(null);
        Assert.Null(writer.Request);
        Assert.Equal(AMBackup.Core.Restore.RestoreText.WrongPassword, model.PasswordMessage);

        model.Password = "blue kettle 42";
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal("blue kettle 42", writer.Request!.Password);

        passwords.Remember(locked, "blue kettle 42");
        model.StartAgainCommand.Execute(null);
        Assert.False(model.NeedsPassword);
    }
}
