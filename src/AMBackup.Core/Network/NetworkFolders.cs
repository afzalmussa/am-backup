using AMBackup.Core.Automatic;
using AMBackup.Core.Backup;
using AMBackup.Core.Logging;

namespace AMBackup.Core.Network;

/// <summary>How much space a network folder has. Null when it can't be reached.</summary>
public interface INetworkSpace
{
    (long Free, long Total)? GetSpace(string folder);
}

/// <summary>
/// The drives plugged in, plus any network folders the person added (Pro) that can be reached right now.
/// Windows remembers the password for the network folder; AM Backup never asks for or keeps it.
/// </summary>
public sealed class WithNetworkFolders(IDriveList drives, INetworkSpace space, Func<bool> isPro, string dataFolder, IAppLog log) : IDriveList
{
    public IReadOnlyList<BackupDrive> GetDrives()
    {
        var list = drives.GetDrives().ToList();
        if (!isPro())
        {
            return list;
        }

        foreach (var folder in AutoBackupSettings.Load(dataFolder, log).NetworkFolders)
        {
            if (NetworkFolder.Describe(folder, space) is { } drive)
            {
                list.Add(drive);
            }
            else
            {
                log.Info($"The network folder {folder} can't be reached right now.");
            }
        }

        return list;
    }
}

public static class NetworkFolder
{
    public const string Format = "Network";

    /// <summary>
    /// Tidies what the person typed: \\NAS\Backups or a mapped drive letter such as Z:\. Null if it isn't
    /// a network address, so a folder on this PC can't be added by mistake.
    /// </summary>
    public static string? Normalise(string typed)
    {
        var text = typed.Trim().Trim('"').Replace('/', '\\');
        if (text.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var parts = text[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 && parts.All(p => p.IndexOfAny(Path.GetInvalidFileNameChars().Where(c => c != '\\').ToArray()) < 0)
                ? @"\\" + string.Join('\\', parts) + '\\'
                : null;
        }

        return text.Length is >= 2 and <= 3 && char.IsAsciiLetter(text[0]) && text[1] == ':' && (text.Length == 2 || text[2] == '\\')
            ? char.ToUpperInvariant(text[0]) + @":\"
            : null;
    }

    public static string LabelFor(string folder)
    {
        var parts = folder.TrimEnd('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? $"{parts[^1]} on {parts[0]}" : "Network folder";
    }

    public static BackupDrive? Describe(string folder, INetworkSpace space) =>
        space.GetSpace(folder) is { } room
            ? new BackupDrive(folder, LabelFor(folder), room.Free, room.Total, Format, IsRemovable: false, IsNetwork: true)
            : null;

    /// <summary>Checks AM Backup can write there, by writing and deleting a small file. Returns why not, or null if it can.</summary>
    public static string? CheckCanWrite(string folder, IAppLog log)
    {
        var test = Path.Combine(folder, $"AM Backup check {Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(test, "AM Backup checked it can save here. This file can be deleted.");
            File.Delete(test);
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            log.Warning($"Can't write to {folder}: {ex.Message}");
            return NetworkText.NotAllowed;
        }
        catch (IOException ex)
        {
            log.Warning($"Can't write to {folder}: {ex.Message}");
            return NetworkText.CantReach;
        }
    }
}

public static class NetworkText
{
    public const string Heading = "Back up to a network folder (Pro)";

    public const string Intro =
        "Type the address of a shared folder on another computer or a NAS, such as \\\\NAS\\Backups. Open it in File Explorer first and tick Remember my credentials if it asks for a password, so AM Backup can reach it too.";

    public const string NotAnAddress = "That doesn't look like a network folder. It should start with two backslashes, such as \\\\NAS\\Backups, or be a network drive letter such as Z:.";

    public const string CantReach = "AM Backup can't reach that folder. Check the other computer or NAS is on, then open the folder in File Explorer to make sure it opens.";

    public const string NotAllowed = "AM Backup isn't allowed to save files in that folder. Choose a folder your account can add files to.";

    public const string AlreadyAdded = "That network folder is already in the list.";

    public const string Kind = "Network folder";
}
