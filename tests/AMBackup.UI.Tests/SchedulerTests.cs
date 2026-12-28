using AMBackup.Windows.Automatic;

namespace AMBackup.UI.Tests;

/// <summary>
/// Adds and removes a real Task Scheduler task, so Windows itself checks the task file. Only on the
/// build server, never on someone's own PC.
/// </summary>
public class SchedulerTests
{
    [Fact]
    public void Windows_accepts_the_task_and_it_can_be_taken_out_again()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
        {
            return;
        }

        using var temp = new TempFolder();
        var exe = Path.Combine(temp.Path, "AMBackup.exe");
        File.WriteAllText(exe, "stand-in");
        var scheduler = new WindowsAutoBackupScheduler(new MemoryLog(), temp.Combine("Data"), "build-check", exe);

        try
        {
            Assert.True(scheduler.TurnOn());
            Assert.True(scheduler.IsOn());
            Assert.True(File.Exists(temp.Combine("Data", "app", "AMBackup.exe")));
            Assert.True(scheduler.TurnOn(), "Switching on again updates the task.");
        }
        finally
        {
            Assert.True(scheduler.TurnOff());
        }

        Assert.False(scheduler.IsOn());
    }
}
