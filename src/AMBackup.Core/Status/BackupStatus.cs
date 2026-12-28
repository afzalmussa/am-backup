using System.Text.Json;
using AMBackup.Core.Backup;
using AMBackup.Core.Logging;

namespace AMBackup.Core.Status;

/// <summary>How up to date the backup is, shown at the top of the screen.</summary>
public enum StatusLevel
{
    /// <summary>Backed up in the last 7 days.</summary>
    Good,

    /// <summary>8 to 30 days ago, or the last backup didn't finish.</summary>
    DueSoon,

    /// <summary>More than 30 days ago, or never.</summary>
    Overdue,
}

/// <summary>
/// A note on this PC of the last backup, so the screen can say when it was even with the drive unplugged.
/// Kept in the app's own folder, for this Windows account only.
/// </summary>
public sealed record LastBackupNote(DateTimeOffset When, bool Complete, string DriveLabel, string DriveRoot, long DriveFreeBytes, long DriveTotalBytes)
{
    public const string FileName = "last-backup.json";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static LastBackupNote? Load(string folder, IAppLog log)
    {
        var path = Path.Combine(folder, FileName);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<LastBackupNote>(File.ReadAllText(path), JsonOptions) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Warning($"Couldn't read {path}: {ex.Message}");
            return null;
        }
    }

    public void Save(string folder, IAppLog log)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, FileName);
            File.WriteAllText(path + BackupStore.PartialSuffix, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(path + BackupStore.PartialSuffix, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warning($"Couldn't save the note of the last backup: {ex.Message}");
        }
    }
}

public sealed record BackupStatus(StatusLevel Level, string Heading, string Detail);

public static class StatusText
{
    public const int GoodDays = 7;
    public const int OverdueDays = 30;

    /// <param name="last">The last backup that finished, from the note on this PC.</param>
    public static BackupStatus For(LastBackupNote? last, DateTimeOffset now)
    {
        if (last is null)
        {
            return new BackupStatus(StatusLevel.Overdue, "Not backed up yet",
                "Plug in a USB drive or external hard drive and start your first backup below.");
        }

        var days = (now.Date - last.When.Date).Days;
        var drive = $"{last.DriveLabel} ({last.DriveRoot.TrimEnd('\\')}) had {BackupText.Size(last.DriveFreeBytes)} free of {BackupText.Size(last.DriveTotalBytes)}.";
        if (!last.Complete)
        {
            return new BackupStatus(StatusLevel.DueSoon, $"The last backup, {BackupText.Ago(last.When, now)}, didn't finish",
                $"Plug in {last.DriveLabel} and back up again to finish it. {drive}");
        }

        var heading = $"Last backed up {BackupText.Ago(last.When, now)}";
        return days switch
        {
            <= GoodDays => new BackupStatus(StatusLevel.Good, heading, $"Your backup is up to date. {drive}"),
            <= OverdueDays => new BackupStatus(StatusLevel.DueSoon, heading, $"Plug in {last.DriveLabel} and back up soon, so recent changes are copied. {drive}"),
            _ => new BackupStatus(StatusLevel.Overdue, heading, $"Anything changed since then isn't in the backup. Plug in {last.DriveLabel} and back up. {drive}"),
        };
    }
}
