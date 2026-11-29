using SafeRestorer.Core;

namespace SafeRestorer.Tests;

public class KnownFolderMatcherTests
{
    private static readonly FakeKnownFolders OldPc = new(new()
    {
        [KnownFolderId.UserProfile] = @"C:\Users\Old",
        [KnownFolderId.Desktop] = @"C:\Users\Old\OneDrive\Desktop",
        [KnownFolderId.Pictures] = @"C:\Users\Old\Pictures",
        [KnownFolderId.ProgramFiles] = @"C:\Program Files",
    });

    [Fact]
    public void Picks_most_specific_known_folder()
    {
        var match = KnownFolderMatcher.Match(@"C:\Users\Old\OneDrive\Desktop\Projects\App", OldPc);
        Assert.Equal(KnownFolderId.Desktop, match?.Id);
        Assert.Equal(@"Projects\App", match?.RelativePath);
    }

    [Fact]
    public void Known_folder_itself_has_empty_relative_path()
    {
        var match = KnownFolderMatcher.Match(@"C:\Users\Old\Pictures\", OldPc);
        Assert.Equal(KnownFolderId.Pictures, match?.Id);
        Assert.Equal("", match?.RelativePath);
    }

    [Fact]
    public void Falls_back_to_user_profile()
    {
        var match = KnownFolderMatcher.Match(@"C:\Users\Old\source\repos", OldPc);
        Assert.Equal(KnownFolderId.UserProfile, match?.Id);
        Assert.Equal(@"source\repos", match?.RelativePath);
    }

    [Fact]
    public void Similar_prefix_is_not_a_match()
    {
        // "C:\Users\Older" must not be treated as inside "C:\Users\Old".
        Assert.Null(KnownFolderMatcher.Match(@"C:\Users\Older\Stuff", OldPc));
    }

    [Fact]
    public void Path_outside_known_folders_has_no_match()
    {
        Assert.Null(KnownFolderMatcher.Match(@"D:\Games", OldPc));
    }
}

public class PathResolverTests
{
    private static readonly FakeKnownFolders NewPc = new(new()
    {
        [KnownFolderId.UserProfile] = @"C:\Users\New",
        [KnownFolderId.Desktop] = @"C:\Users\New\Desktop",
    });

    private static BackupItem Item(string original, KnownFolderId? kf = null, string rel = "") =>
        new() { OriginalPath = original, KnownFolder = kf, RelativePath = rel, DisplayName = "x" };

    [Fact]
    public void Known_folder_maps_to_new_location_even_with_other_user_name()
    {
        var resolver = new PathResolver(NewPc, new FakeFileSystem([@"C:\"], []));
        var target = resolver.Resolve(Item(@"C:\Users\Old\OneDrive\Desktop\Projects", KnownFolderId.Desktop, "Projects"));
        Assert.Equal(TargetStatus.KnownFolder, target.Status);
        Assert.Equal(@"C:\Users\New\Desktop\Projects", target.TargetPath);
    }

    [Fact]
    public void Same_path_when_drive_still_exists()
    {
        var resolver = new PathResolver(NewPc, new FakeFileSystem([@"C:\", @"D:\"], []));
        var target = resolver.Resolve(Item(@"D:\Games\Portable"));
        Assert.Equal(TargetStatus.SamePath, target.Status);
        Assert.Equal(@"D:\Games\Portable", target.TargetPath);
    }

    [Fact]
    public void Similar_path_on_other_drive_when_original_drive_is_gone()
    {
        var fs = new FakeFileSystem([@"C:\", @"E:\"], [@"E:\Games"]);
        var target = new PathResolver(NewPc, fs).Resolve(Item(@"D:\Games\Portable"));
        Assert.Equal(TargetStatus.Similar, target.Status);
        Assert.Equal(@"E:\Games\Portable", target.TargetPath);
    }

    [Fact]
    public void Similar_prefers_drive_with_deeper_match()
    {
        var fs = new FakeFileSystem([@"C:\", @"E:\", @"F:\"], [@"E:\Games", @"F:\Games", @"F:\Games\Portable"]);
        var target = new PathResolver(NewPc, fs).Resolve(Item(@"D:\Games\Portable"));
        Assert.Equal(@"F:\Games\Portable", target.TargetPath);
    }

    [Fact]
    public void Needs_choice_when_nothing_fits()
    {
        var fs = new FakeFileSystem([@"C:\"], []);
        var target = new PathResolver(NewPc, fs).Resolve(Item(@"D:\Games\Portable"));
        Assert.Equal(TargetStatus.NeedsChoice, target.Status);
        Assert.Null(target.TargetPath);
    }

    [Fact]
    public void Backup_drive_is_not_suggested_as_a_similar_place()
    {
        // The backup sits on E: (an external disk reported as fixed); it must not be offered for D:\Games.
        var fs = new FakeFileSystem([@"C:\", @"E:\"], [@"E:\Games"]);
        var resolver = new PathResolver(NewPc, fs, excludedRoot: @"E:\");
        Assert.Equal(TargetStatus.NeedsChoice, resolver.Resolve(Item(@"D:\Games\Portable")).Status);
    }

    [Fact]
    public void Backup_drive_with_a_different_old_disk_needs_a_choice()
    {
        // The old PC had an internal E: with E:\Music; now E: is the USB disk with the backup and no such folder.
        var fs = new FakeFileSystem([@"C:\", @"E:\"], [@"E:\SafeRestorer"]);
        var resolver = new PathResolver(NewPc, fs, excludedRoot: @"E:\");
        Assert.Equal(TargetStatus.NeedsChoice, resolver.Resolve(Item(@"E:\Music")).Status);
    }

    [Fact]
    public void Backup_on_the_same_disk_as_the_data_restores_in_place()
    {
        // Backup kept on the second internal disk (D:\Backups) next to the data (D:\Games\Portable).
        var fs = new FakeFileSystem([@"C:\", @"D:\"], [@"D:\Backups", @"D:\Games"]);
        var resolver = new PathResolver(NewPc, fs, excludedRoot: @"D:\");
        var target = resolver.Resolve(Item(@"D:\Games\Portable"));
        Assert.Equal(TargetStatus.SamePath, target.Status);
        Assert.Equal(@"D:\Games\Portable", target.TargetPath);
    }
}

public class PathUtilTests
{
    [Theory]
    [InlineData(@"C:\A\B", @"C:\A", true)]
    [InlineData(@"C:\A", @"C:\A\", true)]
    [InlineData(@"c:\a\b", @"C:\A", true)]
    [InlineData(@"C:\AB", @"C:\A", false)]
    [InlineData(@"C:\A", @"C:\A\B", false)]
    [InlineData(@"C:\A", @"C:\", true)]
    public void IsSameOrInside(string path, string parent, bool expected) =>
        Assert.Equal(expected, PathUtil.IsSameOrInside(path, parent));

    [Fact]
    public void SafeName_removes_invalid_characters() =>
        Assert.Equal("a_b_c", PathUtil.SafeName("a:b?c"));

    [Fact]
    public void DisplayName_of_drive_root() => Assert.Equal("D:", PathUtil.DisplayName(@"D:\"));
}

public class ProgressTests
{
    [Fact]
    public void Remaining_time_from_speed()
    {
        var p = new CopyProgress(CopiedBytes: 100, TotalBytes: 1100, ProcessedFiles: 1, TotalFiles: 10, "", "", BytesPerSecond: 10);
        Assert.Equal(TimeSpan.FromSeconds(100), p.Remaining);
    }

    [Fact]
    public void Remaining_unknown_before_any_progress() =>
        Assert.Null(new CopyProgress(0, 100, 0, 1, "", "", 0).Remaining);
}

public class SpaceCheckTests
{
    private const long MB = 1024 * 1024;

    [Fact]
    public void Adds_up_targets_on_the_same_drive()
    {
        var shortages = SpaceCheck.FindShortages(
            [(@"C:\Users\A\Desktop\X", 600 * MB), (@"C:\Data\Y", 600 * MB), (@"D:\Games", 10 * MB)],
            drive => drive.StartsWith("C", StringComparison.OrdinalIgnoreCase) ? 1000 * MB : 50_000 * MB);

        var c = Assert.Single(shortages);
        Assert.Equal(@"C:\", c.Drive);
        Assert.Equal(1200 * MB, c.NeededBytes);
    }

    [Fact]
    public void Unknown_free_space_is_not_reported() =>
        Assert.Empty(SpaceCheck.FindShortages([(@"\server\share\x", 10 * MB)], _ => null));
}

public class UpdateCheckerTests
{
    private const string Json = """{ "tag_name": "v1.6.0", "html_url": "https://github.com/xlemii/safe-restorer/releases/tag/v1.6.0", "name": "x" }""";

    [Fact]
    public void Parses_the_latest_release()
    {
        var release = UpdateChecker.Parse(Json);
        Assert.NotNull(release);
        Assert.Equal(new Version(1, 6, 0), release!.Version);
        Assert.EndsWith("/v1.6.0", release.Url);
    }

    [Theory]
    [InlineData("1.5.0", true)]
    [InlineData("1.6.0", false)]
    [InlineData("1.6", false)]
    [InlineData("2.0.0", false)]
    public void Compares_versions(string current, bool newer) =>
        Assert.Equal(newer, UpdateChecker.IsNewer(UpdateChecker.Parse(Json)!, current));

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""{ "tag_name": "latest", "html_url": "x" }""")]
    public void Bad_responses_give_null(string json) => Assert.Null(UpdateChecker.Parse(json));

    [Fact]
    public void Version_suffix_is_ignored() => Assert.Equal(new Version(2, 0, 0), UpdateChecker.ParseVersion("v2.0.0-beta1"));
}
