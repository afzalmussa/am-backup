using System.Text.Json;
using AMBackup.Core.Backup;
using AMBackup.Core.Logging;

namespace AMBackup.Core.Automatic;

/// <summary>
/// What the last backup by itself did, when it needs the person to know: for example the drive was full.
/// Shown on the Back up screen the next time the app is opened. Cleared by a good backup.
/// </summary>
public sealed record AutoRunNote(DateTimeOffset When, string Message)
{
    public const string FileName = "last-automatic-backup.json";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static AutoRunNote? Load(string folder, IAppLog log)
    {
        var path = Path.Combine(folder, FileName);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<AutoRunNote>(File.ReadAllText(path), JsonOptions) : null;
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
            log.Warning($"Couldn't save the note of the automatic backup: {ex.Message}");
        }
    }

    public static void Clear(string folder, IAppLog log)
    {
        try
        {
            File.Delete(Path.Combine(folder, FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warning($"Couldn't clear the note of the automatic backup: {ex.Message}");
        }
    }
}
