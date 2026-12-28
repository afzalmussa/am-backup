using AMBackup.Core.Backup;
using AMBackup.Core.Logging;

namespace AMBackup.Core.Restore;

/// <summary>Finds backups on drives, and works out which copy of each file belongs to a date. Only reads.</summary>
public static class BackupCatalogue
{
    /// <summary>Every backup on the drives, newest first. Ones with no readable details file are left out.</summary>
    public static IReadOnlyList<FoundBackup> Find(IEnumerable<BackupDrive> drives, IAppLog log)
    {
        var found = new List<FoundBackup>();
        foreach (var drive in drives)
        {
            var root = BackupStore.RootFolder(drive.Root);
            IEnumerable<string> folders;
            try
            {
                folders = Directory.Exists(root) ? Directory.EnumerateDirectories(root).ToList() : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Warning($"Couldn't look in {root}: {ex.Message}");
                continue;
            }

            foreach (var folder in folders)
            {
                if (BackupStore.LoadDetails(folder, log) is { } details)
                {
                    found.Add(new FoundBackup(drive, folder, details));
                }
            }
        }

        log.Info(found.Count == 0
            ? "No backups found on the drives."
            : $"Backups found: {string.Join("; ", found.Select(b => $"{b.PcFolder}, last {b.Details.LastBackup:u}"))}.");
        return found.OrderByDescending(b => b.Details.LastBackup).ToList();
    }

    /// <summary>The dates files can be got back from: the newest copies first, then each earlier backup that left older copies.</summary>
    public static IReadOnlyList<RestorePoint> Points(BackupDetails details)
    {
        var dates = (details.OlderVersions ?? []).Select(v => v.BackedUp)
            .Distinct()
            .OrderByDescending(d => d)
            .Select(d => new RestorePoint(d));
        return [new RestorePoint(null), .. dates];
    }

    /// <summary>
    /// Every file as it stood at the date: for each file, the copy that was the newest then.
    /// For the newest copies, that's everything in "Latest".
    /// </summary>
    public static IReadOnlyList<RestorableFile> FilesAt(FoundBackup backup, RestorePoint point)
    {
        var pc = backup.PcFolder;
        var latest = backup.Details.Files.Select(f => new RestorableFile(f.Folder, f.Path, f.Size, f.Sha256, f.LastWriteUtc, f.BackedUp,
            BackupStore.LatestPath(pc, f.Folder, f.Path, backup.Details.IsLocked), f.OnPc));
        if (point.When is not { } when)
        {
            return Sorted(latest);
        }

        var result = new Dictionary<string, RestorableFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in latest.Where(f => f.BackedUp <= when))
        {
            result[file.Key] = file;
        }

        // An older copy belongs to the date if it was made by then and only replaced after.
        foreach (var version in (backup.Details.OlderVersions ?? []).Where(v => v.BackedUp <= when && v.Replaced > when))
        {
            var key = DetailsFile.FileKey(version.Folder, version.Path);
            if (!result.TryGetValue(key, out var have) || have.BackedUp < version.BackedUp)
            {
                result[key] = new RestorableFile(version.Folder, version.Path, version.Size, version.Sha256, version.LastWriteUtc, version.BackedUp,
                    Path.Combine(pc, version.Location), true);
            }
        }

        return Sorted(result.Values);
    }

    private static IReadOnlyList<RestorableFile> Sorted(IEnumerable<RestorableFile> files) =>
        files.OrderBy(f => f.Folder, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
}
