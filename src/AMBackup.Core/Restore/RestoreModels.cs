using AMBackup.Core.Backup;

namespace AMBackup.Core.Restore;

/// <summary>One person's backup of one PC, found on a drive.</summary>
/// <param name="PcFolder">Such as "E:\AM Backup\KITCHEN-PC (Sam)".</param>
public sealed record FoundBackup(BackupDrive Drive, string PcFolder, BackupDetails Details);

/// <summary>A copy of a file in the backup that can be got back.</summary>
/// <param name="Source">Where the copy is on the drive.</param>
/// <param name="BackedUp">When this copy was made.</param>
/// <param name="OnPc">False if the file has since gone from the PC.</param>
public sealed record RestorableFile(string Folder, string Path, long Size, string Sha256, DateTime LastWriteUtc, DateTimeOffset BackedUp, string Source, bool OnPc)
{
    public string Key => DetailsFile.FileKey(Folder, Path);
}

/// <summary>A date to get files back from: the newest copies, or how the backup stood after an earlier backup.</summary>
/// <param name="When">Null for the newest copies.</param>
public sealed record RestorePoint(DateTimeOffset? When)
{
    public bool IsNewest => When is null;
}

/// <summary>Where restored files go.</summary>
public enum RestoreDestination
{
    /// <summary>Back in the folders they came from. A file already there is never replaced: the copy gets "(restored)" added.</summary>
    WhereTheyWere,

    /// <summary>All together in a new folder on the Desktop, in the same folder shape as the backup.</summary>
    NewFolderOnDesktop,
}

public sealed record RestoreRequest(
    FoundBackup Backup,
    IReadOnlyList<RestorableFile> Files,
    RestoreDestination Destination,
    IReadOnlyList<SourceFolder> ThisPcFolders,
    string DesktopPath,
    DateTimeOffset When,
    string? Password = null);

public enum RestoreOutcome
{
    Done,
    DoneWithProblems,
    Stopped,

    /// <summary>The backup is locked and the password was missing or wrong. Nothing was got back.</summary>
    PasswordNeeded,
}

/// <param name="Target">Where it was put.</param>
public sealed record RestoredFile(RestorableFile File, string Target);

/// <param name="Folder">The new folder on the Desktop, or null when files went back where they were.</param>
/// <param name="ExtrasInNewFolder">Email files, game saves or bookmarks went to a new folder although the rest went back where they were.</param>
public sealed record RestoreResult(RestoreOutcome Outcome, IReadOnlyList<RestoredFile> Restored, IReadOnlyList<FileProblem> Problems, string? Folder, bool DryRun,
    bool ExtrasInNewFolder = false);

public sealed record RestoreProgress(int FilesDone, int FilesTotal, string CurrentFile);
