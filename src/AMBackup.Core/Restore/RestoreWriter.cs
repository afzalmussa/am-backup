using System.Globalization;
using System.Security.Cryptography;
using AMBackup.Core.Backup;
using AMBackup.Core.Files;
using AMBackup.Core.Logging;

namespace AMBackup.Core.Restore;

public interface IRestoreWriter
{
    Task<RestoreResult> RunAsync(RestoreRequest request, IProgress<RestoreProgress>? progress, CancellationToken cancellationToken);
}

/// <summary>
/// Gets files back from the backup. Never replaces or changes a file on the PC: if something is already at the
/// name, the copy gets "(restored)" added. Never changes the backup. Every copy is checked against the
/// fingerprint taken when it was backed up.
/// </summary>
public sealed class RestoreWriter(IAppLog log, bool dryRun) : IRestoreWriter
{
    private const int BufferSize = 1024 * 1024;

    public Task<RestoreResult> RunAsync(RestoreRequest request, IProgress<RestoreProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(() => Run(request, progress, cancellationToken), CancellationToken.None);

    private RestoreResult Run(RestoreRequest request, IProgress<RestoreProgress>? progress, CancellationToken cancellationToken)
    {
        var restored = new List<RestoredFile>();
        var problems = new List<FileProblem>();
        var locked = request.Backup.Details.Lock;
        if (locked is not null && !locked.Matches(request.Password))
        {
            log.Warning($"{request.Backup.PcFolder} is locked with a password, and the right one wasn't given.");
            return new RestoreResult(RestoreOutcome.PasswordNeeded, restored, problems, null, dryRun);
        }

        var password = locked is null ? null : request.Password;
        string? newFolder = request.Destination == RestoreDestination.NewFolderOnDesktop ? NewFolder(request) : null;
        log.Info($"Getting back {request.Files.Count} files from {request.Backup.PcFolder} to {newFolder ?? "where they were"}.");

        var outcome = RestoreOutcome.Done;
        for (var i = 0; i < request.Files.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                outcome = RestoreOutcome.Stopped;
                break;
            }

            var file = request.Files[i];
            progress?.Report(new RestoreProgress(i, request.Files.Count, file.Path));
            string? folder;
            if (newFolder is null && IsExtra(request, file.Folder))
            {
                // Email files, game saves and bookmarks have no single folder to go back to, so they go in a new folder on the Desktop.
                newFolder = NewFolder(request);
                log.Info($"{file.Folder} has no folder of its own to go back to, so it goes in {newFolder}.");
            }

            folder = newFolder is not null && (request.Destination == RestoreDestination.NewFolderOnDesktop || IsExtra(request, file.Folder))
                ? Path.Combine(newFolder, file.Folder)
                : FolderOnThisPc(request, file.Folder);
            if (folder is null)
            {
                problems.Add(new FileProblem(file.Folder, file.Path, RestoreText.ProblemNoFolder(file.Folder)));
                continue;
            }

            var wanted = Path.Combine(folder, file.Path);
            if (dryRun)
            {
                log.Info($"Test mode: would put {file.Source} at {FreeName(wanted)}.");
                restored.Add(new RestoredFile(file, FreeName(wanted)));
                continue;
            }

            try
            {
                var target = CopyBack(file, password, wanted, cancellationToken);
                if (target is null)
                {
                    problems.Add(new FileProblem(file.Folder, file.Path, RestoreText.ProblemDamaged));
                    continue;
                }

                restored.Add(new RestoredFile(file, target));
            }
            catch (OperationCanceledException)
            {
                outcome = RestoreOutcome.Stopped;
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Warning($"Couldn't get back {file.Source}: {ex.Message}");
                problems.Add(new FileProblem(file.Folder, file.Path, ReasonFor(ex)));
            }
        }

        if (outcome == RestoreOutcome.Done && problems.Count > 0)
        {
            outcome = RestoreOutcome.DoneWithProblems;
        }

        log.Info($"Getting files back ended: {outcome}. Got back {restored.Count}, problems with {problems.Count}.");
        foreach (var r in restored)
        {
            log.Info($"Got back {r.File.Folder}\\{r.File.Path} to {r.Target}.");
        }

        return new RestoreResult(outcome, restored, problems, newFolder, dryRun,
            ExtrasInNewFolder: newFolder is not null && request.Destination == RestoreDestination.WhereTheyWere);
    }

    private static bool IsExtra(RestoreRequest request, string folderName) =>
        request.Backup.Details.Folders.FirstOrDefault(f => string.Equals(f.Name, folderName, StringComparison.OrdinalIgnoreCase)) is { } f
        && Extras.ExtrasFinder.Kinds.Contains(f.Kind);

    /// <summary>The same kind of folder on this PC (Desktop to Desktop), or where it was if this PC hasn't got one.</summary>
    private static string? FolderOnThisPc(RestoreRequest request, string folderName)
    {
        var original = request.Backup.Details.Folders.FirstOrDefault(f => string.Equals(f.Name, folderName, StringComparison.OrdinalIgnoreCase));
        if (original is null)
        {
            return null;
        }

        var here = request.ThisPcFolders.FirstOrDefault(f => f.Kind == original.Kind);
        if (here is not null)
        {
            return here.Path;
        }

        return Directory.Exists(original.OriginalPath) ? original.OriginalPath : null;
    }

    private static string NewFolder(RestoreRequest request)
    {
        var name = $"Restored files {request.When.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture)}";
        var candidate = Path.Combine(request.DesktopPath, name);
        for (var n = 2; Directory.Exists(candidate) || File.Exists(candidate); n++)
        {
            candidate = Path.Combine(request.DesktopPath, $"{name} ({n})");
        }

        return candidate;
    }

    /// <summary>The name if it's free, otherwise "name (restored).ext", then "(restored 2)" and so on.</summary>
    internal static string FreeName(string wanted)
    {
        if (!File.Exists(wanted) && !Directory.Exists(wanted))
        {
            return wanted;
        }

        var stem = Path.Combine(Path.GetDirectoryName(wanted)!, Path.GetFileNameWithoutExtension(wanted));
        var extension = Path.GetExtension(wanted);
        var candidate = $"{stem} (restored){extension}";
        for (var n = 2; File.Exists(candidate) || Directory.Exists(candidate); n++)
        {
            candidate = $"{stem} (restored {n}){extension}";
        }

        return candidate;
    }

    /// <returns>Where it went, or null if the copy in the backup didn't match its fingerprint.</returns>
    private string? CopyBack(RestorableFile file, string? password, string wanted, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(wanted)!);
        var target = FreeName(wanted);
        var partial = target + BackupStore.PartialSuffix;
        var keep = false;
        try
        {
            string hash;
            if (password is not null)
            {
                using var input = new FileStream(file.Source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
                using var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize);
                try
                {
                    hash = AMBackup.Core.Locking.AesZip.Read(input, password, output, cancellationToken);
                }
                catch (Exception ex) when (ex is InvalidDataException or AMBackup.Core.Locking.WrongPasswordException)
                {
                    log.Warning($"Couldn't unlock {file.Source}: {ex.Message}");
                    hash = "";
                }

                output.Flush(flushToDisk: true);
            }
            else
            {
                using (var input = new FileStream(file.Source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan))
                using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize))
                using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    var buffer = new byte[BufferSize];
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        sha.AppendData(buffer, 0, read);
                        output.Write(buffer, 0, read);
                    }

                    output.Flush(flushToDisk: true);
                    hash = Convert.ToHexStringLower(sha.GetHashAndReset());
                }
            }

            if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                log.Warning($"The copy at {file.Source} doesn't match the fingerprint taken when it was backed up.");
                return null;
            }

            // Never over anything: if a file appeared at the name meanwhile, this throws and nothing is replaced.
            File.Move(partial, target, overwrite: false);
            keep = true;
            try
            {
                File.SetLastWriteTimeUtc(target, file.LastWriteUtc);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
            {
            }

            return target;
        }
        finally
        {
            if (!keep)
            {
                // Only the half-made copy this app wrote. Nothing else is ever deleted.
                SafeCopy.TryDelete(partial);
            }
        }
    }

    private static string ReasonFor(Exception ex) => ex switch
    {
        UnauthorizedAccessException => RestoreText.ProblemNotAllowed,
        FileNotFoundException or DirectoryNotFoundException => RestoreText.ProblemMissing,
        PathTooLongException => BackupText.ProblemNameTooLong,
        _ when SafeCopy.IsDriveGone(ex) => RestoreText.ProblemDrive,
        _ => BackupText.ProblemCouldNotCopy,
    };
}
