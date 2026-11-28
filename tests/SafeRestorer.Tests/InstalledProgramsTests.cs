using SafeRestorer.Core;

namespace SafeRestorer.Tests;

public class InstalledProgramsTests
{
    private static UninstallEntry E(string? name, string? version = "1.0", bool system = false, string? parent = null,
        string? release = null, string? url = null) =>
        new(name, version, "Pub", url, system, parent, release);

    [Fact]
    public void Filter_drops_system_components_updates_and_duplicates()
    {
        var list = InstalledProgramsFilter.Apply(
        [
            E("Steam", url: "https://store.steampowered.com"),
            E("Steam", url: "https://store.steampowered.com"), // same program seen in two registry views
            E("Hidden driver", system: true),
            E("Update for Office", parent: "Office"),
            E("Some hotfix", release: "Hotfix"),
            E("Security Update for Windows (KB5034441)"),
            E(null),
            E("  "),
            E("7-Zip 24.08 (x64)", url: "not-a-url"),
        ]);

        Assert.Equal(["7-Zip 24.08 (x64)", "Steam"], list.Select(p => p.Name));
        Assert.Equal("", list[0].Url); // non-http links are dropped
        Assert.Equal("https://store.steampowered.com", list[1].Url);
    }

    [Theory]
    [InlineData("Steam", "Valve.Steam", true)]
    [InlineData("Mozilla Firefox (x64 pl)", "Mozilla.Firefox", true)]
    [InlineData("Microsoft Visual Studio Code (User)", "Microsoft.VisualStudioCode", true)]
    [InlineData("7-Zip 24.08 (x64)", "7zip.7zip", true)]
    [InlineData("Git", "Git.Git", true)]
    [InlineData("GitHub Desktop", "Git.Git", false)]
    [InlineData("NVIDIA App", "Git.Git", false)]
    public void Winget_matching_is_conservative(string name, string id, bool expected) =>
        Assert.Equal(expected, WingetMatcher.IsInWinget(new InstalledProgram(name, "", "", ""), [id]));

    [Fact]
    public void Writer_splits_manual_and_winget_sections()
    {
        using var tmp = new TempDir();
        var file = Path.Combine(tmp.Path, "list.txt");
        ProgramListWriter.Write(file,
            [new("Steam", "2.10", "Valve", "https://store.steampowered.com"), new("NVIDIA App", "11.0", "NVIDIA", "")],
            ["Valve.Steam"], ProgramListLabels.English, "PC", DateTimeOffset.Now);

        var text = File.ReadAllText(file);
        var manual = text.IndexOf("=== To download manually (1) ===", StringComparison.Ordinal);
        var winget = text.IndexOf("=== Safe Restorer can reinstall these with winget (1) ===", StringComparison.Ordinal);
        Assert.True(manual >= 0 && winget > manual);
        Assert.True(text.IndexOf("NVIDIA App", StringComparison.Ordinal) is var n && n > manual && n < winget);
        Assert.True(text.IndexOf("Steam", winget, StringComparison.Ordinal) > winget);
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(file)[..3]); // BOM so Notepad shows accented letters correctly
    }

    [Fact]
    public async Task Backup_writes_program_list_and_records_it_in_manifest()
    {
        using var tmp = new TempDir();
        var src = tmp.Sub("src");
        TempDir.WriteFile(Path.Combine(src, "a.txt"), "a");
        var engine = new BackupEngine(new FakeKnownFolders([]), programs: new FakePrograms());
        var plan = await engine.PlanAsync(new BackupOptions
        {
            Folders = [src], DestinationRoot = tmp.Sub("usb"), ExportProgramList = true,
        });
        var result = await engine.RunAsync(plan);

        Assert.Equal(2, result.ProgramListCount);
        var manifest = ManifestSerializer.Load(Path.Combine(result.BackupDirectory, BackupManifest.FileName));
        Assert.Equal(ProgramListLabels.English.FileName, manifest.ProgramListFile);
        Assert.Contains("NVIDIA App", File.ReadAllText(Path.Combine(result.BackupDirectory, manifest.ProgramListFile!)));
    }

    private sealed class FakePrograms : IInstalledProgramsSource
    {
        public IReadOnlyList<InstalledProgram> Read() =>
            [new("NVIDIA App", "11.0", "NVIDIA", ""), new("Steam", "2.10", "Valve", "")];
    }
}
