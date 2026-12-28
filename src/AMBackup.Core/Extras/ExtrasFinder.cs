using AMBackup.Core.Backup;
using AMBackup.Core.Logging;

namespace AMBackup.Core.Extras;

/// <summary>Gathers the extras to back up: Outlook email files, game saves and bookmarks.</summary>
public interface IExtrasFinder
{
    /// <param name="personal">The personal folders found on this PC, used to find Documents.</param>
    IReadOnlyList<FolderScan> Find(IReadOnlyList<SourceFolder> personal, CancellationToken cancellationToken = default);
}

/// <summary>
/// Finds the extras and lists them like folders, so they're backed up, checked and got back the same way.
/// Only reads, apart from saving the bookmarks as files in a folder of AM Backup's own.
/// </summary>
public sealed class ExtrasFinder(IExtraLocations locations, IFolderScanner scanner, IAppLog log, string bookmarksFolder) : IExtrasFinder
{
    public const string EmailName = "Outlook email";
    public const string GameSavesName = "Game saves";
    public const string BookmarksName = "Bookmarks";

    /// <summary>The two parts of Game saves, as folders inside it.</summary>
    public const string SavedGamesPart = "Saved Games";
    public const string MyGamesPart = "My Games";

    public static readonly IReadOnlySet<FolderKind> Kinds = new HashSet<FolderKind> { FolderKind.Email, FolderKind.GameSaves, FolderKind.Bookmarks };

    public IReadOnlyList<FolderScan> Find(IReadOnlyList<SourceFolder> personal, CancellationToken cancellationToken = default)
    {
        var where = locations.Get();
        var documents = personal.FirstOrDefault(f => f.Kind == FolderKind.Documents)?.Path;
        var found = new List<FolderScan?>
        {
            Run("email", () => Email(where, documents, cancellationToken)),
            Run("game saves", () => GameSaves(where, documents, cancellationToken)),
            Run("bookmarks", () => Bookmarks(where, cancellationToken)),
        };

        return found.Where(s => s is { FileCount: > 0 }).Select(s => s!).ToList();
    }

    private FolderScan? Run(string what, Func<FolderScan?> find)
    {
        try
        {
            return find();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Error($"Couldn't look for {what}.", ex);
            return null;
        }
    }

    private FolderScan? Email(ExtraLocations where, string? documents, CancellationToken cancellationToken)
    {
        // Outlook keeps .pst files in one of these two places. Its .ost files are only a copy of what's
        // online and are made again when the account is added, so they're left out.
        var places = new[]
        {
            documents is null ? null : Path.Combine(documents, "Outlook Files"),
            where.LocalAppData is null ? null : Path.Combine(where.LocalAppData, "Microsoft", "Outlook"),
        }.Where(p => p is not null && Directory.Exists(p)).Select(p => p!).ToList();

        if (places.Count == 0)
        {
            return null;
        }

        var files = new List<ScannedFile>();
        var skipped = new List<SkippedItem>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var place in places)
        {
            var scan = scanner.Scan(new SourceFolder(FolderKind.Email, EmailName, place, false), cancellationToken);
            skipped.AddRange(scan.Skipped);
            foreach (var file in scan.Files.Where(f => string.Equals(Path.GetExtension(f.FullPath), ".pst", StringComparison.OrdinalIgnoreCase)))
            {
                files.Add(file with { RelativePath = UniqueName(Path.GetFileName(file.FullPath), names) });
            }
        }

        return new FolderScan(new SourceFolder(FolderKind.Email, EmailName, places[0], false), files, skipped);
    }

    private FolderScan? GameSaves(ExtraLocations where, string? documents, CancellationToken cancellationToken)
    {
        var parts = new[]
        {
            (Part: SavedGamesPart, Path: where.SavedGames),
            (Part: MyGamesPart, Path: documents is null ? null : Path.Combine(documents, MyGamesPart)),
        }.Where(p => p.Path is not null && Directory.Exists(p.Path)).ToList();

        if (parts.Count == 0)
        {
            return null;
        }

        var files = new List<ScannedFile>();
        var skipped = new List<SkippedItem>();
        foreach (var (part, path) in parts)
        {
            var scan = scanner.Scan(new SourceFolder(FolderKind.GameSaves, GameSavesName, path!, false), cancellationToken);
            files.AddRange(scan.Files.Select(f => f with { RelativePath = Path.Combine(part, f.RelativePath) }));
            skipped.AddRange(scan.Skipped);
        }

        return new FolderScan(new SourceFolder(FolderKind.GameSaves, GameSavesName, parts[0].Path!, false), files, skipped);
    }

    private FolderScan? Bookmarks(ExtraLocations where, CancellationToken cancellationToken)
    {
        // Saved into a fresh folder first, then only files whose words changed are swapped in. Otherwise every
        // backup would see new dates on the same bookmarks and copy them again, and Pro would keep an older version each time.
        // Both folders are AM Backup's own, so clearing them never touches the person's files.
        var fresh = bookmarksFolder + " (new)";
        if (Directory.Exists(fresh))
        {
            Directory.Delete(fresh, recursive: true);
        }

        Directory.CreateDirectory(fresh);
        Directory.CreateDirectory(bookmarksFolder);
        var saved = new BookmarksExporter(log).Export(where.LocalAppData, where.RoamingAppData, fresh);
        Sync(fresh, bookmarksFolder);
        Directory.Delete(fresh, recursive: true);
        return saved.Count == 0 ? null : scanner.Scan(new SourceFolder(FolderKind.Bookmarks, BookmarksName, bookmarksFolder, false), cancellationToken);
    }

    /// <summary>Makes <paramref name="target"/> hold the same files as <paramref name="source"/>, leaving files with the same contents untouched.</summary>
    internal static void Sync(string source, string target)
    {
        var wanted = Directory.GetFiles(source).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var old in Directory.GetFiles(target).Where(f => !wanted.Contains(Path.GetFileName(f))))
        {
            File.Delete(old);
        }

        foreach (var file in Directory.GetFiles(source))
        {
            var destination = Path.Combine(target, Path.GetFileName(file));
            if (!File.Exists(destination) || !File.ReadAllBytes(destination).AsSpan().SequenceEqual(File.ReadAllBytes(file)))
            {
                File.Copy(file, destination, overwrite: true);
            }
        }
    }

    private static string UniqueName(string name, HashSet<string> taken)
    {
        var candidate = name;
        for (var n = 2; !taken.Add(candidate); n++)
        {
            candidate = $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
        }

        return candidate;
    }
}
