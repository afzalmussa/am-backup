using AMBackup.Core.Automatic;
using AMBackup.Core.Backup;
using AMBackup.Core.Network;
using AMBackup.Core.Wording;
using AMBackup.Tests.Support;

namespace AMBackup.Tests.Network;

public sealed class NetworkFolderTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly MemoryLog _log = new();

    public void Dispose() => _temp.Dispose();

    private sealed class Space(params string[] reachable) : INetworkSpace
    {
        public (long Free, long Total)? GetSpace(string folder) => reachable.Contains(folder) ? (500_000_000_000, 2_000_000_000_000) : null;
    }

    private sealed class NoDrives : IDriveList
    {
        public IReadOnlyList<BackupDrive> GetDrives() => [];
    }

    [Theory]
    [InlineData(@"\\NAS\Backups", @"\\NAS\Backups\")]
    [InlineData(@"  ""\\nas\Backups\Jo\""  ", @"\\nas\Backups\Jo\")]
    [InlineData("//NAS/Backups", @"\\NAS\Backups\")]
    [InlineData("z:", @"Z:\")]
    [InlineData(@"Z:\", @"Z:\")]
    [InlineData(@"\\NAS", null)]
    [InlineData(@"C:\Users\Jo\Documents", null)]
    [InlineData("Backups", null)]
    [InlineData("", null)]
    public void Only_network_addresses_are_accepted(string typed, string? expected) =>
        Assert.Equal(expected, NetworkFolder.Normalise(typed));

    [Fact]
    public void Labels_say_which_computer_it_is_on() =>
        Assert.Equal("Backups on NAS", NetworkFolder.LabelFor(@"\\NAS\Backups\"));

    [Fact]
    public void Added_folders_are_offered_with_Pro_when_they_can_be_reached()
    {
        new AutoBackupSettings().WithNetworkFolder(@"\\NAS\Backups\").WithNetworkFolder(@"\\OFF\Share\").Save(_temp.Path, _log);

        var pro = new WithNetworkFolders(new NoDrives(), new Space(@"\\NAS\Backups\"), () => true, _temp.Path, _log).GetDrives();
        var free = new WithNetworkFolders(new NoDrives(), new Space(@"\\NAS\Backups\"), () => false, _temp.Path, _log).GetDrives();

        var nas = Assert.Single(pro);
        Assert.True(nas.IsNetwork);
        Assert.False(nas.IsFat);
        Assert.Equal("Backups on NAS", nas.Label);
        Assert.Equal(500_000_000_000, nas.FreeBytes);
        Assert.Empty(free);
    }

    [Fact]
    public void Checks_it_can_save_there_and_leaves_nothing_behind()
    {
        Assert.Null(NetworkFolder.CheckCanWrite(_temp.Path, _log));
        Assert.Empty(Directory.GetFileSystemEntries(_temp.Path));
        Assert.Equal(NetworkText.CantReach, NetworkFolder.CheckCanWrite(_temp.Combine("missing", "deeper"), _log));
    }

    [Fact]
    public async Task A_backup_to_a_network_folder_is_the_same_as_to_a_drive()
    {
        var share = _temp.Combine("NAS", "Backups") + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(share);
        var desktop = _temp.Combine("PC", "Desktop");
        Directory.CreateDirectory(desktop);
        File.WriteAllText(Path.Combine(desktop, "letter.txt"), "dear sam");
        var drive = new BackupDrive(share, "Backups on NAS", 500_000_000_000, 2_000_000_000_000, NetworkFolder.Format, false, IsNetwork: true);

        var result = await new BackupWriter(_log, false).RunAsync(
            new BackupRequest(drive, [new FolderScanner(_log).Scan(new SourceFolder(FolderKind.Desktop, "Desktop", desktop, false))], "KITCHEN-PC", "jo", DateTimeOffset.Now),
            null, default);

        Assert.Equal(BackupOutcome.Done, result.Outcome);
        Assert.Equal("dear sam", File.ReadAllText(Path.Combine(BackupStore.LatestFolder(BackupStore.PcFolder(share, "KITCHEN-PC", "jo")), "Desktop", "letter.txt")));
    }

    [Fact]
    public void Network_wording_passes_the_rules()
    {
        foreach (var text in new[] { NetworkText.Heading, NetworkText.Intro, NetworkText.NotAnAddress, NetworkText.CantReach, NetworkText.NotAllowed, NetworkText.AlreadyAdded })
        {
            Assert.True(WordingRules.Passes(text), text);
        }
    }
}
