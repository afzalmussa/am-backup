using System.Diagnostics;
using System.Text;
using AMBackup.Core.Automatic;
using AMBackup.Core.Logging;

namespace AMBackup.Windows.Automatic;

/// <summary>
/// Adds and removes AM Backup's task with schtasks.exe, which comes with Windows. The task belongs to
/// this Windows account and runs without administrator permission. It starts a copy of the app kept in
/// the app's own folder, so it keeps working if the downloaded file is moved or deleted.
/// </summary>
public sealed class WindowsAutoBackupScheduler(IAppLog log, string dataRoot, string userName, string? runningExe) : IAutoBackupScheduler
{
    private string InstalledExe => Path.Combine(dataRoot, "app", "AMBackup.exe");

    private string TaskName => ScheduledTaskXml.TaskName(userName);

    public bool TurnOn()
    {
        if (!CopyApp())
        {
            return false;
        }

        var xmlPath = Path.Combine(dataRoot, "automatic-backup-task.xml");
        try
        {
            File.WriteAllText(xmlPath, ScheduledTaskXml.Build(InstalledExe, DateTime.Now.AddMinutes(1)), Encoding.Unicode);
            return Run("/Create", "/F", "/TN", TaskName, "/XML", xmlPath) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error("Couldn't write the task file.", ex);
            return false;
        }
        finally
        {
            try
            {
                File.Delete(xmlPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Warning($"Couldn't delete {xmlPath}: {ex.Message}");
            }
        }
    }

    public bool TurnOff() => !IsOn() || Run("/Delete", "/F", "/TN", TaskName) == 0;

    public bool IsOn() => Run("/Query", "/TN", TaskName) == 0;

    /// <summary>Keeps the task's copy of the app the same as the one running, so an update reaches it.</summary>
    public void KeepAppUpToDate()
    {
        if (IsOn())
        {
            CopyApp();
        }
    }

    private bool CopyApp()
    {
        if (runningExe is null || !File.Exists(runningExe))
        {
            log.Warning("Couldn't find this app's own file to copy for the task.");
            return false;
        }

        if (string.Equals(Path.GetFullPath(runningExe), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            var running = new FileInfo(runningExe);
            var installed = new FileInfo(InstalledExe);
            if (installed.Exists && installed.Length == running.Length && installed.LastWriteTimeUtc == running.LastWriteTimeUtc)
            {
                return true;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(InstalledExe)!);
            File.Copy(runningExe, InstalledExe + ".partial", overwrite: true);
            File.Move(InstalledExe + ".partial", InstalledExe, overwrite: true);
            File.SetLastWriteTimeUtc(InstalledExe, running.LastWriteTimeUtc);
            log.Info($"Copied the app to {InstalledExe} for backing up by itself.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Usually because a backup by itself is running from that copy right now. The next start tries again.
            log.Warning($"Couldn't copy the app to {InstalledExe}: {ex.Message}");
            return File.Exists(InstalledExe);
        }
    }

    private int Run(params string[] arguments)
    {
        var info = new ProcessStartInfo("schtasks.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(info)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                process.Kill();
                log.Warning($"schtasks {arguments[0]} took too long and was stopped.");
                return -1;
            }

            var text = (output.Result + " " + error.Result).Trim();
            if (process.ExitCode != 0 && arguments[0] != "/Query")
            {
                log.Warning($"schtasks {arguments[0]} said {process.ExitCode}: {text}");
            }
            else if (arguments[0] != "/Query")
            {
                log.Info($"schtasks {arguments[0]} {TaskName}: {text}");
            }

            return process.ExitCode;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            log.Error("Couldn't run schtasks.exe.", ex);
            return -1;
        }
    }
}
