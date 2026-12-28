using System.Globalization;
using AMBackup.Core.Backup;

namespace AMBackup.Core.Restore;

/// <summary>The Get files back wording built in code. The wording tests check it.</summary>
public static class RestoreText
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    public const string ProblemDamaged = "The copy in the backup isn't the same as when it was backed up. The drive may be faulty.";
    public const string ProblemNotAllowed = "Windows didn't allow AM Backup to put it there.";
    public const string ProblemMissing = "Its copy isn't on the drive any more.";
    public const string ProblemDrive = "The PC's drive is full, or the backup drive was unplugged.";

    public static string ProblemNoFolder(string folder) => $"This PC hasn't got a {folder} folder to put it in. Choose a new folder on the Desktop instead.";

    public static string BackupSummary(FoundBackup backup, DateTimeOffset now) =>
        $"{backup.Details.UserName} on {backup.Details.PcName}, on {backup.Drive.Label} ({backup.Drive.Root.TrimEnd('\\')}). " +
        $"Last backed up {BackupText.Ago(backup.Details.LastBackup, now)}.";

    public static string PointName(RestorePoint point) => point.When is { } when
        ? $"As backed up on {when.ToString("d MMMM yyyy 'at' HH:mm", English)}"
        : "The newest copies";

    public static string FileSummary(RestorableFile file) =>
        $"{file.Folder}, {BackupText.Size(file.Size)}, changed {file.LastWriteUtc.ToLocalTime().ToString("d MMM yyyy", English)}" +
        (file.OnPc ? "" : ". No longer on the PC");

    public static string Shown(int shown, int total) => shown == total
        ? $"{BackupText.Count(total, "file")}."
        : $"Showing the first {shown:N0} of {BackupText.Count(total, "file")}. Type part of a name to find the one you want.";

    public static string Chosen(int count, long bytes) => count == 0
        ? "Tick the files you want back."
        : $"{BackupText.Count(count, "file")} ticked ({BackupText.Size(bytes)}).";

    public const string ConfirmHeading = "Get these files back?";

    public static string ConfirmBody(int count, RestoreDestination destination) => destination switch
    {
        RestoreDestination.WhereTheyWere =>
            $"AM Backup will put {BackupText.Count(count, "file")} back where they were. " +
            "If a file is already there, it's left alone and the copy from the backup gets \"(restored)\" added to its name.\n\nNothing in the backup is changed.",
        _ =>
            $"AM Backup will put {BackupText.Count(count, "file")} in a new folder on your Desktop.\n\nNothing on this PC is replaced, and nothing in the backup is changed.",
    };

    public const string ConfirmYes = "Get them back";
    public const string ConfirmNo = "Not now";

    public const string LockedNote = "This backup is locked with a password. Type it here to get files back.";

    public const string WrongPassword = "That isn't the password this backup was locked with, so nothing was got back. Check Caps Lock is off and try again.";

    public static string Progress(RestoreProgress progress) =>
        $"Copying and checking file {progress.FilesDone + 1:N0} of {progress.FilesTotal:N0}";

    public static string ResultHeading(RestoreOutcome outcome) => outcome switch
    {
        RestoreOutcome.Done => "Your files are back",
        RestoreOutcome.DoneWithProblems => "Some of your files are back",
        RestoreOutcome.PasswordNeeded => "That password isn't the right one",
        _ => "Getting files back was stopped",
    };

    public static string ResultBody(RestoreResult result)
    {
        if (result.DryRun)
        {
            return BackupText.DryRunResult;
        }

        var renamed = result.Restored.Count(r => !string.Equals(Path.GetFileName(r.Target), Path.GetFileName(r.File.Path), StringComparison.OrdinalIgnoreCase));
        if (result.Outcome == RestoreOutcome.PasswordNeeded)
        {
            return WrongPassword;
        }

        var text = result.Outcome switch
        {
            RestoreOutcome.Stopped => $"{BackupText.Count(result.Restored.Count, "file")} were put back before it stopped. Nothing else was changed.",
            _ => $"{BackupText.Count(result.Restored.Count, "file")} were put back, and every one matches the backup.",
        };
        if (result.ExtrasInNewFolder)
        {
            text += " Outlook email, game saves and bookmarks go in a new folder on the Desktop, because they have no single folder to go back to.";
        }

        if (renamed > 0)
        {
            text += $" {BackupText.Count(renamed, "file")} already had a file with the same name, so the copy from the backup has \"(restored)\" in its name.";
        }

        if (result.Problems.Count > 0)
        {
            text += $" {BackupText.Count(result.Problems.Count, "file")} couldn't be put back. They're listed below with the reason.";
        }

        return text;
    }
}
