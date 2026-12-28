using AMBackup.Core.Logging;

namespace AMBackup.Core.Backup;

/// <summary>
/// Where a backup lives on the drive. Each person on each PC has one folder, such as
/// "E:\AM Backup\KITCHEN-PC (Sam)", holding a "Latest" folder that mirrors their files.
/// Everything is a normal folder, so the files can be opened on any PC without the app.
/// </summary>
public static class BackupStore
{
    public const string RootFolderName = "AM Backup";
    public const string LatestFolderName = "Latest";
    public const string OlderVersionsFolderName = "Older versions";
    public const string ReadMeFileName = "About this backup.txt";
    public const string NotFinishedFileName = "The last backup didn't finish.txt";

    /// <summary>Added to a file's name while it's being copied, so a half-copied file never looks finished.</summary>
    public const string PartialSuffix = ".partial";

    public static string RootFolder(string driveRoot) => Path.Combine(driveRoot, RootFolderName);

    public static string PcFolder(string driveRoot, string pcName, string userName) =>
        Path.Combine(RootFolder(driveRoot), SafeName($"{pcName} ({userName})"));

    public static string LatestFolder(string pcFolder) => Path.Combine(pcFolder, LatestFolderName);

    public static string OlderVersionsFolder(string pcFolder) => Path.Combine(pcFolder, OlderVersionsFolderName);

    /// <summary>
    /// Where an older copy goes once a newer one takes its place: a folder named after when that older copy was
    /// made, such as "...\Older versions\2026-12-27 1530\Desktop\letter.txt". So each dated folder holds the
    /// files as they were backed up then.
    /// </summary>
    public static string OlderVersionPath(string pcFolder, DateTimeOffset backedUp, string folderName, string relativePath, bool locked = false) =>
        Path.Combine(OlderVersionsFolder(pcFolder), VersionFolderName(backedUp), folderName, relativePath) + (locked ? AMBackup.Core.Locking.AesZip.Extension : "");

    public static string VersionFolderName(DateTimeOffset backedUp) =>
        backedUp.ToString("yyyy-MM-dd HHmm", System.Globalization.CultureInfo.InvariantCulture);

    public static string DetailsPath(string pcFolder) => Path.Combine(pcFolder, BackupDetails.FileName);

    /// <summary>Where a file's newest copy goes, such as "...\Latest\Desktop\Holiday\beach.jpg".</summary>
    /// <param name="locked">In a backup locked with a password, each file is a zip with ".zip" added to its name.</param>
    public static string LatestPath(string pcFolder, string folderName, string relativePath, bool locked = false) =>
        Path.Combine(LatestFolder(pcFolder), folderName, relativePath) + (locked ? AMBackup.Core.Locking.AesZip.Extension : "");

    /// <summary>The details of the backup in this folder, or null if there isn't one yet or it can't be read.</summary>
    public static BackupDetails? LoadDetails(string pcFolder, IAppLog log)
    {
        var path = DetailsPath(pcFolder);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var details = BackupDetails.FromJson(File.ReadAllText(path));
            if (details is null || details.Files is null || details.Folders is null)
            {
                log.Warning($"The details file {path} is empty or damaged, so every file will be checked and copied again.");
                return null;
            }

            return details;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            log.Warning($"Couldn't read the details file {path}, so every file will be checked and copied again: {ex.Message}");
            return null;
        }
    }

    /// <summary>Saves the details file. It's written under another name first, so a cut-off save never leaves half a file.</summary>
    public static void SaveDetails(string pcFolder, BackupDetails details)
    {
        var path = DetailsPath(pcFolder);
        var partial = path + PartialSuffix;
        File.WriteAllText(partial, details.ToJson(), new System.Text.UTF8Encoding(false));
        File.Move(partial, path, overwrite: true);
    }

    internal static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim(' ', '.');
        return cleaned.Length == 0 ? "Backup" : cleaned;
    }
}
