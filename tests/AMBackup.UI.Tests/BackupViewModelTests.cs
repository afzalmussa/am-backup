using AMBackup.Core.Backup;
using AMBackup.Core.Automatic;
using AMBackup.Core.Locking;
using AMBackup.Core.Status;
using AMBackup.ViewModels;

namespace AMBackup.UI.Tests;

public class BackupViewModelTests
{
    [Fact]
    public async Task Lists_the_folders_all_ticked_with_a_note_on_OneDrive_folders()
    {
        var (model, drives, _, _, _) = Samples.Backup();
        drives.Drives.Add(Samples.Usb());

        await model.LoadAsync();

        Assert.Equal(["Desktop", "Documents", "Pictures"], model.Folders.Select(f => f.Name));
        Assert.All(model.Folders, f => Assert.True(f.IsChecked));
        Assert.Contains("OneDrive", model.Folders[1].Note);
        Assert.Contains("shortcut", model.Folders[0].Note);
        Assert.Equal("2 files, 2.93 KB", model.Folders[0].Summary);
        Assert.False(model.IsLooking);
    }

    [Fact]
    public async Task Chooses_the_drive_when_there_is_only_one_and_says_it_has_no_backup_yet()
    {
        var (model, drives, _, _, _) = Samples.Backup();
        drives.Drives.Add(Samples.Usb());

        await model.LoadAsync();

        Assert.Equal(@"E:\", model.SelectedDrive?.Drive.Root);
        Assert.True(model.StartCommand.CanExecute(null));
        Assert.Contains("will be copied to SANDISK", model.PlanText);
        Assert.Equal("This PC hasn't been backed up to this drive yet.", model.LastBackupText);
    }

    [Fact]
    public async Task Waits_for_the_person_to_choose_when_there_are_several_drives()
    {
        var (model, drives, _, _, _) = Samples.Backup();
        drives.Drives.Add(Samples.Usb(root: @"Y:\"));
        drives.Drives.Add(Samples.Usb(root: @"Z:\"));

        await model.LoadAsync();

        Assert.Null(model.SelectedDrive);
        Assert.False(model.StartCommand.CanExecute(null));

        model.Drives[1].IsSelected = true;

        Assert.Equal(@"Z:\", model.SelectedDrive?.Drive.Root);
        Assert.False(model.Drives[0].IsSelected);
        Assert.True(model.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Picks_the_drive_that_already_holds_this_PCs_backup()
    {
        using var temp = new TempFolder();
        var withBackup = Samples.Usb(root: temp.Combine("F") + Path.DirectorySeparatorChar);
        var pcFolder = BackupStore.PcFolder(withBackup.Root, "KITCHEN-PC", "jo");
        Directory.CreateDirectory(pcFolder);
        var now = DateTimeOffset.Now;
        BackupStore.SaveDetails(pcFolder, new BackupDetails
        {
            AppVersion = "0.1.0", PcName = "KITCHEN-PC", UserName = "jo", FirstBackup = now, LastBackup = now,
            LastBackupComplete = true, LastCompleteBackup = now, Folders = [], Files = [],
        });
        var (model, drives, _, _, _) = Samples.Backup();
        drives.Drives.Add(Samples.Usb(root: temp.Combine("E") + Path.DirectorySeparatorChar));
        drives.Drives.Add(withBackup);

        await model.LoadAsync();

        Assert.Equal(withBackup.Root, model.SelectedDrive?.Drive.Root);
        Assert.StartsWith("Last backed up to this drive today", model.LastBackupText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Says_so_when_no_drive_is_plugged_in_and_finds_one_after_Look_again()
    {
        var (model, drives, _, _, _) = Samples.Backup();
        await model.LoadAsync();

        Assert.True(model.HasNoDrives);
        Assert.False(model.StartCommand.CanExecute(null));

        drives.Drives.Add(Samples.Usb());
        model.RefreshDrivesCommand.Execute(null);

        Assert.False(model.HasNoDrives);
        Assert.True(model.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Will_not_start_when_the_drive_is_too_small()
    {
        var (model, drives, _, _, _) = Samples.Backup();
        drives.Drives.Add(Samples.Usb(free: 1 * Samples.GB));

        await model.LoadAsync();

        Assert.True(model.SpaceIsAProblem);
        Assert.Contains("hasn't got enough room", model.SpaceText);
        Assert.False(model.StartCommand.CanExecute(null));

        model.Folders[2].IsChecked = false;

        Assert.True(model.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Nothing_starts_unless_the_person_says_yes()
    {
        var (model, drives, writer, dialogs, _) = Samples.Backup();
        drives.Drives.Add(Samples.Usb());
        await model.LoadAsync();
        dialogs.Answer = false;

        await model.StartCommand.ExecuteAsync(null);

        Assert.Null(writer.Request);
        Assert.True(model.IsChoosing);
        Assert.Contains("Nothing on this PC is changed or deleted", Assert.Single(dialogs.Asked));
    }

    [Fact]
    public async Task Backs_up_only_the_ticked_folders()
    {
        var (model, drives, writer, _, shell) = Samples.Backup();
        drives.Drives.Add(Samples.Usb());
        await model.LoadAsync();
        model.Folders[1].IsChecked = false;

        await model.StartCommand.ExecuteAsync(null);

        Assert.Equal(["Desktop", "Pictures"], writer.Request!.Folders.Select(f => f.Folder.Name));
        Assert.Equal("KITCHEN-PC", writer.Request.PcName);
        Assert.Equal("jo", writer.Request.UserName);
        Assert.True(model.IsFinished);
        Assert.True(model.ResultIsGood);
        Assert.Equal("Your backup is up to date", model.ResultHeading);
        Assert.Equal(0, shell.Awake);
    }

    [Fact]
    public async Task Lists_the_files_that_are_not_in_the_backup()
    {
        var (model, drives, writer, _, _) = Samples.Backup();
        drives.Drives.Add(Samples.Usb());
        writer.Outcome = BackupOutcome.DoneWithProblems;
        await model.LoadAsync();

        await model.StartCommand.ExecuteAsync(null);

        Assert.False(model.ResultIsGood);
        Assert.True(model.HasProblems);
        Assert.Equal("accounts.pst", Assert.Single(model.Problems).Path);
    }

    [Fact]
    public async Task Keeps_the_PC_awake_and_can_be_stopped_while_it_runs()
    {
        var (model, drives, writer, _, shell) = Samples.Backup();
        drives.Drives.Add(Samples.Usb());
        writer.Gate = new TaskCompletionSource();
        await model.LoadAsync();

        var running = model.StartCommand.ExecuteAsync(null);
        Assert.True(model.IsRunning);
        Assert.Equal(1, shell.Awake);
        Assert.True(model.StopCommand.CanExecute(null));

        model.StopCommand.Execute(null);
        writer.Gate.SetResult();
        await running;

        Assert.Equal("The backup was stopped", model.ResultHeading);
        Assert.False(model.StopCommand.CanExecute(null));
        Assert.Equal(0, shell.Awake);
    }

    [Fact]
    public async Task Opens_the_Latest_folder_when_finished()
    {
        using var temp = new TempFolder();
        Directory.CreateDirectory(BackupStore.LatestFolder(temp.Path));
        var (model, drives, writer, _, shell) = Samples.Backup();
        writer.Folder = temp.Path;
        drives.Drives.Add(Samples.Usb());
        await model.LoadAsync();
        await model.StartCommand.ExecuteAsync(null);

        model.OpenBackupCommand.Execute(null);

        Assert.Equal(BackupStore.LatestFolder(temp.Path), Assert.Single(shell.Opened));
    }

    [Fact]
    public async Task Back_up_again_returns_to_the_choices()
    {
        var (model, drives, _, _, _) = Samples.Backup();
        drives.Drives.Add(Samples.Usb());
        await model.LoadAsync();
        await model.StartCommand.ExecuteAsync(null);

        await model.BackUpAgainCommand.ExecuteAsync(null);

        Assert.True(model.IsChoosing);
        Assert.True(model.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Shows_red_before_the_first_backup_and_green_after_it()
    {
        using var temp = new TempFolder();
        var (model, drives, _, _, _) = Samples.Backup(dataFolder: temp.Path);
        drives.Drives.Add(Samples.Usb());
        await model.LoadAsync();

        Assert.Equal(StatusLevel.Overdue, model.StatusLevel);
        Assert.Equal("Not backed up yet", model.StatusHeading);

        await model.StartCommand.ExecuteAsync(null);

        Assert.Equal(StatusLevel.Good, model.StatusLevel);
        Assert.StartsWith("Last backed up today", model.StatusHeading, StringComparison.Ordinal);
        Assert.Contains("SANDISK", model.StatusDetail);
    }

    [Fact]
    public async Task Lists_the_extras_after_the_folders_and_copies_game_saves_in_Documents_once()
    {
        var folder = new SourceFolder(FolderKind.GameSaves, "Game saves", @"C:\Users\Jo\Saved Games", false);
        var games = new FolderScan(folder,
        [
            new ScannedFile(@"C:\Users\Jo\Saved Games\Quest\slot1.sav", @"Saved Games\Quest\slot1.sav", 100, DateTime.UtcNow),
            new ScannedFile(@"C:\Users\Jo\OneDrive\Documents\My Games\Racer\save.dat", @"My Games\Racer\save.dat", 200, DateTime.UtcNow),
        ], []);
        var (model, drives, writer, _, _) = Samples.Backup(extras: new FakeExtras(games));
        drives.Drives.Add(Samples.Usb());

        await model.LoadAsync();

        Assert.Equal("Game saves", model.Folders[^1].Name);
        Assert.Contains("Saved Games", model.Folders[^1].Note);
        await model.StartCommand.ExecuteAsync(null);
        var copied = writer.Request!.Folders.Single(f => f.Folder.Kind == FolderKind.GameSaves);
        Assert.Equal(@"Saved Games\Quest\slot1.sav", Assert.Single(copied.Files).RelativePath);
    }

    [Fact]
    public async Task Offers_to_clear_the_oldest_older_copies_when_the_drive_is_full_and_only_after_a_yes()
    {
        using var temp = new TempFolder();
        var drive = Samples.Usb(free: 2 * Samples.GB, root: temp.Combine("USB") + Path.DirectorySeparatorChar);
        var pc = BackupStore.PcFolder(drive.Root, "KITCHEN-PC", "jo");
        var versionFile = Path.Combine(pc, "Older versions", "2026-12-01 1000", "Pictures", "film.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(versionFile)!);
        File.WriteAllText(versionFile, "old film");
        var when = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        BackupStore.SaveDetails(pc, new BackupDetails
        {
            AppVersion = "0.4.0", PcName = "KITCHEN-PC", UserName = "jo", FirstBackup = when, LastBackup = when, LastBackupComplete = true,
            LastCompleteBackup = when, Folders = [], Files = [],
            OlderVersions = [new OlderVersion("Pictures", "film.mp4", 5 * Samples.GB, "aa", when.UtcDateTime, when, when.AddDays(1), Path.GetRelativePath(pc, versionFile))],
        });
        var (model, drives, _, dialogs, _) = Samples.Backup();
        drives.Drives.Add(drive);
        await model.LoadAsync();

        Assert.True(model.SpaceIsAProblem);
        Assert.True(model.CanOfferClear);
        Assert.Contains("which is enough", model.ClearOfferText);

        dialogs.Answer = false;
        model.ClearOlderVersionsCommand.Execute(null);
        Assert.True(File.Exists(versionFile));

        dialogs.Answer = true;
        model.ClearOlderVersionsCommand.Execute(null);
        Assert.False(File.Exists(versionFile));
        Assert.Empty(BackupStore.LoadDetails(pc, new MemoryLog())!.OlderVersions!);
    }
    [Fact]
    public async Task Free_backups_replace_changed_files_and_Pro_backups_keep_the_older_version()
    {
        var (free, freeDrives, freeWriter, _, _) = Samples.Backup(pro: new FakePro(false));
        freeDrives.Drives.Add(Samples.Usb());
        await free.LoadAsync();
        await free.StartCommand.ExecuteAsync(null);
        Assert.False(freeWriter.Request!.KeepOlderVersions);

        var (pro, proDrives, proWriter, _, _) = Samples.Backup(pro: new FakePro(true));
        proDrives.Drives.Add(Samples.Usb());
        await pro.LoadAsync();
        await pro.StartCommand.ExecuteAsync(null);
        Assert.True(proWriter.Request!.KeepOlderVersions);
    }

    [Fact]
    public async Task Backing_up_by_itself_is_offered_with_Pro_and_switched_on_only_when_asked()
    {
        using var temp = new TempFolder();
        var scheduler = new FakeScheduler();
        var pro = new FakePro(false);
        var (model, drives, _, _, _) = Samples.Backup(dataFolder: temp.Path, scheduler: scheduler, pro: pro);
        drives.Drives.Add(Samples.Usb());
        await model.LoadAsync();
        model.FollowPro();

        Assert.True(model.ShowsProOffer);
        Assert.False(model.CanUseAutomatic);
        Assert.False(model.TurnOnAutomaticCommand.CanExecute(null));
        model.GetProCommand.Execute(null);
        Assert.Equal(1, pro.CheckoutsOpened);

        pro.Switch(true);
        Assert.True(model.CanUseAutomatic);
        Assert.False(model.AutomaticIsOn);
        Assert.False(scheduler.On);

        model.Folders.Single(f => f.Name == "Pictures").IsChecked = false;
        model.IsHourly = true;
        model.TurnOnAutomaticCommand.Execute(null);

        Assert.True(scheduler.On);
        Assert.True(model.AutomaticIsOn);
        var saved = AutoBackupSettings.Load(temp.Path, new MemoryLog());
        Assert.True(saved.Automatic);
        Assert.Equal(AutoBackupFrequency.Hourly, saved.Frequency);
        Assert.Equal(["Pictures"], saved.Unticked);

        model.TurnOffAutomaticCommand.Execute(null);
        Assert.False(scheduler.On);
        Assert.False(AutoBackupSettings.Load(temp.Path, new MemoryLog()).Automatic);
    }

    [Fact]
    public async Task Says_so_when_the_task_could_not_be_added()
    {
        using var temp = new TempFolder();
        var (model, drives, _, dialogs, _) = Samples.Backup(dataFolder: temp.Path, scheduler: new FakeScheduler { Works = false }, pro: new FakePro(true));
        drives.Drives.Add(Samples.Usb());
        await model.LoadAsync();
        model.FollowPro();

        model.TurnOnAutomaticCommand.Execute(null);

        Assert.False(model.AutomaticIsOn);
        Assert.Equal(AutoText.CouldNotTurnOn, Assert.Single(dialogs.Messages));
    }

    [Fact]
    public async Task Remembers_unticked_folders_and_shows_what_a_backup_by_itself_could_not_do()
    {
        using var temp = new TempFolder();
        new AutoBackupSettings { Unticked = ["Pictures"] }.Save(temp.Path, new MemoryLog());
        new AutoRunNote(DateTimeOffset.Now, "The automatic backup to SANDISK didn't run because the drive needs 2 GB more free space.").Save(temp.Path, new MemoryLog());
        var (model, drives, _, _, _) = Samples.Backup(dataFolder: temp.Path);
        drives.Drives.Add(Samples.Usb());

        await model.LoadAsync();

        Assert.False(model.Folders.Single(f => f.Name == "Pictures").IsChecked);
        Assert.True(model.Folders.Single(f => f.Name == "Desktop").IsChecked);
        Assert.True(model.HasAutoNote);
        Assert.StartsWith("Today at", model.AutoNoteText, StringComparison.Ordinal);

        await model.StartCommand.ExecuteAsync(null);
        Assert.False(model.HasAutoNote);
    }

    [Fact]
    public async Task Network_folders_are_Pro_and_only_real_network_addresses_are_added()
    {
        using var temp = new TempFolder();
        var pro = new FakePro(false);
        var (model, drives, _, _, _) = Samples.Backup(dataFolder: temp.Path, pro: pro, network: new FakeNetworkSpace());
        drives.Drives.Add(Samples.Usb());
        await model.LoadAsync();
        model.FollowPro();
        Assert.False(model.CanUseNetwork);

        pro.Switch(true);
        Assert.True(model.CanUseNetwork);
        model.NetworkPath = @"C:\Users\Jo";
        await model.AddNetworkFolderCommand.ExecuteAsync(null);
        Assert.Equal(AMBackup.Core.Network.NetworkText.NotAnAddress, model.NetworkMessage);

        model.NetworkPath = @"\\NAS\Backups";
        await model.AddNetworkFolderCommand.ExecuteAsync(null);
        Assert.Equal(AMBackup.Core.Network.NetworkText.CantReach, model.NetworkMessage);
        Assert.Empty(AutoBackupSettings.Load(temp.Path, new MemoryLog()).NetworkFolders);
        Assert.False(model.ForgetNetworkFolderCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_new_backup_can_be_locked_with_a_password_that_is_checked_first()
    {
        using var temp = new TempFolder();
        var drive = Samples.Usb(root: temp.Combine("USB") + Path.DirectorySeparatorChar);
        var (model, drives, writer, dialogs, _) = Samples.Backup(pro: new FakePro(true), passwords: new FakePasswords());
        drives.Drives.Add(drive);
        await model.LoadAsync();
        model.FollowPro();

        Assert.True(model.CanOfferLock);
        Assert.False(model.ShowsPasswordBoxes);
        model.LockNewBackup = true;
        Assert.True(model.ShowsRepeatBox);

        model.Password = "short";
        model.PasswordAgain = "short";
        await model.StartCommand.ExecuteAsync(null);
        Assert.Null(writer.Request);
        Assert.Equal(LockText.TooShort, model.PasswordMessage);

        model.Password = model.PasswordAgain = "blue kettle £42";
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(LockText.NotPlain, model.PasswordMessage);

        model.Password = "blue kettle 42";
        model.PasswordAgain = "blue kettle 24";
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(LockText.DoNotMatch, model.PasswordMessage);

        model.PasswordAgain = "blue kettle 42";
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal("blue kettle 42", writer.Request!.Password);
        Assert.Contains(LockText.ConfirmBody, dialogs.Asked);
    }

    [Fact]
    public async Task Without_Pro_there_is_no_lock_and_a_backup_has_no_password()
    {
        var (model, drives, writer, _, _) = Samples.Backup(pro: new FakePro(false));
        drives.Drives.Add(Samples.Usb());
        await model.LoadAsync();
        model.FollowPro();
        model.LockNewBackup = true;
        model.Password = model.PasswordAgain = "blue kettle 42";

        Assert.False(model.CanOfferLock);
        await model.StartCommand.ExecuteAsync(null);
        Assert.Null(writer.Request!.Password);
    }

    [Fact]
    public async Task A_locked_backup_asks_for_its_password_unless_this_PC_remembers_it()
    {
        using var temp = new TempFolder();
        var locked = LockedDrive(temp, out var drive);
        var passwords = new FakePasswords();
        var (model, drives, writer, _, _) = Samples.Backup(pro: new FakePro(true), passwords: passwords);
        drives.Drives.Add(drive);
        await model.LoadAsync();
        model.FollowPro();

        Assert.False(model.CanOfferLock);
        Assert.True(model.NeedsPassword);
        Assert.False(model.ShowsRepeatBox);
        model.Password = "wrong one";
        await model.StartCommand.ExecuteAsync(null);
        Assert.Null(writer.Request);
        Assert.Equal(LockText.WrongPassword, model.PasswordMessage);

        passwords.Remember(locked, "blue kettle 42");
        model.RefreshDrivesCommand.Execute(null);
        Assert.False(model.NeedsPassword);
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal("blue kettle 42", writer.Request!.Password);
    }

    private static BackupLock LockedDrive(TempFolder temp, out BackupDrive drive)
    {
        drive = Samples.Usb(root: temp.Combine("USB") + Path.DirectorySeparatorChar);
        var pc = BackupStore.PcFolder(drive.Root, "KITCHEN-PC", "jo");
        Directory.CreateDirectory(pc);
        var locked = BackupLock.Make("blue kettle 42", iterations: 1000);
        var when = DateTimeOffset.Now.AddDays(-1);
        BackupStore.SaveDetails(pc, new BackupDetails
        {
            AppVersion = "0.6.0", PcName = "KITCHEN-PC", UserName = "jo", FirstBackup = when, LastBackup = when, LastBackupComplete = true,
            LastCompleteBackup = when, Folders = [], Files = [], Lock = locked,
        });
        return locked;
    }
}
