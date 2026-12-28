namespace AMBackup.Core.Configuration;

/// <summary>
/// Command-line options. Unknown arguments are kept so they can be written to the log
/// rather than silently ignored.
/// </summary>
/// <param name="Automatic">Started by the Task Scheduler task to back up by itself (Pro): no window.</param>
public sealed record AppOptions(bool DryRun, IReadOnlyList<string> UnknownArguments, bool Automatic = false)
{
    /// <summary>Runs everything as normal but writes nothing to the drive, only logging what it would have done.</summary>
    public const string DryRunFlag = "--dry-run";

    public static AppOptions Default { get; } = new(false, []);

    public static AppOptions Parse(IEnumerable<string>? args)
    {
        var dryRun = false;
        var automatic = false;
        var unknown = new List<string>();

        foreach (var raw in args ?? [])
        {
            var arg = raw.Trim();
            if (arg.Length == 0)
            {
                continue;
            }

            // Accept the common Windows spellings too, so a typo in a shortcut doesn't
            // quietly turn a test run into a real one.
            switch (arg.ToLowerInvariant())
            {
                case DryRunFlag:
                case "--dryrun":
                case "/dry-run":
                case "/dryrun":
                    dryRun = true;
                    break;
                case AMBackup.Core.Automatic.AutoBackupRunner.AutomaticFlag:
                case "/automatic":
                    automatic = true;
                    break;
                default:
                    unknown.Add(arg);
                    break;
            }
        }

        return new AppOptions(dryRun, unknown, automatic);
    }
}
