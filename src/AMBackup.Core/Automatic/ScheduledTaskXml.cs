using System.Security;

namespace AMBackup.Core.Automatic;

/// <summary>
/// The Task Scheduler task for backing up by itself. A task for this Windows account only, which runs
/// only while the person is signed in, so it never needs administrator permission. It starts the app
/// every 15 minutes; the app decides whether a backup is due and quietly stops if not.
/// </summary>
public static class ScheduledTaskXml
{
    public static string TaskName(string userName) => $"AM Backup ({userName})";

    public static string Build(string exePath, DateTime start)
    {
        var command = SecurityElement.Escape(exePath);
        var when = start.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Author>AM Software</Author>
                <Description>Backs up your files with AM Backup when your backup drive is plugged in. Switch it off in AM Backup.</Description>
              </RegistrationInfo>
              <Triggers>
                <TimeTrigger>
                  <StartBoundary>{when}</StartBoundary>
                  <Enabled>true</Enabled>
                  <Repetition>
                    <Interval>PT15M</Interval>
                    <StopAtDurationEnd>false</StopAtDurationEnd>
                  </Repetition>
                </TimeTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>LeastPrivilege</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{command}</Command>
                  <Arguments>{AutoBackupRunner.AutomaticFlag}</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;
    }
}
