namespace BwwRender.Tests;

/// <summary>Compares two snapshot folders file by file after <see cref="SheetSnapshotNormalizer"/>. Each difference is one line.</summary>
internal static class SheetSnapshotComparer
{
    public static IReadOnlyList<string> Compare(string a, string b)
    {
        var left = Files(a);
        var right = Files(b);
        var differences = new List<string>();
        foreach (var relative in left.Keys.Union(right.Keys).Order(StringComparer.Ordinal))
        {
            if (!right.ContainsKey(relative)) differences.Add($"{relative}: only in A");
            else if (!left.ContainsKey(relative)) differences.Add($"{relative}: only in B");
            else if (!Normalised(left[relative]).AsSpan().SequenceEqual(Normalised(right[relative]))) differences.Add($"{relative}: differs");
        }

        return differences;
    }

    private static Dictionary<string, string> Files(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/'), f => f, StringComparer.Ordinal);

    private static byte[] Normalised(string file)
    {
        var bytes = File.ReadAllBytes(file);
        return Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".svg" => System.Text.Encoding.UTF8.GetBytes(SheetSnapshotNormalizer.NormalizeSvg(System.Text.Encoding.UTF8.GetString(bytes))),
            ".pdf" => SheetSnapshotNormalizer.NormalizePdf(bytes),
            _ => bytes,
        };
    }
}

/// <summary>
/// Opt-in: does nothing unless <c>BWW_SNAPSHOT_A</c> and <c>BWW_SNAPSHOT_B</c> name two snapshot folders made by
/// <see cref="FixtureSnapshotTests"/>. Then it fails, listing every file that differs or exists on one side only.
/// </summary>
public class SheetSnapshotCompare
{
    [Fact]
    public void Two_snapshots_are_the_same_when_BWW_SNAPSHOT_A_and_BWW_SNAPSHOT_B_are_set()
    {
        var a = Environment.GetEnvironmentVariable("BWW_SNAPSHOT_A");
        var b = Environment.GetEnvironmentVariable("BWW_SNAPSHOT_B");
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return; // opt-in

        Assert.True(Directory.Exists(a), $"BWW_SNAPSHOT_A is not a folder: {a}");
        Assert.True(Directory.Exists(b), $"BWW_SNAPSHOT_B is not a folder: {b}");
        var differences = SheetSnapshotComparer.Compare(a, b);
        Assert.True(differences.Count == 0, $"{differences.Count} file(s) differ between the snapshots:\n" + string.Join('\n', differences));
    }
}
