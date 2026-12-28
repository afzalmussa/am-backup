namespace AMBackup.Core.Extras;

/// <summary>Where Windows keeps the extra things AM Backup gathers. Any of them can be missing.</summary>
/// <param name="SavedGames">The Saved Games folder, such as "C:\Users\Sam\Saved Games".</param>
/// <param name="LocalAppData">%LocalAppData%, where Edge, Chrome and Outlook keep their files.</param>
/// <param name="RoamingAppData">%AppData%, where Firefox keeps its files.</param>
public sealed record ExtraLocations(
    string? SavedGames,
    string? LocalAppData,
    string? RoamingAppData);

/// <summary>Finds <see cref="ExtraLocations"/> on this PC.</summary>
public interface IExtraLocations
{
    ExtraLocations Get();
}
