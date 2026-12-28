using AMBackup.Core.Files;
using AMBackup.Core.Logging;

namespace AMBackup.Core.Backup;

/// <summary>What clearing older versions would free.</summary>
public sealed record ClearingPlan(IReadOnlyList<OlderVersion> Versions, long Bytes)
{
    public bool IsEnough(long needed) => Bytes >= needed;
}

/// <summary>
/// Makes room on a full drive by clearing the oldest older versions, only when the person has said yes.
/// Never touches "Latest": the newest copy of every file always stays.
/// </summary>
public static class OlderVersionsCleaner
{
    /// <summary>The oldest older versions that together free at least <paramref name="needed"/> bytes, or all of them if that's not enough.</summary>
    public static ClearingPlan Plan(BackupDetails details, long needed)
    {
        var chosen = new List<OlderVersion>();
        long bytes = 0;
        foreach (var version in (details.OlderVersions ?? []).OrderBy(v => v.Replaced).ThenBy(v => v.BackedUp))
        {
            if (bytes >= needed)
            {
                break;
            }

            chosen.Add(version);
            bytes += version.Size;
        }

        return new ClearingPlan(chosen, bytes);
    }

    /// <summary>Deletes the chosen older versions and takes them out of the details file. Returns how many went.</summary>
    public static int Clear(string pcFolder, BackupDetails details, ClearingPlan plan, IAppLog log)
    {
        var older = BackupStore.OlderVersionsFolder(pcFolder);
        var cleared = new HashSet<OlderVersion>();
        foreach (var version in plan.Versions)
        {
            var path = Path.GetFullPath(Path.Combine(pcFolder, version.Location));

            // Only ever inside "Older versions", whatever the details file says.
            if (!path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(older)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                log.Warning($"Didn't clear {path}, because it isn't in the Older versions folder.");
                continue;
            }

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                cleared.Add(version);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Warning($"Couldn't clear the older copy at {path}: {ex.Message}");
            }
        }

        BackupStore.SaveDetails(pcFolder, details with { OlderVersions = (details.OlderVersions ?? []).Where(v => !cleared.Contains(v)).ToList() });
        RemoveEmptyFolders(older);
        log.Info($"Cleared {cleared.Count} older copies ({plan.Bytes} bytes) from {older} to make room, after the person said yes.");
        return cleared.Count;
    }

    private static void RemoveEmptyFolders(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var sub in Directory.GetDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(sub).Any())
                {
                    Directory.Delete(sub);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
