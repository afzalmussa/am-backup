using System.Text.Json;
using System.Text.Json.Serialization;

namespace AMBackup.Core.Backup;

/// <summary>
/// The backup's details file. It lists every file in the backup with its size, date and fingerprint
/// (SHA-256), so the next backup only copies what changed and every copy can be checked later.
/// </summary>
public sealed record BackupDetails
{
    public const string FileName = "backup-details.json";

    /// <summary>Changes if the layout of this file ever changes, so older and newer versions can tell.</summary>
    public int FormatVersion { get; init; } = 1;

    public required string AppVersion { get; init; }

    public required string PcName { get; init; }

    public required string UserName { get; init; }

    /// <summary>When the very first backup into this folder started.</summary>
    public required DateTimeOffset FirstBackup { get; init; }

    /// <summary>When the most recent backup started.</summary>
    public required DateTimeOffset LastBackup { get; init; }

    /// <summary>False if the most recent backup was stopped, or the drive was unplugged, before it finished.</summary>
    public required bool LastBackupComplete { get; init; }

    /// <summary>When the most recent backup that finished started. Null if none has finished yet.</summary>
    public DateTimeOffset? LastCompleteBackup { get; init; }

    public required IReadOnlyList<DetailsFolder> Folders { get; init; }

    public required IReadOnlyList<DetailsFile> Files { get; init; }

    /// <summary>Older copies of files, kept in "Older versions" when a newer copy took their place. Pro only. Missing before version 0.2.</summary>
    public IReadOnlyList<OlderVersion>? OlderVersions { get; init; }

    /// <summary>Set when the backup is locked with a password (Pro): every file is then a zip locked with it.</summary>
    public AMBackup.Core.Locking.BackupLock? Lock { get; init; }

    public bool IsLocked => Lock is not null;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static BackupDetails? FromJson(string json) => JsonSerializer.Deserialize<BackupDetails>(json, JsonOptions);
}

/// <param name="Name">The folder's name inside the backup, such as "Desktop".</param>
/// <param name="OriginalPath">Where it is on the PC.</param>
public sealed record DetailsFolder(FolderKind Kind, string Name, string OriginalPath);

/// <param name="Folder">The <see cref="DetailsFolder.Name"/> it belongs to.</param>
/// <param name="Path">Its path inside that folder.</param>
/// <param name="Sha256">The fingerprint of the copy in the backup, as lowercase hex.</param>
/// <param name="LastWriteUtc">When the file was last changed on the PC, at the time it was copied.</param>
/// <param name="BackedUp">When this copy was made.</param>
/// <param name="OnPc">False once the file has gone from the PC. The copy stays in the backup.</param>
public sealed record DetailsFile(string Folder, string Path, long Size, string Sha256, DateTime LastWriteUtc, DateTimeOffset BackedUp, bool OnPc = true)
{
    public string Key => FileKey(Folder, Path);

    public static string FileKey(string folder, string path) => folder + "\\" + path;
}

/// <summary>An older copy of a file, kept when a newer copy took its place in "Latest".</summary>
/// <param name="BackedUp">When this copy was made. Its folder in "Older versions" is named after it.</param>
/// <param name="Replaced">When a newer copy took its place.</param>
/// <param name="Location">Where it is, relative to the PC's backup folder.</param>
public sealed record OlderVersion(string Folder, string Path, long Size, string Sha256, DateTime LastWriteUtc, DateTimeOffset BackedUp, DateTimeOffset Replaced, string Location);
