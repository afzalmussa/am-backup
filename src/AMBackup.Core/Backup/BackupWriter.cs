using System.Diagnostics;
using System.Text;
using AMBackup.Core.Configuration;
using AMBackup.Core.Files;
using AMBackup.Core.Logging;

namespace AMBackup.Core.Backup;

/// <param name="AppPath">This app's own .exe. A copy goes on the drive so the files can be got back on another PC.</param>
/// <param name="Password">
/// Pro: locks a new backup with this password, or unlocks one that already is. Ignored for a backup made without one,
/// because locking it would mean copying every file again.
/// </param>
/// <param name="KeepOlderVersions">Pro: when a changed file's new copy goes in, the old copy moves to "Older versions" instead of being replaced.</param>
public sealed record BackupRequest(
    BackupDrive Drive,
    IReadOnlyList<FolderScan> Folders,
    string PcName,
    string UserName,
    DateTimeOffset When,
    string? AppPath = null,
    bool KeepOlderVersions = false,
    string? Password = null);

public enum BackupStage
{
    Copying,
    Finishing,
}

public sealed record BackupProgress(BackupStage Stage, int FilesDone, int FilesTotal, long BytesDone, long BytesTotal, string CurrentFile);

/// <param name="Reason">Why, in everyday words, from <see cref="BackupText"/>.</param>
public sealed record FileProblem(string Folder, string Path, string Reason);

public enum BackupOutcome
{
    /// <summary>Every new and changed file was copied and checked.</summary>
    Done,

    /// <summary>Finished, but some files couldn't be copied or didn't check out.</summary>
    DoneWithProblems,

    /// <summary>The person stopped it.</summary>
    Stopped,

    /// <summary>The drive filled up or was unplugged.</summary>
    DriveProblem,

    /// <summary>The backup is locked and the password was missing or wrong. Nothing was copied.</summary>
    PasswordNeeded,
}

/// <param name="BackupFolder">This PC's folder on the drive, such as "E:\AM Backup\KITCHEN-PC (Sam)".</param>
/// <param name="FilesUnchanged">Files already in the backup that hadn't changed, so weren't copied again.</param>
/// <param name="FilesKept">Files that have gone from the PC but are still in the backup.</param>
public sealed record BackupResult(
    BackupOutcome Outcome,
    string BackupFolder,
    int FilesNew,
    int FilesChanged,
    int FilesUnchanged,
    int FilesKept,
    long BytesCopied,
    IReadOnlyList<FileProblem> Problems,
    bool DryRun,
    int OlderVersionsKept = 0)
{
    public int FilesCopied => FilesNew + FilesChanged;
}

public interface IBackupWriter
{
    Task<BackupResult> RunAsync(BackupRequest request, IProgress<BackupProgress>? progress, CancellationToken cancellationToken);
}

/// <summary>
/// Brings the backup on the drive up to date: copies new and changed files into the "Latest" folder and
/// checks every copy against the original. Files that have gone from the PC stay in the backup. With Pro,
/// a changed file's old copy moves to "Older versions" rather than being replaced.
/// Never changes or deletes anything on this PC.
/// </summary>
public sealed class BackupWriter(IAppLog log, bool dryRun) : IBackupWriter
{
    /// <summary>How often the details file is saved while copying, so a stopped backup doesn't have to start again.</summary>
    internal static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(30);

    public Task<BackupResult> RunAsync(BackupRequest request, IProgress<BackupProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(() => Run(request, progress, cancellationToken), CancellationToken.None);

    private BackupResult Run(BackupRequest request, IProgress<BackupProgress>? progress, CancellationToken cancellationToken)
    {
        var pcFolder = BackupStore.PcFolder(request.Drive.Root, request.PcName, request.UserName);
        var before = BackupStore.LoadDetails(pcFolder, log);
        if (before?.Lock is { } existing && !existing.Matches(request.Password))
        {
            log.Warning($"The backup in {pcFolder} is locked with a password, and the right one wasn't given. Nothing was copied.");
            return new BackupResult(BackupOutcome.PasswordNeeded, pcFolder, 0, 0, 0, 0, 0, [], dryRun);
        }

        // A new backup is locked if a password was given. One that's already there stays as it was made.
        var lockWith = before is null ? (request.Password is { } chosen ? AMBackup.Core.Locking.BackupLock.Make(chosen) : null) : before.Lock;
        var password = lockWith is null ? null : request.Password;
        var plan = BackupPlanner.Plan(request.Folders, before, request.Drive, pcFolder);
        var problems = plan.TooBig
            .Select(f => new FileProblem(FolderOf(request, f), f.RelativePath, BackupText.ProblemTooBigForDrive))
            .ToList();
        var bytesTotal = plan.BytesToCopy;

        log.Info($"Starting a backup of {string.Join(", ", request.Folders.Select(f => f.Folder.Name))} to {pcFolder}. " +
                 $"{(plan.IsFirstBackup ? "First backup here." : $"Last backup {before!.LastBackup:u}.")} " +
                 $"New: {plan.NewCount}. Changed: {plan.ChangedCount}. Unchanged: {plan.Unchanged.Count}. Gone from the PC but kept: {plan.NoLongerOnPc.Count}. " +
                 $"Too big for the drive: {plan.TooBig.Count}. {bytesTotal} bytes to copy.");

        if (dryRun)
        {
            log.Info($"Test mode: would copy {plan.ToCopy.Count} files to {pcFolder} and check each one. Nothing was written.");
            return new BackupResult(BackupOutcome.Done, pcFolder, plan.NewCount, plan.ChangedCount, plan.Unchanged.Count, plan.NoLongerOnPc.Count, bytesTotal, problems, DryRun: true);
        }

        // Start from what the backup already holds, so files from unticked folders, or gone from the PC, stay listed.
        var files = (before?.Files ?? []).ToDictionary(f => f.Key, StringComparer.OrdinalIgnoreCase);
        var versions = (before?.OlderVersions ?? []).ToList();
        foreach (var gone in plan.NoLongerOnPc)
        {
            files[gone.Key] = gone with { OnPc = false };
        }

        try
        {
            Directory.CreateDirectory(BackupStore.LatestFolder(pcFolder));
            File.WriteAllText(Path.Combine(pcFolder, BackupStore.NotFinishedFileName), BackupText.NotFinishedNote, Encoding.UTF8);
            BackupStore.SaveDetails(pcFolder, Details(request, before, files.Values, versions, complete: false, lockWith));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error($"Couldn't make the backup folder {pcFolder}.", ex);
            return new BackupResult(BackupOutcome.DriveProblem, pcFolder, 0, 0, plan.Unchanged.Count, 0, 0, problems, false);
        }

        long bytesDone = 0;
        int newDone = 0, changedDone = 0;
        var outcome = BackupOutcome.Done;
        var sinceSave = Stopwatch.StartNew();

        for (var i = 0; i < plan.ToCopy.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                outcome = BackupOutcome.Stopped;
                break;
            }

            var (scan, file, reason) = plan.ToCopy[i];
            progress?.Report(new BackupProgress(BackupStage.Copying, i, plan.ToCopy.Count, bytesDone, bytesTotal, file.RelativePath));
            var target = BackupStore.LatestPath(pcFolder, scan.Folder.Name, file.RelativePath, password is not null);

            try
            {
                Action<string>? keepOld = null;
                if (request.KeepOlderVersions && files.TryGetValue(DetailsFile.FileKey(scan.Folder.Name, file.RelativePath), out var old))
                {
                    keepOld = current => versions.Add(MoveToOlderVersions(pcFolder, current, old, request.When, password is not null));
                }

                var hash = SafeCopy.CopyAndCheck(file.FullPath, target, file.LastWriteUtc, cancellationToken, keepOld, password);
                var entry = new DetailsFile(scan.Folder.Name, file.RelativePath, file.Size, hash, file.LastWriteUtc, request.When);
                files[entry.Key] = entry;
                bytesDone += file.Size;
                if (reason == CopyReason.New)
                {
                    newDone++;
                }
                else
                {
                    changedDone++;
                }
            }
            catch (OperationCanceledException)
            {
                outcome = BackupOutcome.Stopped;
                break;
            }
            catch (CopyDidNotMatchException)
            {
                log.Warning($"The copy of {file.FullPath} at {target} didn't match the original.");
                problems.Add(new FileProblem(scan.Folder.Name, file.RelativePath, BackupText.ProblemDidNotMatch));
            }
            catch (Exception ex) when (SafeCopy.IsDriveGone(ex))
            {
                log.Error($"The drive stopped working while copying {file.FullPath}.", ex);
                outcome = BackupOutcome.DriveProblem;
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Warning($"Couldn't copy {file.FullPath}: {ex.Message}");
                problems.Add(new FileProblem(scan.Folder.Name, file.RelativePath, ReasonFor(ex)));
            }

            if (sinceSave.Elapsed >= SaveEvery)
            {
                TrySaveDetails(pcFolder, Details(request, before, files.Values, versions, complete: false, lockWith));
                sinceSave.Restart();
            }
        }

        progress?.Report(new BackupProgress(BackupStage.Finishing, plan.ToCopy.Count, plan.ToCopy.Count, bytesDone, bytesTotal, ""));
        if (outcome is not BackupOutcome.DriveProblem)
        {
            var complete = outcome is BackupOutcome.Done;
            try
            {
                BackupStore.SaveDetails(pcFolder, Details(request, before, files.Values, versions, complete, lockWith));
                File.WriteAllText(Path.Combine(pcFolder, BackupStore.ReadMeFileName), BackupText.ReadMe(request.PcName, request.UserName, lockWith is not null), Encoding.UTF8);
                if (complete)
                {
                    File.Delete(Path.Combine(pcFolder, BackupStore.NotFinishedFileName));
                }

                CopyApp(request);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Error("Couldn't save the backup's details file.", ex);
                outcome = SafeCopy.IsDriveGone(ex) ? BackupOutcome.DriveProblem : BackupOutcome.DoneWithProblems;
                problems.Add(new FileProblem("", BackupDetails.FileName, BackupText.ProblemDetailsFile));
            }
        }
        else
        {
            // The drive may be back already. If not, the details saved part way through still count.
            TrySaveDetails(pcFolder, Details(request, before, files.Values, versions, complete: false, lockWith));
        }

        if (outcome is BackupOutcome.Done && problems.Count > 0)
        {
            outcome = BackupOutcome.DoneWithProblems;
        }

        log.Info($"Backup to {pcFolder} ended: {outcome}. New files copied: {newDone}. Changed files copied: {changedDone}. Problems with {problems.Count}.");
        foreach (var problem in problems)
        {
            log.Info($"Not in the backup: {problem.Folder}\\{problem.Path}. {problem.Reason}");
        }

        return new BackupResult(outcome, pcFolder, newDone, changedDone, plan.Unchanged.Count, plan.NoLongerOnPc.Count, bytesDone, problems, false,
            versions.Count - (before?.OlderVersions?.Count ?? 0));
    }

    private static BackupDetails Details(BackupRequest request, BackupDetails? before, IEnumerable<DetailsFile> files, IReadOnlyList<OlderVersion> versions, bool complete,
        AMBackup.Core.Locking.BackupLock? lockWith)
    {
        // Keep folders from earlier backups that weren't ticked this time, so their files still have an owner.
        var folders = (before?.Folders ?? []).ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var scan in request.Folders)
        {
            folders[scan.Folder.Name] = new DetailsFolder(scan.Folder.Kind, scan.Folder.Name, scan.Folder.Path);
        }

        return new BackupDetails
        {
            AppVersion = AppInfo.Version,
            PcName = request.PcName,
            UserName = request.UserName,
            FirstBackup = before?.FirstBackup ?? request.When,
            LastBackup = request.When,
            LastBackupComplete = complete,
            LastCompleteBackup = complete ? request.When : before?.LastCompleteBackup,
            Folders = folders.Values.OrderBy(f => f.Kind).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            Files = files.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase).ToList(),
            OlderVersions = versions.Count == 0 && before?.OlderVersions is null ? null : versions.ToList(),
            Lock = lockWith,
        };
    }

    /// <summary>
    /// Moves the old copy out of "Latest" into its dated folder in "Older versions". A move on the same drive,
    /// so nothing is copied and the old copy is never at risk. If something is already at that name, a number is added.
    /// </summary>
    private OlderVersion MoveToOlderVersions(string pcFolder, string current, DetailsFile old, DateTimeOffset replaced, bool locked)
    {
        var destination = BackupStore.OlderVersionPath(pcFolder, old.BackedUp, old.Folder, old.Path, locked);
        var stem = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetFileNameWithoutExtension(destination));
        var extension = Path.GetExtension(destination);
        for (var n = 2; File.Exists(destination); n++)
        {
            destination = $"{stem} ({n}){extension}";
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Move(current, destination, overwrite: false);
        log.Info($"Kept the older copy of {old.Folder}\\{old.Path} at {destination}.");
        return new OlderVersion(old.Folder, old.Path, old.Size, old.Sha256, old.LastWriteUtc, old.BackedUp, replaced, Path.GetRelativePath(pcFolder, destination));
    }

    private void TrySaveDetails(string pcFolder, BackupDetails details)
    {
        try
        {
            BackupStore.SaveDetails(pcFolder, details);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warning($"Couldn't save the backup's details file part way through: {ex.Message}");
        }
    }

    /// <summary>A copy of the app next to the backups, so files can be got back on another PC.</summary>
    private void CopyApp(BackupRequest request)
    {
        if (request.AppPath is not { } app || !File.Exists(app))
        {
            return;
        }

        var copy = Path.Combine(BackupStore.RootFolder(request.Drive.Root), Path.GetFileName(app));
        if (string.Equals(Path.GetFullPath(app), Path.GetFullPath(copy), StringComparison.OrdinalIgnoreCase) || File.Exists(copy))
        {
            return;
        }

        try
        {
            File.Copy(app, copy, overwrite: false);
            log.Info($"Put a copy of the app at {copy}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nice to have, not part of the backup itself.
            log.Warning($"Couldn't put a copy of the app on the drive: {ex.Message}");
        }
    }

    private static string FolderOf(BackupRequest request, ScannedFile file) =>
        request.Folders.FirstOrDefault(s => s.Files.Contains(file))?.Folder.Name ?? "";

    public static string ReasonFor(Exception ex) => ex switch
    {
        UnauthorizedAccessException => BackupText.ProblemNotAllowed,
        FileNotFoundException or DirectoryNotFoundException => BackupText.ProblemGone,
        PathTooLongException => BackupText.ProblemNameTooLong,
        IOException io when SafeCopy.IsInUse(io) => BackupText.ProblemInUse,
        _ => BackupText.ProblemCouldNotCopy,
    };
}
