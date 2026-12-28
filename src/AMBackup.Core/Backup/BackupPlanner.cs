namespace AMBackup.Core.Backup;

public enum CopyReason
{
    /// <summary>Not in the backup yet.</summary>
    New,

    /// <summary>In the backup, but changed on the PC since.</summary>
    Changed,
}

public sealed record FileToCopy(FolderScan Scan, ScannedFile File, CopyReason Reason);

/// <summary>What a backup will do, worked out before anything is copied.</summary>
/// <param name="NoLongerOnPc">Files in the backup that have gone from the PC. They stay in the backup.</param>
public sealed record BackupPlan(
    IReadOnlyList<FileToCopy> ToCopy,
    IReadOnlyList<(FolderScan Scan, ScannedFile File)> Unchanged,
    IReadOnlyList<ScannedFile> TooBig,
    IReadOnlyList<DetailsFile> NoLongerOnPc,
    bool IsFirstBackup)
{
    public int NewCount => ToCopy.Count(f => f.Reason == CopyReason.New);

    public int ChangedCount => ToCopy.Count(f => f.Reason == CopyReason.Changed);

    public long BytesToCopy => ToCopy.Sum(f => f.File.Size);
}

/// <summary>
/// Compares the files on the PC with the backup's details file, so only new and changed files are copied.
/// A file counts as unchanged when its size and date match the details file and its copy is still on the drive.
/// </summary>
public static class BackupPlanner
{
    /// <summary>FAT drives keep times to the nearest 2 seconds, so a difference that small isn't a change.</summary>
    private static readonly TimeSpan TimeSlack = TimeSpan.FromSeconds(2);

    public static BackupPlan Plan(IReadOnlyList<FolderScan> scans, BackupDetails? details, BackupDrive drive, string pcFolder, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        var known = (details?.Files ?? []).ToDictionary(f => f.Key, StringComparer.OrdinalIgnoreCase);
        var toCopy = new List<FileToCopy>();
        var unchanged = new List<(FolderScan, ScannedFile)>();
        var tooBig = new List<ScannedFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var scan in scans)
        {
            foreach (var file in scan.Files)
            {
                var key = DetailsFile.FileKey(scan.Folder.Name, file.RelativePath);
                seen.Add(key);
                if (drive.LargestFileBytes is { } limit && file.Size > limit)
                {
                    tooBig.Add(file);
                    continue;
                }

                if (!known.TryGetValue(key, out var before))
                {
                    toCopy.Add(new FileToCopy(scan, file, CopyReason.New));
                }
                else if (before.Size != file.Size
                         || (before.LastWriteUtc - file.LastWriteUtc).Duration() > TimeSlack
                         || !fileExists(BackupStore.LatestPath(pcFolder, scan.Folder.Name, file.RelativePath, details?.IsLocked ?? false)))
                {
                    toCopy.Add(new FileToCopy(scan, file, CopyReason.Changed));
                }
                else
                {
                    unchanged.Add((scan, file));
                }
            }
        }

        // Only files in the folders being backed up now count as gone. Unticking a folder doesn't mean its files were deleted.
        var chosenFolders = scans.Select(s => s.Folder.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gone = known.Values
            .Where(f => f.OnPc && chosenFolders.Contains(f.Folder) && !seen.Contains(f.Key))
            .OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new BackupPlan(toCopy, unchanged, tooBig, gone, details is null);
    }
}
