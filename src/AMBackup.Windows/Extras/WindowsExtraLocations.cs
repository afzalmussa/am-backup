using AMBackup.Core.Extras;
using AMBackup.Core.Logging;
using AMBackup.Windows.Platform;

namespace AMBackup.Windows.Extras;

/// <summary>Finds where this PC keeps game saves, and browser and Outlook files. Only reads.</summary>
public sealed class WindowsExtraLocations(IAppLog log) : IExtraLocations
{
    public ExtraLocations Get()
    {
        var locations = new ExtraLocations(
            SavedGames: KnownFolders.Path(KnownFolders.SavedGames),
            LocalAppData: Existing(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
            RoamingAppData: Existing(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)));
        log.Info($"Extras: saved games = {locations.SavedGames}.");
        return locations;
    }

    private static string? Existing(string path) => string.IsNullOrWhiteSpace(path) ? null : path;
}
