using System.Security.Cryptography;

namespace AMBackup.Core.Files;

/// <summary>
/// Copies files into the backup, working out each one's fingerprint (SHA-256) as it goes and checking the copy.
/// </summary>
public static class SafeCopy
{
    private const int BufferSize = 1024 * 1024;

    // Windows error codes for a full drive, a drive that's gone (unplugged), and a file another program has open.
    private const int DiskFull = unchecked((int)0x80070070);
    private const int HandleDiskFull = unchecked((int)0x80070027);
    private const int DeviceNotReady = unchecked((int)0x80070015);
    private const int DeviceRemoved = unchecked((int)0x80070037);
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    /// <summary>
    /// Copies <paramref name="source"/> into the backup at <paramref name="target"/> and checks it.
    /// It's written under a temporary ".partial" name, read back and compared with the original's
    /// fingerprint, and only then given its real name. So a copy that's cut off or doesn't match never
    /// takes the place of the good copy already in the backup.
    /// Only ever used inside the backup's own folder on the drive, never on the person's files.
    /// </summary>
    /// <returns>The fingerprint of the file, as lowercase hex.</returns>
    /// <exception cref="CopyDidNotMatchException">The copy read back from the drive wasn't the same as the original.</exception>
    /// <param name="keepOld">
    /// Called once the new copy has been checked, if there's an old copy at <paramref name="target"/>, to move
    /// the old copy somewhere else first. If it throws, the old copy stays where it is and the new copy is dropped.
    /// </param>
    /// <param name="password">For a backup locked with a password (Pro): the copy is a zip locked with it, and checking it means unlocking it.</param>
    public static string CopyAndCheck(string source, string target, DateTime lastWriteUtc, CancellationToken cancellationToken, Action<string>? keepOld = null,
        string? password = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var partial = target + ".partial";

        // A ".partial" file can only be left over from a backup that was stopped part way, so it's safe to clear.
        TryDelete(partial);
        var madePartial = false;
        try
        {
            string hash;
            if (password is not null)
            {
                using (var input = OpenForReading(source))
                using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, BufferSize))
                {
                    madePartial = true;
                    hash = AMBackup.Core.Locking.AesZip.Write(input, output, Path.GetFileName(source), password, lastWriteUtc.ToLocalTime(), cancellationToken);
                    output.Flush(flushToDisk: true);
                }

                using (var check = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan))
                {
                    try
                    {
                        if (AMBackup.Core.Locking.AesZip.Read(check, password, null, cancellationToken) != hash)
                        {
                            throw new CopyDidNotMatchException(target);
                        }
                    }
                    catch (InvalidDataException)
                    {
                        throw new CopyDidNotMatchException(target);
                    }
                }
            }
            else
            {
                using (var input = OpenForReading(source))
                using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize))
                using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    madePartial = true;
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

            if (password is null && Hash(partial, cancellationToken) != hash)
            {
                throw new CopyDidNotMatchException(target);
            }

            if (keepOld is not null && File.Exists(target))
            {
                keepOld(target);
            }

            File.Move(partial, target, overwrite: true);
            madePartial = false;
            TrySetTime(target, lastWriteUtc);
            return hash;
        }
        finally
        {
            if (madePartial)
            {
                TryDelete(partial);
            }
        }
    }

    /// <summary>Opens one of the person's files to read, letting other programs carry on using it.</summary>
    public static Stream OpenForReading(string path) =>
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, BufferSize, FileOptions.SequentialScan);

    /// <summary>A file's fingerprint, as lowercase hex.</summary>
    public static string Hash(string path, CancellationToken cancellationToken)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[BufferSize];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sha.AppendData(buffer, 0, read);
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    /// <summary>The drive filled up or was unplugged.</summary>
    public static bool IsDriveGone(Exception ex) =>
        ex.HResult is DiskFull or HandleDiskFull or DeviceNotReady or DeviceRemoved;

    /// <summary>Another program has the file open.</summary>
    public static bool IsInUse(Exception ex) => ex.HResult is SharingViolation or LockViolation;

    /// <summary>Deletes a file this app made itself, such as a copy that didn't check out. Never used on the person's own files.</summary>
    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TrySetTime(string path, DateTime lastWriteUtc)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, lastWriteUtc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            // The file is copied and checked either way. Only the date shown in File Explorer differs.
        }
    }
}

/// <summary>The copy read back from the drive wasn't the same as the original. The drive may be faulty.</summary>
public sealed class CopyDidNotMatchException(string target) : IOException($"The copy at {target} didn't match the original.");
