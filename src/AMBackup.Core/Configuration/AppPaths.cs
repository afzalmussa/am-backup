namespace AMBackup.Core.Configuration;

/// <summary>
/// Where the app keeps its own files: %LocalAppData%\AMSoftware\Backup on Windows. It's the signed-in
/// person's own folder, because the app never runs as administrator.
/// </summary>
public static class AppPaths
{
    public static string DataRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AMSoftware", "Backup");

    public static string Logs => Path.Combine(DataRoot, "logs");

    /// <summary>The Pro licence for this PC, protected so it only works for this Windows account.</summary>
    public static string Licence => Path.Combine(DataRoot, "licence.dat");

    /// <summary>Passwords for locked backups that the person asked to have remembered, encrypted for this Windows account.</summary>
    public static string Passwords => Path.Combine(DataRoot, "passwords.dat");

    /// <summary>Bookmarks saved as files, ready to back up. AM Backup's own folder.</summary>
    public static string Bookmarks => Path.Combine(DataRoot, "Bookmarks to back up");
}
