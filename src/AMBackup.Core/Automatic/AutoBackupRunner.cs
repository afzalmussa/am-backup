using AMBackup.Core.Backup;
using AMBackup.Core.Extras;
using AMBackup.Core.Logging;
using AMBackup.Core.Status;

namespace AMBackup.Core.Automatic;

public enum AutoRunOutcome
{
    /// <summary>Not Pro, or backing up by itself is switched off.</summary>
    NotOn,

    /// <summary>No drive holding this PC's backup is plugged in.</summary>
    NoDrive,

    /// <summary>Every backup drive plugged in was backed up recently enough.</summary>
    NotDue,

    BackedUp,

    /// <summary>At least one drive couldn't be backed up, for example because it's full. A note was left for the person.</summary>
    Problem,
}

/// <summary>What a backup by itself needs. Real ones in the app, fakes in the tests.</summary>
/// <param name="Passwords">Passwords remembered on this PC for locked backups. A locked backup without one is left for the person.</param>
public sealed record AutoBackupServices(IFolderSource Folders, IFolderScanner Scanner, IDriveList Drives, IBackupWriter Writer, IExtrasFinder? Extras,
    AMBackup.Core.Locking.IPasswordStore? Passwords = null);

/// <summary>
/// Run by Windows' Task Scheduler (Pro). Backs up to every plugged-in drive that already holds this PC's
/// backup, if it's due, the same way as clicking Start backup, keeping older versions. It never starts a
/// first backup on a drive, never clears older copies to make room, and shows no window: anything the
/// person needs to know is left as a note for the Back up screen.
/// </summary>
public sealed class AutoBackupRunner(AutoBackupServices services, IAppLog log, string dataFolder, string pcName, string userName, string? appPath)
{
    /// <summary>The command-line flag the scheduled task starts the app with.</summary>
    public const string AutomaticFlag = "--automatic";

    public static readonly TimeSpan HourlyGap = TimeSpan.FromMinutes(55);
    public static readonly TimeSpan DailyGap = TimeSpan.FromHours(20);

    /// <summary>Due when the last backup that finished on this drive is older than the gap for the chosen frequency.</summary>
    public static bool IsDue(BackupDetails? details, AutoBackupFrequency frequency, DateTimeOffset now)
    {
        var last = details?.LastCompleteBackup;
        if (last is null)
        {
            return true;
        }

        var gap = frequency == AutoBackupFrequency.Hourly ? HourlyGap : DailyGap;
        return now - last.Value >= gap;
    }

    public async Task<AutoRunOutcome> RunAsync(bool isPro, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var settings = AutoBackupSettings.Load(dataFolder, log);
        if (!isPro || !settings.Automatic)
        {
            log.Info(isPro ? "Backing up by itself is switched off, so nothing was done." : "Pro isn't switched on, so the automatic backup didn't run.");
            return AutoRunOutcome.NotOn;
        }

        var due = new List<(BackupDrive Drive, BackupDetails? Details)>();
        var found = 0;
        foreach (var drive in services.Drives.GetDrives())
        {
            var pc = BackupStore.PcFolder(drive.Root, pcName, userName);
            if (!File.Exists(BackupStore.DetailsPath(pc)))
            {
                continue;
            }

            found++;
            var details = BackupStore.LoadDetails(pc, log);
            if (IsDue(details, settings.Frequency, now))
            {
                due.Add((drive, details));
            }
        }

        if (found == 0)
        {
            log.Info("No drive with this PC's backup is plugged in, so the automatic backup didn't run.");
            return AutoRunOutcome.NoDrive;
        }

        if (due.Count == 0)
        {
            log.Info("This PC was backed up recently, so the automatic backup didn't run.");
            return AutoRunOutcome.NotDue;
        }

        var scans = Scan(settings, cancellationToken);
        var problem = false;
        foreach (var (drive, details) in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var plan = BackupPlanner.Plan(scans, details, drive, BackupStore.PcFolder(drive.Root, pcName, userName));
            var space = SpaceCheck.Check(drive, plan);
            if (!space.CanStart)
            {
                log.Warning($"{drive.Root} needs {space.ShortBy} more bytes free, so the automatic backup to it didn't run.");
                new AutoRunNote(now, AutoText.DriveFull(drive, space.ShortBy)).Save(dataFolder, log);
                problem = true;
                continue;
            }

            var password = details?.Lock is { } locked ? services.Passwords?.Get(locked) : null;
            log.Info($"Automatic backup to {drive.Root} ({drive.Label}) started.");
            var result = await services.Writer.RunAsync(
                new BackupRequest(drive, scans, pcName, userName, now, appPath, KeepOlderVersions: true, Password: password), null, cancellationToken);
            log.Info($"Automatic backup to {drive.Root} finished: {result.Outcome}, {result.FilesCopied} copied, {result.Problems.Count} problems.");

            if (result.Outcome == BackupOutcome.PasswordNeeded)
            {
                new AutoRunNote(now, AutoText.PasswordNeeded(drive)).Save(dataFolder, log);
                problem = true;
                continue;
            }

            if (result.DryRun || result.BackupFolder.Length == 0)
            {
                continue;
            }

            var fresh = services.Drives.GetDrives().FirstOrDefault(d => string.Equals(d.Root, drive.Root, StringComparison.OrdinalIgnoreCase)) ?? drive;
            var complete = result.Outcome is BackupOutcome.Done or BackupOutcome.DoneWithProblems;
            new LastBackupNote(now, complete, fresh.Label, fresh.Root, fresh.FreeBytes, fresh.TotalBytes).Save(dataFolder, log);
            if (result.Outcome == BackupOutcome.Done)
            {
                continue;
            }

            new AutoRunNote(now, AutoText.ResultNote(result, drive)).Save(dataFolder, log);
            problem = true;
        }

        if (!problem)
        {
            AutoRunNote.Clear(dataFolder, log);
        }

        return problem ? AutoRunOutcome.Problem : AutoRunOutcome.BackedUp;
    }

    private IReadOnlyList<FolderScan> Scan(AutoBackupSettings settings, CancellationToken cancellationToken)
    {
        var personal = services.Folders.GetFolders();
        var scans = new List<FolderScan>();
        foreach (var folder in personal.Where(settings.Wants))
        {
            scans.Add(services.Scanner.Scan(folder, cancellationToken));
        }

        if (services.Extras is { } extras)
        {
            try
            {
                scans.AddRange(extras.Find(personal, cancellationToken).Where(s => settings.Wants(s.Folder)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.Error("Couldn't look for Outlook email, game saves and bookmarks.", ex);
            }
        }

        return ExtrasOverlap.Trim(scans);
    }
}
