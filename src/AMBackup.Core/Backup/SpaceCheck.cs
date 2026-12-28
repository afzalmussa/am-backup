namespace AMBackup.Core.Backup;

public enum SpaceVerdict
{
    /// <summary>Everything fits.</summary>
    Fits,

    /// <summary>Everything fits except some files that are too big for how the drive is formatted. Those are left out.</summary>
    FitsWithoutLargeFiles,

    /// <summary>The drive hasn't got enough free space.</summary>
    NotEnoughSpace,
}

public sealed record SpaceCheckResult(SpaceVerdict Verdict, long NeededBytes, long FreeBytes, IReadOnlyList<ScannedFile> TooBigFiles)
{
    public bool CanStart => Verdict != SpaceVerdict.NotEnoughSpace;

    /// <summary>How much more free space the drive needs. Zero if it fits.</summary>
    public long ShortBy => Math.Max(0, NeededBytes - FreeBytes);
}

/// <summary>Works out whether a backup will fit before anything is copied.</summary>
public static class SpaceCheck
{
    /// <summary>
    /// Room kept spare for the backup's details file, a copy of the app and the space every file
    /// wastes at the end of its last block on the drive.
    /// </summary>
    internal const long FixedSpareBytes = 300L * 1024 * 1024;

    internal const long SparePerFileBytes = 32 * 1024;

    /// <summary>
    /// Only the new and changed files need room. A changed file's new copy is made before the old one
    /// is let go, so its full size counts too.
    /// </summary>
    public static SpaceCheckResult Check(BackupDrive drive, BackupPlan plan)
    {
        var needed = plan.BytesToCopy + FixedSpareBytes + (plan.ToCopy.Count * SparePerFileBytes);
        var verdict = needed > drive.FreeBytes
            ? SpaceVerdict.NotEnoughSpace
            : plan.TooBig.Count > 0 ? SpaceVerdict.FitsWithoutLargeFiles : SpaceVerdict.Fits;

        return new SpaceCheckResult(verdict, needed, drive.FreeBytes, plan.TooBig);
    }
}
