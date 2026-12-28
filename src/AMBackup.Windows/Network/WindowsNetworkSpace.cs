using System.Runtime.InteropServices;
using AMBackup.Core.Logging;
using AMBackup.Core.Network;

namespace AMBackup.Windows.Network;

/// <summary>
/// Asks Windows how much room a network folder has. Gives up after a few seconds, so a NAS that's
/// switched off doesn't hold up the screen.
/// </summary>
public sealed class WindowsNetworkSpace(IAppLog log) : INetworkSpace
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    public (long Free, long Total)? GetSpace(string folder)
    {
        var ask = Task.Run(() =>
        {
            if (!Directory.Exists(folder))
            {
                return ((long, long)?)null;
            }

            return GetDiskFreeSpaceEx(folder, out var free, out var total, out _) ? ((long)free, (long)total) : null;
        });

        try
        {
            if (ask.Wait(Wait))
            {
                return ask.Result;
            }
        }
        catch (AggregateException ex)
        {
            log.Warning($"Couldn't check {folder}: {ex.InnerException?.Message}");
            return null;
        }

        log.Warning($"{folder} didn't answer within {Wait.TotalSeconds} seconds.");
        return null;
    }

#pragma warning disable SYSLIB1054 // LibraryImport would need unsafe code switched on for one call.
    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string directory, out ulong freeToCaller, out ulong total, out ulong totalFree);
#pragma warning restore SYSLIB1054
}
