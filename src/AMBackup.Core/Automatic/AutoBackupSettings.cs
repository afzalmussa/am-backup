using System.Text.Json;
using System.Text.Json.Serialization;
using AMBackup.Core.Backup;
using AMBackup.Core.Logging;

namespace AMBackup.Core.Automatic;

/// <summary>How often a backup runs by itself (Pro).</summary>
public enum AutoBackupFrequency
{
    /// <summary>Checks every 15 minutes, and backs up when a backup drive is plugged in and the last backup to it is over an hour old.</summary>
    Hourly,

    /// <summary>Once a day, the first time a backup drive is plugged in that day.</summary>
    Daily,
}

/// <summary>
/// The person's choices for backing up by itself, kept in the app's own folder on this PC.
/// The folders left unticked on the last backup are remembered so a backup by itself copies the same ones.
/// </summary>
public sealed record AutoBackupSettings
{
    public const string FileName = "settings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public bool Automatic { get; init; }

    public AutoBackupFrequency Frequency { get; init; } = AutoBackupFrequency.Daily;

    /// <summary>Names of folders that were unticked, such as "Videos". Everything else is backed up.</summary>
    public IReadOnlyList<string> Unticked { get; init; } = [];

    /// <summary>Network folders added as somewhere to back up to (Pro), such as \\NAS\Backups.</summary>
    public IReadOnlyList<string> NetworkFolders { get; init; } = [];

    public AutoBackupSettings WithNetworkFolder(string folder) => this with { NetworkFolders = [.. NetworkFolders, folder] };

    public bool Wants(SourceFolder folder) => !Unticked.Contains(folder.Name, StringComparer.OrdinalIgnoreCase);

    public static AutoBackupSettings Load(string folder, IAppLog log)
    {
        var path = Path.Combine(folder, FileName);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<AutoBackupSettings>(File.ReadAllText(path), JsonOptions) ?? new() : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Warning($"Couldn't read {path}, so the usual settings are used: {ex.Message}");
            return new();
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
            log.Warning($"Couldn't save the settings: {ex.Message}");
        }
    }
}

/// <summary>Windows' Task Scheduler, behind an interface so the screen can be tested.</summary>
public interface IAutoBackupScheduler
{
    /// <summary>Adds or updates a task for this Windows account only, which runs the app with <see cref="AutoBackupRunner.AutomaticFlag"/>.</summary>
    bool TurnOn();

    bool TurnOff();

    bool IsOn();
}
