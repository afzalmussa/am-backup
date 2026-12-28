using System.Diagnostics;
using AMBackup.Core.Locking;

namespace AMBackup.UI.Tests;

/// <summary>
/// A locked backup must open without AM Backup. The Windows build server has 7-Zip, so it's asked to
/// unlock a file AM Backup locked. Skipped anywhere 7-Zip isn't installed.
/// </summary>
public class SevenZipTests
{
    [Fact]
    public void Seven_Zip_opens_a_locked_file_with_the_password()
    {
        var sevenZip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe");
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" || !File.Exists(sevenZip))
        {
            return;
        }

        using var temp = new TempFolder();
        const string password = "blue kettle #42!";
        var words = string.Concat(Enumerable.Repeat("Dear Sam, see you on Saturday. ", 5000));
        var zip = temp.Combine("letter.txt.zip");
        using (var output = File.Create(zip))
        {
            AesZip.Write(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(words)), output, "letter.txt", password, DateTime.Now, default);
        }

        var info = new ProcessStartInfo(sevenZip) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in new[] { "x", $"-p{password}", $"-o{temp.Combine("out")}", "-y", zip })
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)!;
        var said = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(60_000);

        Assert.True(process.ExitCode == 0, said);
        Assert.Equal(words, File.ReadAllText(temp.Combine("out", "letter.txt")));
    }
}
