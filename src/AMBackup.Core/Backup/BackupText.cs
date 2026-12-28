using System.Globalization;

namespace AMBackup.Core.Backup;

/// <summary>
/// The backup wording that the app builds in code. Fixed text on screen is in the XAML. The wording tests check both.
/// Written for the person whose PC it is, using it on their own.
/// </summary>
public static class BackupText
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    public const string OneDriveNote =
        "This folder is kept in OneDrive. It's backed up like any other, but files kept only online aren't on this PC, so they can't be copied.";

    public const string NotFinishedNote =
        "The last backup was stopped before it finished, so some new or changed files may not be in it yet. " +
        "Everything that was already in the backup is still here. Open AM Backup and back up again to finish it.";

    // Reasons a file couldn't be backed up.
    public const string ProblemInUse = "It was open in another program. Close that program, then back up again.";
    public const string ProblemNotAllowed = "Windows didn't allow AM Backup to read it.";
    public const string ProblemGone = "It was moved or deleted while the backup was running.";
    public const string ProblemNameTooLong = "Its name, together with the folders it's in, is too long for the drive.";
    public const string ProblemCouldNotCopy = "It couldn't be copied. The details are in the log.";
    public const string ProblemDidNotMatch = "The copy on the drive didn't match the original. The drive may be faulty, so try a different one.";
    public const string ProblemTooBigForDrive = "It's 4 GB or bigger, and this drive can't hold files that big. A drive set up as exFAT or NTFS can.";
    public const string ProblemDetailsFile = "The backup's details file couldn't be saved, so the next backup will check every file again.";

    /// <summary>A line under each extra in the list, saying what it is.</summary>
    public static string ExtraNote(FolderKind kind) => kind switch
    {
        FolderKind.Email =>
            "Email that Outlook keeps on this PC, such as old email or archives. Close Outlook before you back up, or these files can't be copied. " +
            "Email accounts such as Outlook.com and Gmail are kept online, so they don't need backing up.",
        FolderKind.GameSaves =>
            "Progress that PC games keep in Saved Games and in Documents, in My Games. Some games keep saves online instead. " +
            "If Documents is ticked too, these files are only copied once.",
        FolderKind.Bookmarks =>
            "Your saved websites from Edge, Chrome and Firefox, kept as files you can bring into any web browser.",
        _ => "",
    };

    public static string FolderSummary(FolderScan scan) =>
        scan.FileCount == 0 ? "Empty" : $"{Count(scan.FileCount, "file")}, {Size(scan.TotalBytes)}";

    public static string LeftOutSummary(FolderScan scan)
    {
        var parts = new List<string>();
        var shortcuts = scan.Skipped.Count(s => s.Reason == SkipReason.Shortcut);
        var online = scan.Skipped.Count(s => s.Reason == SkipReason.OnlineOnly);
        var unreadable = scan.Skipped.Count(s => s.Reason == SkipReason.CantRead);
        if (shortcuts > 0)
        {
            parts.Add($"{Count(shortcuts, "program shortcut")} left out, because a shortcut only points at a program");
        }

        if (online > 0)
        {
            parts.Add($"{Count(online, "file")} only stored online, so not on this PC to copy");
        }

        if (unreadable > 0)
        {
            parts.Add($"{Count(unreadable, "item")} Windows didn't let AM Backup open");
        }

        return parts.Count == 0 ? "" : string.Join(". ", parts) + ".";
    }

    public static string DriveSummary(BackupDrive drive) =>
        $"{drive.Label} ({drive.Root.TrimEnd('\\')}), {Size(drive.FreeBytes)} free of {Size(drive.TotalBytes)}";

    /// <summary>When this PC was last backed up to the chosen drive.</summary>
    public static string LastBackup(BackupDetails? details, DateTimeOffset now)
    {
        if (details is null)
        {
            return "This PC hasn't been backed up to this drive yet.";
        }

        if (details.LastCompleteBackup is not { } last)
        {
            return "A backup to this drive was started but hasn't finished yet. Back up again to finish it.";
        }

        var text = $"Last backed up to this drive {Ago(last, now)}.";
        return details.LastBackupComplete ? text : text + " A later backup didn't finish, so back up again to bring it up to date.";
    }

    /// <summary>"today at 09:15", "yesterday at 18:40", "3 days ago" or "on 2 March 2026".</summary>
    public static string Ago(DateTimeOffset when, DateTimeOffset now)
    {
        var days = (now.Date - when.Date).Days;
        return days switch
        {
            <= 0 => $"today at {when.ToString("HH:mm", English)}",
            1 => $"yesterday at {when.ToString("HH:mm", English)}",
            < 14 => $"{days} days ago",
            _ => $"on {when.ToString("d MMMM yyyy", English)}",
        };
    }

    public static string Plan(BackupPlan plan, BackupDrive drive)
    {
        var where = $"{drive.Label} ({drive.Root.TrimEnd('\\')})";
        if (plan.IsFirstBackup)
        {
            return $"{Count(plan.ToCopy.Count, "file")} ({Size(plan.BytesToCopy)}) will be copied to {where}, and each copy checked against the original.";
        }

        if (plan.ToCopy.Count == 0)
        {
            return $"Nothing has changed since the last backup to {where}. {UnchangedPart(plan)}";
        }

        var parts = new List<string>();
        if (plan.NewCount > 0)
        {
            parts.Add(Count(plan.NewCount, "new file"));
        }

        if (plan.ChangedCount > 0)
        {
            parts.Add(Count(plan.ChangedCount, "changed file"));
        }

        return $"{string.Join(" and ", parts)} ({Size(plan.BytesToCopy)}) will be copied to {where}, and each copy checked. {UnchangedPart(plan)}";
    }

    private static string UnchangedPart(BackupPlan plan)
    {
        var text = plan.Unchanged.Count == 0 ? "" : $"{Count(plan.Unchanged.Count, "file")} already in the backup haven't changed, so they're left as they are.";
        if (plan.NoLongerOnPc.Count > 0)
        {
            text += (text.Length > 0 ? " " : "") + $"{Count(plan.NoLongerOnPc.Count, "file")} no longer on this PC stay in the backup.";
        }

        return text;
    }

    public static string Space(SpaceCheckResult result) => result.Verdict switch
    {
        SpaceVerdict.NotEnoughSpace =>
            $"This drive hasn't got enough room. It needs about {Size(result.NeededBytes)} and has {Size(result.FreeBytes)} free. " +
            "Choose a bigger drive, or untick some folders.",
        SpaceVerdict.FitsWithoutLargeFiles =>
            $"{Count(result.TooBigFiles.Count, "file")} 4 GB or bigger can't go on this drive, because of how it's set up, so they'll be left out. " +
            "Everything else fits. A drive set up as exFAT or NTFS can hold them.",
        _ => $"It fits, with {Size(result.FreeBytes - result.NeededBytes)} to spare.",
    };

    public static string ClearOfferText(ClearingPlan plan, long shortBy) => plan.IsEnough(shortBy)
        ? $"Clearing the oldest {Count(plan.Versions.Count, "older copy", "older copies")} of changed files would make {Size(plan.Bytes)} of room, which is enough. The newest copy of every file stays."
        : $"Clearing all {Count(plan.Versions.Count, "older copy", "older copies")} of changed files would make {Size(plan.Bytes)} of room, which still isn't enough. Choose a bigger drive, or untick some folders.";

    public const string ClearHeading = "Clear the oldest older copies?";

    public static string ClearBody(ClearingPlan plan) =>
        $"AM Backup will delete the oldest {Count(plan.Versions.Count, "older copy", "older copies")} of changed files from the backup, making {Size(plan.Bytes)} of room.\n\n" +
        "The newest copy of every file stays in the backup, and nothing on this PC is changed. Those older copies can't be got back afterwards.";

    public const string ClearYes = "Clear them";

    public const string ConfirmHeading = "Start the backup?";

    public static string ConfirmBody(BackupPlan plan, BackupDrive drive) =>
        $"AM Backup will copy {Count(plan.ToCopy.Count, "file")} ({Size(plan.BytesToCopy)}) to {drive.Label} ({drive.Root.TrimEnd('\\')}). " +
        "Each copy is checked once it's on the drive.\n\n" +
        "Nothing on this PC is changed or deleted. Files that are no longer on this PC stay in the backup.\n\n" +
        "You can keep using your PC, but leave the drive plugged in until it says it's finished.";

    public const string ConfirmYes = "Start backup";
    public const string ConfirmNo = "Not now";

    public static string Progress(BackupProgress progress) => progress.Stage switch
    {
        BackupStage.Copying => $"Copying and checking file {progress.FilesDone + 1:N0} of {progress.FilesTotal:N0} ({Size(progress.BytesDone)} of {Size(progress.BytesTotal)})",
        _ => "Saving the backup's details and finishing off",
    };

    public static string ResultHeading(BackupOutcome outcome) => outcome switch
    {
        BackupOutcome.Done => "Your backup is up to date",
        BackupOutcome.DoneWithProblems => "Your backup is finished, but some files aren't in it",
        BackupOutcome.Stopped => "The backup was stopped",
        BackupOutcome.PasswordNeeded => "This backup needs its password",
        _ => "The backup couldn't finish",
    };

    public const string LockedReadMe =
        "This backup is locked with a password. Each file is a zip file locked with it, with \".zip\" added to its name. " +
        "To get files back, use Get files back in AM Backup, or open a file with 7-Zip (7-zip.org) and type the password. File and folder names aren't hidden.\r\n\r\n";

    public const string PasswordNeededBody =
        "This backup is locked with a password, and the password wasn't given or wasn't the right one, so nothing was copied. Type the password and try again.";

    public static string ResultBody(BackupResult result) => result.Outcome switch
    {
        BackupOutcome.Done when result.FilesCopied == 0 =>
            "Nothing had changed since the last backup, so nothing needed copying. You can now unplug the drive.",
        BackupOutcome.Done =>
            $"{Count(result.FilesCopied, "file")} ({Size(result.BytesCopied)}) were copied, and every copy matches the original. " +
            OlderVersionsPart(result) + "You can now unplug the drive.",
        BackupOutcome.DoneWithProblems =>
            $"{Count(result.FilesCopied, "file")} were copied and checked. {Count(result.Problems.Count, "file")} couldn't be. They're listed below with the reason. " +
            "Everything else is in the backup, and nothing on this PC was changed.",
        BackupOutcome.Stopped =>
            "Nothing on this PC was changed. The files copied so far are in the backup, and the next backup carries on from there.",
        BackupOutcome.PasswordNeeded => PasswordNeededBody,
        _ =>
            "The drive filled up or was unplugged. Nothing on this PC was changed. Check the drive is plugged in and has room, then back up again. " +
            "Files copied before it stopped are kept.",
    };

    private static string OlderVersionsPart(BackupResult result) => result.OlderVersionsKept switch
    {
        0 => "",
        1 => "The copy from before of 1 changed file is kept in Older versions. ",
        var n => $"The copies from before of {Count(n, "changed file")} are kept in Older versions. ",
    };

    public const string DryRunResult = "Test mode is on, so nothing was copied. The log shows what would have happened.";

    public static string ReadMe(string pcName, string userName, bool locked = false) =>
        $"This is a backup of {userName}'s files on {pcName}, made by AM Backup.\r\n\r\n" +
        $"The newest copy of every file is in the \"{BackupStore.LatestFolderName}\" folder, in the same folders as on the PC. You can open them on any PC.\r\n\r\n" +
        (locked ? LockedReadMe : "") +
        "Files deleted from the PC are kept here, so a mistake on the PC never empties the backup.\r\n\r\n" +
        $"With AM Backup Pro, when a file changes, the copy from before is kept in \"{BackupStore.OlderVersionsFolderName}\", in a folder named after the date it was backed up.\r\n\r\n" +
        $"\"{BackupDetails.FileName}\" lets AM Backup check every file and only copy what's changed next time. Please leave it where it is.\r\n\r\n" +
        "AM Software, amsoftware.uk\r\n";

    /// <summary>A size the way File Explorer shows it, such as "1.4 GB".</summary>
    public static string Size(long bytes)
    {
        const double k = 1024;
        if (bytes < k)
        {
            return bytes == 1 ? "1 byte" : $"{bytes} bytes";
        }

        string[] units = ["KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = -1;
        while (value >= k && unit < units.Length - 1)
        {
            value /= k;
            unit++;
        }

        var format = value >= 100 ? "0" : value >= 10 ? "0.#" : "0.##";
        return value.ToString(format, English) + " " + units[unit];
    }

    public static string Count(long n, string singular) =>
        n == 1 ? $"1 {singular}" : $"{n.ToString("N0", English)} {Plural(singular)}";

    public static string Count(long n, string singular, string plural) =>
        n == 1 ? $"1 {singular}" : $"{n.ToString("N0", English)} {plural}";

    private static string Plural(string word) => word.EndsWith('y') && !word.EndsWith("ey") ? word[..^1] + "ies" : word + "s";
}
