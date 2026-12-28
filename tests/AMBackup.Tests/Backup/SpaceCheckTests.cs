using AMBackup.Core.Backup;

namespace AMBackup.Tests.Backup;

public class SpaceCheckTests
{
    private const long GB = 1024L * 1024 * 1024;

    private static BackupDrive Drive(long free, string format = "exFAT") => new(@"E:\", "USB drive", free, free * 2, format, true);

    private static ScannedFile File(long size, string name = "a.jpg") => new(name, name, size, DateTime.UtcNow);

    private static readonly FolderScan Desktop = new(new SourceFolder(FolderKind.Desktop, "Desktop", "x", false), [], []);

    private static SpaceCheckResult Check(BackupDrive drive, ScannedFile[] files) =>
        SpaceCheck.Check(drive, BackupPlanner.Plan([Desktop with { Files = files }], null, drive, "pc", _ => false));

    [Fact]
    public void Fits_when_there_is_room_to_spare()
    {
        var result = Check(Drive(10 * GB), [File(2 * GB), File(1 * GB)]);

        Assert.Equal(SpaceVerdict.Fits, result.Verdict);
        Assert.True(result.CanStart);
        Assert.Equal(0, result.ShortBy);
    }

    [Fact]
    public void Does_not_fit_when_the_drive_is_too_small()
    {
        var result = Check(Drive(1 * GB), [File(2 * GB)]);

        Assert.Equal(SpaceVerdict.NotEnoughSpace, result.Verdict);
        Assert.False(result.CanStart);
        Assert.True(result.ShortBy > 1 * GB);
    }

    [Fact]
    public void Keeps_some_room_spare_rather_than_filling_the_drive_to_the_last_byte()
    {
        var result = Check(Drive(2 * GB), [File(2 * GB)]);

        Assert.Equal(SpaceVerdict.NotEnoughSpace, result.Verdict);
    }

    [Theory]
    [InlineData("FAT32")]
    [InlineData("fat32")]
    [InlineData("FAT")]
    public void Files_of_4_GB_or_more_cannot_go_on_a_FAT32_drive(string format)
    {
        var big = File(5 * GB, "film.mp4");
        var result = Check(Drive(100 * GB, format), [big, File(1 * GB)]);

        Assert.Equal(SpaceVerdict.FitsWithoutLargeFiles, result.Verdict);
        Assert.Equal([big], result.TooBigFiles);
        Assert.True(result.CanStart);
    }

    [Theory]
    [InlineData("exFAT")]
    [InlineData("NTFS")]
    public void Big_files_are_fine_on_exFAT_and_NTFS(string format)
    {
        var result = Check(Drive(100 * GB, format), [File(5 * GB)]);

        Assert.Equal(SpaceVerdict.Fits, result.Verdict);
        Assert.Empty(result.TooBigFiles);
    }
}

public class SpaceCheckForLaterBackupsTests
{
    [Fact]
    public void Only_new_and_changed_files_need_room()
    {
        var drive = new BackupDrive(@"E:\", "USB drive", 1024L * 1024 * 1024, 2048L * 1024 * 1024, "NTFS", true);
        var when = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var big = new ScannedFile("big", "big.mp4", 5L * 1024 * 1024 * 1024, when);
        var small = new ScannedFile("small", "small.txt", 10, when);
        var scan = new FolderScan(new SourceFolder(FolderKind.Desktop, "Desktop", "x", false), [big, small], []);
        var details = new BackupDetails
        {
            AppVersion = "1", PcName = "pc", UserName = "jo", FirstBackup = DateTimeOffset.Now, LastBackup = DateTimeOffset.Now,
            LastBackupComplete = true, Folders = [], Files = [new DetailsFile("Desktop", "big.mp4", big.Size, "aa", when, DateTimeOffset.Now)],
        };

        var plan = BackupPlanner.Plan([scan], details, drive, "pc", _ => true);
        var result = SpaceCheck.Check(drive, plan);

        Assert.Equal(SpaceVerdict.Fits, result.Verdict);
        Assert.Equal(1, plan.NewCount);
    }
}
