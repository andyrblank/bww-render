using System.Text;

namespace BwwRender.Tests;

/// <summary>The folder comparison behind the golden snapshot compare.</summary>
public sealed class SheetSnapshotComparerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bww-snapshot-compare-" + Guid.NewGuid().ToString("N"));

    private string Put(string side, string relative, string text) => Put(side, relative, Encoding.UTF8.GetBytes(text));

    private string Put(string side, string relative, byte[] bytes)
    {
        var path = Path.Combine(_root, side, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private IReadOnlyList<string> Compare() => SheetSnapshotComparer.Compare(Path.Combine(_root, "a"), Path.Combine(_root, "b"));

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    [Fact]
    public void Identical_folders_have_no_differences()
    {
        Put("a", "t/a.mei", "x"); Put("b", "t/a.mei", "x");
        Assert.Empty(Compare());
    }

    [Fact]
    public void Svgs_that_differ_only_in_random_ids_are_equal()
    {
        Put("a", "t/d-1.svg", "<svg id=\"abc1234\"><use href=\"#abc1234\"/></svg>");
        Put("b", "t/d-1.svg", "<svg id=\"zzz9999\"><use href=\"#zzz9999\"/></svg>");
        Assert.Empty(Compare());
    }

    [Fact]
    public void A_changed_file_is_listed_by_its_relative_path()
    {
        Put("a", "t/a.mei", "x"); Put("b", "t/a.mei", "y");
        Assert.Equal(["t/a.mei: differs"], Compare());
    }

    [Fact]
    public void A_file_on_one_side_only_is_listed_for_that_side()
    {
        Put("a", "t/only-a.mei", "x"); Put("b", "t/only-b.mei", "x");
        Assert.Equal(["t/only-a.mei: only in A", "t/only-b.mei: only in B"], Compare());
    }

    [Fact]
    public void Pdfs_differing_only_in_dates_are_equal_but_other_bytes_are_not()
    {
        Put("a", "t/l.pdf", "%PDF /CreationDate (D:2026) body"); Put("b", "t/l.pdf", "%PDF /CreationDate (D:2027) body");
        Put("a", "t/p.pdf", "%PDF body1"); Put("b", "t/p.pdf", "%PDF body2");
        Assert.Equal(["t/p.pdf: differs"], Compare());
    }
}
