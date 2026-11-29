using SafeRestorer.Core;

namespace SafeRestorer.Tests;

public class EngineTests
{
    private static readonly DateTime OldTime = new(2020, 5, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Old PC with a Desktop folder and a folder on D:, backed up to a "pendrive" folder.</summary>
    private static async Task<(BackupResult Result, string Desktop, string Games)> MakeBackup(TempDir tmp)
    {
        var desktop = tmp.Sub("old", "Users", "Old", "Desktop");
        var games = tmp.Sub("old", "D", "Games");
        TempDir.WriteFile(Path.Combine(desktop, "Projects", "readme.txt"), "hello", OldTime);
        TempDir.WriteFile(Path.Combine(desktop, "Projects", "src", "main.cs"), "code", OldTime);
        Directory.CreateDirectory(Path.Combine(desktop, "Projects", "empty"));
        TempDir.WriteFile(Path.Combine(games, "game.exe"), new string('x', 3000), OldTime);

        var engine = new BackupEngine(new FakeKnownFolders(new() { [KnownFolderId.Desktop] = desktop }));
        var plan = await engine.PlanAsync(new BackupOptions
        {
            Folders = [Path.Combine(desktop, "Projects"), games],
            DestinationRoot = tmp.Sub("usb"),
            Name = "Test",
        });
        return (await engine.RunAsync(plan), desktop, games);
    }

    [Fact]
    public async Task Backup_writes_data_and_manifest()
    {
        using var tmp = new TempDir();
        var (result, _, _) = await MakeBackup(tmp);

        Assert.False(result.Cancelled);
        Assert.True(result.Manifest.Completed);
        Assert.StartsWith(Path.Combine(tmp.Path, "usb", "SafeRestorer", "backups"), result.BackupDirectory);

        var loaded = ManifestSerializer.Load(Path.Combine(result.BackupDirectory, BackupManifest.FileName));
        Assert.Equal(2, loaded.Items.Count);
        Assert.Equal(KnownFolderId.Desktop, loaded.Items[0].KnownFolder);
        Assert.Equal("Projects", loaded.Items[0].RelativePath);
        Assert.Null(loaded.Items[1].KnownFolder);
        Assert.Equal(2, loaded.Items[0].FileCount);
        Assert.True(Directory.Exists(Path.Combine(result.BackupDirectory, loaded.Items[0].StoredPath, "empty")));
        Assert.Equal("hello", File.ReadAllText(Path.Combine(result.BackupDirectory, loaded.Items[0].StoredPath, "readme.txt")));
    }

    [Fact]
    public async Task Locator_finds_backup_from_drive_root()
    {
        using var tmp = new TempDir();
        var (result, _, _) = await MakeBackup(tmp);
        var found = BackupLocator.Find(Path.Combine(tmp.Path, "usb"));
        Assert.Single(found);
        Assert.Equal(result.Manifest.Id, found[0].Manifest.Id);
    }

    [Fact]
    public async Task Restore_round_trip_keeps_content_and_dates()
    {
        using var tmp = new TempDir();
        var (backup, _, _) = await MakeBackup(tmp);
        var newDesktop = tmp.Sub("new", "Users", "New", "Desktop");

        var resolver = new PathResolver(new FakeKnownFolders(new() { [KnownFolderId.Desktop] = newDesktop }),
            new FakeFileSystem([], []));
        var item = backup.Manifest.Items[0];
        var target = resolver.Resolve(item);
        Assert.Equal(Path.Combine(newDesktop, "Projects"), target.TargetPath);

        var result = await new RestoreEngine().RunAsync(backup.BackupDirectory, [new RestoreJob(item, target.TargetPath!)],
            ConflictPolicy.KeepBoth, "restored");

        Assert.Equal(2, result.Copied);
        Assert.Empty(result.Errors);
        var restored = Path.Combine(newDesktop, "Projects", "src", "main.cs");
        Assert.Equal("code", File.ReadAllText(restored));
        Assert.Equal(OldTime, File.GetLastWriteTimeUtc(restored));
        Assert.True(Directory.Exists(Path.Combine(newDesktop, "Projects", "empty")));
    }

    [Theory]
    [InlineData(ConflictPolicy.KeepBoth, "mine", "hello")]
    [InlineData(ConflictPolicy.Overwrite, "hello", null)]
    [InlineData(ConflictPolicy.SkipExisting, "mine", null)]
    public async Task Conflict_policies(ConflictPolicy policy, string expectedOriginal, string? expectedRenamed)
    {
        using var tmp = new TempDir();
        var (backup, _, _) = await MakeBackup(tmp);
        var target = tmp.Sub("target");
        TempDir.WriteFile(Path.Combine(target, "readme.txt"), "mine"); // different file, newer date
        File.Copy(Path.Combine(backup.BackupDirectory, backup.Manifest.Items[0].StoredPath, "src", "main.cs"),
            Path.Combine(tmp.Sub("target", "src"), "main.cs")); // identical file

        var result = await new RestoreEngine().RunAsync(backup.BackupDirectory,
            [new RestoreJob(backup.Manifest.Items[0], target)], policy, "restored");

        Assert.Equal(1, result.Identical);
        Assert.Equal(expectedOriginal, File.ReadAllText(Path.Combine(target, "readme.txt")));
        var renamed = Path.Combine(target, "readme (restored).txt");
        if (expectedRenamed is null) Assert.False(File.Exists(renamed));
        else Assert.Equal(expectedRenamed, File.ReadAllText(renamed));
    }

    [Fact]
    public async Task Excluded_files_are_not_copied()
    {
        using var tmp = new TempDir();
        var src = tmp.Sub("src");
        TempDir.WriteFile(Path.Combine(src, "keep.txt"), "keep");
        var skip = TempDir.WriteFile(Path.Combine(src, "sub", "SKIP.bin"), new string('x', 100));
        var engine = new BackupEngine(new FakeKnownFolders([]));
        var plan = await engine.PlanAsync(new BackupOptions
        {
            Folders = [src],
            DestinationRoot = tmp.Sub("usb"),
            ExcludedFiles = new HashSet<string>([skip.ToLowerInvariant()], StringComparer.OrdinalIgnoreCase),
        });

        Assert.Equal(1, plan.TotalFiles);
        Assert.Equal(4, plan.TotalBytes);

        var result = await engine.RunAsync(plan);
        var stored = Path.Combine(result.BackupDirectory, result.Manifest.Items[0].StoredPath);
        Assert.True(File.Exists(Path.Combine(stored, "keep.txt")));
        Assert.False(File.Exists(Path.Combine(stored, "sub", "SKIP.bin")));
        Assert.True(Directory.Exists(Path.Combine(stored, "sub"))); // folder structure stays
        var item = ManifestSerializer.Load(Path.Combine(result.BackupDirectory, BackupManifest.FileName)).Items[0];
        Assert.Equal(1, item.ExcludedCount);
        Assert.Equal([Path.Combine("sub", "SKIP.bin")], item.ExcludedFiles); // remembered for "Same as last backup"
    }

    [Fact]
    public async Task Restore_skips_unticked_files()
    {
        using var tmp = new TempDir();
        var (backup, _, _) = await MakeBackup(tmp);
        var target = Path.Combine(tmp.Path, "restored");
        var skip = new HashSet<string>([Path.Combine("SRC", "MAIN.CS")], StringComparer.OrdinalIgnoreCase);

        var result = await new RestoreEngine().RunAsync(backup.BackupDirectory,
            [new RestoreJob(backup.Manifest.Items[0], target, skip)], ConflictPolicy.KeepBoth, "restored");

        Assert.Equal(1, result.Copied);
        Assert.True(File.Exists(Path.Combine(target, "readme.txt")));
        Assert.False(File.Exists(Path.Combine(target, "src", "main.cs")));
    }

    [Fact]
    public void UniqueName_counts_up()
    {
        using var tmp = new TempDir();
        var file = TempDir.WriteFile(Path.Combine(tmp.Path, "a.txt"), "1");
        TempDir.WriteFile(Path.Combine(tmp.Path, "a (restored).txt"), "2");
        Assert.Equal(Path.Combine(tmp.Path, "a (restored 2).txt"), RestoreEngine.UniqueName(file, "restored"));
    }

    [Fact]
    public async Task Cancelled_backup_is_marked_incomplete()
    {
        using var tmp = new TempDir();
        var src = tmp.Sub("src");
        TempDir.WriteFile(Path.Combine(src, "a.txt"), "a");
        var engine = new BackupEngine(new FakeKnownFolders([]));
        var plan = await engine.PlanAsync(new BackupOptions { Folders = [src], DestinationRoot = tmp.Sub("usb") });

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var result = await engine.RunAsync(plan, ct: cts.Token);

        Assert.True(result.Cancelled);
        var loaded = ManifestSerializer.Load(Path.Combine(result.BackupDirectory, BackupManifest.FileName));
        Assert.False(loaded.Completed);
    }

    [Fact]
    public void Validate_detects_overlap_and_destination_inside_source()
    {
        using var tmp = new TempDir();
        var a = tmp.Sub("a");
        var ab = tmp.Sub("a", "b");
        var problems = BackupEngine.Validate([a, ab], ab);
        Assert.Contains(problems, p => p.Kind == ValidationProblemKind.Overlapping && p.Path == ab);
        Assert.Contains(problems, p => p.Kind == ValidationProblemKind.DestinationInsideFolder && p.Path == a);
    }

    [Fact]
    public void Validate_accepts_good_selection()
    {
        using var tmp = new TempDir();
        Assert.Empty(BackupEngine.Validate([tmp.Sub("a"), tmp.Sub("b")], tmp.Sub("usb")));
    }

    [Fact]
    public void Winget_filter_keeps_only_selected_packages()
    {
        using var tmp = new TempDir();
        var file = TempDir.WriteFile(Path.Combine(tmp.Path, "w.json"), """
            {"Sources":[{"Packages":[{"PackageIdentifier":"Git.Git"},{"PackageIdentifier":"Mozilla.Firefox"}],
              "SourceDetails":{"Name":"winget"}}]}
            """);
        Assert.Equal(2, WingetService.ReadPackages(file).Count);

        var filtered = Path.Combine(tmp.Path, "f.json");
        WingetService.WriteFiltered(file, ["mozilla.firefox"], filtered);
        var left = WingetService.ReadPackages(filtered);
        Assert.Single(left);
        Assert.Equal("Mozilla.Firefox", left[0].Id);
    }
}

public class LogTests
{
    [Fact]
    public async Task Backup_and_restore_write_logs_on_the_drive()
    {
        using var tmp = new TempDir();
        var src = tmp.Sub("src");
        TempDir.WriteFile(Path.Combine(src, "a.txt"), "a");
        var engine = new BackupEngine(new FakeKnownFolders([]));
        var backup = await engine.RunAsync(await engine.PlanAsync(new BackupOptions { Folders = [src], DestinationRoot = tmp.Sub("usb") }));

        Assert.NotNull(backup.LogPath);
        var text = File.ReadAllText(backup.LogPath!);
        Assert.Contains("Status:", text);
        Assert.Contains("completed", text);
        Assert.Contains(src, text);

        var restore = await new RestoreEngine().RunAsync(backup.BackupDirectory,
            [new RestoreJob(backup.Manifest.Items[0], tmp.Sub("target"))], ConflictPolicy.KeepBoth, "restored");
        Assert.NotNull(restore.LogPath);
        Assert.StartsWith("restore-log-", Path.GetFileName(restore.LogPath));
        Assert.Contains("Copied:", File.ReadAllText(restore.LogPath!));
    }
}

public class UpdateTests
{
    [Fact]
    public async Task Update_copies_only_new_and_changed_files_and_keeps_deleted_ones()
    {
        using var tmp = new TempDir();
        var src = tmp.Sub("src");
        var old = new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        TempDir.WriteFile(Path.Combine(src, "same.txt"), "same", old);
        TempDir.WriteFile(Path.Combine(src, "changed.txt"), "v1", old);
        TempDir.WriteFile(Path.Combine(src, "deleted.txt"), "bye", old);
        var usb = tmp.Sub("usb");
        var engine = new BackupEngine(new FakeKnownFolders([]));
        var first = await engine.RunAsync(await engine.PlanAsync(new BackupOptions { Folders = [src], DestinationRoot = usb }));

        // Change the computer: edit one file, delete one, add one; also select a second folder.
        TempDir.WriteFile(Path.Combine(src, "changed.txt"), "version 2", old.AddDays(1));
        File.Delete(Path.Combine(src, "deleted.txt"));
        TempDir.WriteFile(Path.Combine(src, "new.txt"), "new");
        var second = tmp.Sub("docs");
        TempDir.WriteFile(Path.Combine(second, "cv.txt"), "cv");

        var update = await engine.RunAsync(await engine.PlanAsync(new BackupOptions
        {
            Folders = [src, second], DestinationRoot = usb, UpdateBackupDirectory = first.BackupDirectory,
        }));

        Assert.True(update.Updated);
        Assert.Equal(first.BackupDirectory, update.BackupDirectory);
        Assert.Single(BackupLocator.Find(usb)); // no second backup folder was created

        var item = update.Manifest.Items[0];
        Assert.Equal(first.Manifest.Items[0].StoredPath, item.StoredPath);
        Assert.Equal(1, item.UnchangedCount);   // same.txt
        Assert.Equal(3, item.FileCount);        // same + changed + new
        Assert.Equal(1, item.StaleCount);       // deleted.txt stays in the backup
        var stored = Path.Combine(update.BackupDirectory, item.StoredPath);
        Assert.Equal("version 2", File.ReadAllText(Path.Combine(stored, "changed.txt")));
        Assert.True(File.Exists(Path.Combine(stored, "deleted.txt")));

        Assert.Equal(2, update.Manifest.Items.Count);
        Assert.Equal("002", update.Manifest.Items[1].Id);
        Assert.NotNull(update.Manifest.UpdatedAt);
        Assert.True(update.Manifest.Completed);
    }
}

public class VerifyTests
{
    [Fact]
    public async Task Verified_backup_and_restore_copy_identical_bytes()
    {
        using var tmp = new TempDir();
        var src = tmp.Sub("src");
        var data = new byte[3_000_000];
        new Random(42).NextBytes(data);
        File.WriteAllBytes(Path.Combine(src, "big.bin"), data);

        var engine = new BackupEngine(new FakeKnownFolders([]));
        var backup = await engine.RunAsync(await engine.PlanAsync(new BackupOptions
        {
            Folders = [src], DestinationRoot = tmp.Sub("usb"), Verify = true,
        }));
        Assert.Empty(backup.Manifest.Items[0].Skipped);

        var target = tmp.Sub("target");
        var restore = await new RestoreEngine().RunAsync(backup.BackupDirectory,
            [new RestoreJob(backup.Manifest.Items[0], target)], ConflictPolicy.KeepBoth, "restored", verify: true);
        Assert.Empty(restore.Errors);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(target, "big.bin")));
    }
}

public class DriveLostTests
{
    [Fact]
    public async Task Backup_stops_when_the_drive_disappears()
    {
        using var tmp = new TempDir();
        var src = tmp.Sub("src");
        var a = TempDir.WriteFile(Path.Combine(src, "a.txt"), "a");
        TempDir.WriteFile(Path.Combine(src, "b.txt"), "b");
        TempDir.WriteFile(Path.Combine(src, "c.txt"), "c");

        // The first file cannot be read (locked) and at that moment the drive is "gone".
        using var locked = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.None);
        var engine = new BackupEngine(new FakeKnownFolders([])) { DriveAvailable = _ => false };
        var result = await engine.RunAsync(await engine.PlanAsync(new BackupOptions { Folders = [src], DestinationRoot = tmp.Sub("usb") }));

        Assert.True(result.DriveLost);
        Assert.False(result.Cancelled);
        Assert.True(result.Manifest.Items[0].FileCount < 3);   // stopped at the locked file, not all were tried
        Assert.Empty(result.Manifest.Items[0].Skipped);        // no flood of errors
        Assert.Null(result.LogPath);
    }

    [Fact]
    public async Task One_locked_file_is_just_skipped_when_the_drive_is_fine()
    {
        using var tmp = new TempDir();
        var src = tmp.Sub("src");
        var a = TempDir.WriteFile(Path.Combine(src, "a.txt"), "a");
        TempDir.WriteFile(Path.Combine(src, "b.txt"), "b");

        using var locked = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.None);
        var engine = new BackupEngine(new FakeKnownFolders([]));
        var result = await engine.RunAsync(await engine.PlanAsync(new BackupOptions { Folders = [src], DestinationRoot = tmp.Sub("usb") }));

        Assert.False(result.DriveLost);
        Assert.Equal(1, result.Manifest.Items[0].FileCount);
        Assert.Single(result.Manifest.Items[0].Skipped);
    }

    [Fact]
    public async Task Restore_stops_when_the_backup_drive_disappears()
    {
        using var tmp = new TempDir();
        var src = tmp.Sub("src");
        TempDir.WriteFile(Path.Combine(src, "a.txt"), "a");
        TempDir.WriteFile(Path.Combine(src, "b.txt"), "b");
        var engine = new BackupEngine(new FakeKnownFolders([]));
        var backup = await engine.RunAsync(await engine.PlanAsync(new BackupOptions { Folders = [src], DestinationRoot = tmp.Sub("usb") }));

        var storedA = Path.Combine(backup.BackupDirectory, backup.Manifest.Items[0].StoredPath, "a.txt");
        using var locked = new FileStream(storedA, FileMode.Open, FileAccess.Read, FileShare.None);
        var restore = await new RestoreEngine { DriveAvailable = _ => false }.RunAsync(backup.BackupDirectory,
            [new RestoreJob(backup.Manifest.Items[0], tmp.Sub("target"))], ConflictPolicy.KeepBoth, "restored");

        Assert.True(restore.DriveLost);
        Assert.Empty(restore.Errors);
        Assert.True(restore.Copied < 2);
    }
}
