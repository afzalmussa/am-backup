using AMBackup.Core.Backup;

namespace AMBackup.Core.Extras;

public static class ExtrasOverlap
{
    /// <summary>
    /// Takes files out of an extra that sit inside a chosen folder, such as Documents\My Games when
    /// Documents is chosen, so they're only copied once. Empty folders are left out.
    /// </summary>
    public static IReadOnlyList<FolderScan> Trim(IReadOnlyList<FolderScan> chosen)
    {
        var personalPaths = chosen.Where(s => !ExtrasFinder.Kinds.Contains(s.Folder.Kind)).Select(s => s.Folder.Path).ToList();
        return chosen
            .Select(s => ExtrasFinder.Kinds.Contains(s.Folder.Kind) && s.Folder.Kind != FolderKind.Bookmarks ? ScanOverlap.Without(s, personalPaths) : s)
            .Where(s => s.FileCount > 0)
            .ToList();
    }
}
