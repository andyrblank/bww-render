namespace BwwRender.Tests;

/// <summary>Where the repository and the test fixtures are.</summary>
internal static class TestPaths
{
    private static readonly Lazy<string> Root = new(() =>
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BwwRender.slnx"))) return dir.FullName;
        }

        throw new InvalidOperationException("BwwRender.slnx not found above the test output folder.");
    });

    public static string RepoRoot => Root.Value;

    /// <summary>The fixture folders that hold .bww files.</summary>
    public static readonly string[] FixtureFolders = ["bww", "spec", "crosscheck"];

    /// <summary>A file under <c>tests/BwwRender.Tests/Fixtures</c> (copied next to the test assembly).</summary>
    public static string Fixture(params string[] parts) => Path.Combine([AppContext.BaseDirectory, "Fixtures", .. parts]);

    /// <summary>Every <c>.bww</c> in a fixture folder, sorted by file name.</summary>
    public static IReadOnlyList<string> FixtureFiles(string folder) =>
        Directory.EnumerateFiles(Fixture(folder), "*.bww").Order(StringComparer.Ordinal).ToList();
}

/// <summary>
/// The intertechnics catalog (bagpipetunes.intertechnics.com) is not in this repository. Tests that need real catalog
/// files run only when <c>BWW_CATALOG_DIR</c> names a folder that holds it; they find files by name anywhere under it.
/// </summary>
internal static class Catalog
{
    public const string Variable = "BWW_CATALOG_DIR";
    public const string MissingReason = "Set BWW_CATALOG_DIR to a folder with the intertechnics catalog to run this test.";

    private static readonly Lazy<Dictionary<string, string>> Index = new(() =>
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Dir is null) return index;
        foreach (var path in Directory.EnumerateFiles(Dir, "*.bww", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            index.TryAdd(Path.GetFileName(path), path);
        }

        return index;
    });

    public static string? Dir
    {
        get
        {
            var value = Environment.GetEnvironmentVariable(Variable);
            return string.IsNullOrWhiteSpace(value) || !Directory.Exists(value) ? null : value;
        }
    }

    public static bool Available => Dir is not null;

    public static IEnumerable<string> AllFiles => Index.Value.Values.Order(StringComparer.Ordinal);

    /// <summary>The path of a catalog file by its name, such as <c>Balmoral.bww</c>.</summary>
    public static string FilePath(string fileName) =>
        Index.Value.TryGetValue(fileName, out var path) ? path : throw new FileNotFoundException($"{fileName} is not under {Variable}.");

    /// <summary>The text of a catalog file, read the way the CLI reads files (UTF-8, else Windows-1252).</summary>
    public static string Text(string fileName) => BwwText.Decode(File.ReadAllBytes(FilePath(fileName)), out _)
        ?? throw new InvalidDataException($"{fileName} is not a text file.");
}

/// <summary>A fact that runs only when <c>BWW_CATALOG_DIR</c> is set.</summary>
internal sealed class CatalogFactAttribute : FactAttribute
{
    public CatalogFactAttribute()
    {
        if (!Catalog.Available) Skip = Catalog.MissingReason;
    }
}

/// <summary>A theory that runs only when <c>BWW_CATALOG_DIR</c> is set.</summary>
internal sealed class CatalogTheoryAttribute : TheoryAttribute
{
    public CatalogTheoryAttribute()
    {
        if (!Catalog.Available) Skip = Catalog.MissingReason;
    }
}
