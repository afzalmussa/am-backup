using AMBackup.Core.Backup;

namespace AMBackup.Core.Automatic;

/// <summary>Wording for backing up by itself.</summary>
public static class AutoText
{
    public const string Heading = "Back up by itself";

    public const string ProOffer =
        "With AM Backup Pro, your backup keeps itself up to date. It backs up when your backup drive is plugged in, and keeps older versions of your files so you can go back to an earlier date.";

    public const string OnText =
        "AM Backup checks every 15 minutes while you're signed in. When a drive that already has this PC's backup is plugged in and a backup is due, it backs up the folders you ticked last time, without opening a window.";

    public const string OffText = "Switched off. Back up by clicking Start backup.";

    public const string HourlyLabel = "Every hour while the drive is plugged in";

    public const string DailyLabel = "Once a day";

    public const string CouldNotTurnOn =
        "AM Backup couldn't add its task to Windows' Task Scheduler, so it won't back up by itself yet. The details are in the log.";

    public const string CouldNotTurnOff =
        "AM Backup couldn't take its task out of Windows' Task Scheduler. The details are in the log.";

    public static string DriveFull(BackupDrive drive, long shortBy) =>
        $"The automatic backup to {drive.Label} didn't run because the drive needs {BackupText.Size(shortBy)} more free space. Open Back up to see what can be cleared.";

    public static string PasswordNeeded(BackupDrive drive) =>
        $"The automatic backup to {drive.Label} didn't run because the backup is locked with a password that isn't remembered on this PC. Back up by hand once and tick Remember the password on this PC.";

    public static string ResultNote(BackupResult result, BackupDrive drive) => result.Outcome switch
    {
        BackupOutcome.DoneWithProblems =>
            $"The automatic backup to {drive.Label} finished, but {BackupText.Count(result.Problems.Count, "file")} couldn't be copied. Back up now to see which.",
        _ => $"The automatic backup to {drive.Label} didn't finish, perhaps because the drive was unplugged. It will carry on next time.",
    };

    public static string Note(AutoRunNote note, DateTimeOffset now) => $"{BackupText.Ago(note.When, now)[..1].ToUpperInvariant()}{BackupText.Ago(note.When, now)[1..]}: {note.Message}";
}
