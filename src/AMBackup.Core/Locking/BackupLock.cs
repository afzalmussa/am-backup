using System.Security.Cryptography;
using System.Text;

namespace AMBackup.Core.Locking;

/// <summary>
/// Kept in the backup's details file so the app can tell whether a password is the right one before using it.
/// It holds a slow fingerprint of the password, never the password itself.
/// </summary>
public sealed record BackupLock(string Salt, int Iterations, string Check)
{
    public const int DefaultIterations = 200_000;

    /// <summary>The shortest password allowed. Longer is better.</summary>
    public const int MinimumLength = 8;

    /// <summary>
    /// Only the characters on an English keyboard without £, and no accents. 7-Zip on Windows turns other
    /// characters into bytes according to the PC's language settings, so they wouldn't open the same everywhere.
    /// </summary>
    public static bool IsAllowed(string password) => password.All(c => c is >= ' ' and <= '~');

    public static BackupLock Make(string password, int iterations = DefaultIterations)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return new BackupLock(Convert.ToBase64String(salt), iterations, Convert.ToBase64String(Derive(password, salt, iterations)));
    }

    public bool Matches(string? password) =>
        password is not null && CryptographicOperations.FixedTimeEquals(Derive(password, Convert.FromBase64String(Salt), Iterations), Convert.FromBase64String(Check));

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);
}

/// <summary>
/// Passwords the person chose to have remembered on this PC, one per locked backup. A backup is known by its
/// lock's salt, which is different for every locked backup and stays the same when the drive's letter changes.
/// </summary>
public interface IPasswordStore
{
    string? Get(BackupLock backup);

    void Remember(BackupLock backup, string password);
}
