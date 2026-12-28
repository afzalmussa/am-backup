using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AMBackup.Core.Locking;
using AMBackup.Core.Logging;

namespace AMBackup.Windows.Locking;

/// <summary>
/// Passwords for locked backups that the person chose to have remembered, so backups by hand and by
/// itself don't ask each time. Encrypted with Windows' Data Protection API for this Windows account only,
/// so the file is no use to anyone else, on this PC or another. Never written to the log.
/// </summary>
public sealed class DpapiPasswordStore(string path, IAppLog log) : IPasswordStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AMSoftware.Backup.Passwords.v1");

    public string? Get(BackupLock backup) => Load().GetValueOrDefault(backup.Salt);

    public void Remember(BackupLock backup, string password)
    {
        var all = Load();
        all[backup.Salt] = password;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(all), Entropy, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path + ".tmp", bytes);
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            log.Warning($"Couldn't remember the password on this PC: {ex.Message}");
        }
    }

    private Dictionary<string, string> Load()
    {
        try
        {
            if (!File.Exists(path))
            {
                return [];
            }

            var json = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            log.Warning($"Couldn't read the remembered passwords: {ex.Message}");
            return [];
        }
    }
}
