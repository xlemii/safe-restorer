using SafeRestorer.Core;

namespace SafeRestorer.Tests;

public class FileTreeTests
{
    private static ScannedFile F(string rel, long size = 1) => new(@"C:\root\" + rel, rel, size);

    [Fact]
    public void Builds_nested_folders_with_totals()
    {
        var root = FileTreeNode.Build(
        [
            F(@"b.txt", 2),
            F(@"Photos\2024\x.jpg", 10),
            F(@"Photos\2024\a.jpg", 20),
            F(@"Photos\cover.png", 5),
            F(@"Docs\cv.pdf", 7),
        ]);

        Assert.Equal(["Docs", "Photos"], root.Folders.Select(f => f.Name));
        Assert.Equal(["b.txt"], root.Files.Select(f => f.RelativePath));
        Assert.Equal(5, root.AllFiles.Count);
        Assert.Equal(44, root.TotalBytes);

        var photos = root.Folders[1];
        Assert.Equal(0, photos.Depth);
        Assert.Equal("Photos", photos.RelativePath);
        Assert.Equal(3, photos.AllFiles.Count);
        Assert.Equal(35, photos.TotalBytes);

        var year = Assert.Single(photos.Folders);
        Assert.Equal(1, year.Depth);
        Assert.Equal(@"Photos\2024", year.RelativePath);
        Assert.Equal([@"Photos\2024\a.jpg", @"Photos\2024\x.jpg"], year.Files.Select(f => f.RelativePath)); // sorted
    }

    [Fact]
    public void Folder_names_are_case_insensitive()
    {
        var root = FileTreeNode.Build([F(@"Photos\a.jpg"), F(@"photos\b.jpg")]);
        var folder = Assert.Single(root.Folders);
        Assert.Equal(2, folder.Files.Count);
    }

    [Fact]
    public void Empty_input_gives_empty_root()
    {
        var root = FileTreeNode.Build([]);
        Assert.Empty(root.Folders);
        Assert.Empty(root.AllFiles);
    }
}
