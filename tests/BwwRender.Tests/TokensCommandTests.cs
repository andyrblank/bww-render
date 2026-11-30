using System.Text;
using System.Text.Json;
using BwwRender.Cli;

namespace BwwRender.Tests;

/// <summary><c>bww-render tokens</c> writes <c>docs/bww-tokens.json</c>, byte for byte.</summary>
public sealed class TokensCommandTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bww-render-tokens-" + Guid.NewGuid().ToString("N"));

    public TokensCommandTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private static string Committed => Path.Combine(TestPaths.RepoRoot, "docs", "bww-tokens.json");

    private static async Task<(int Exit, string Out, string Err)> Run(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = await CliApp.RunAsync(args, output, error);
        return (exit, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task Without_a_catalog_the_committed_file_is_reproduced_byte_for_byte()
    {
        var target = Path.Combine(_dir, "tokens.json");
        File.Copy(Committed, target); // the corpus counts are read from the file that is overwritten

        var (exit, text, err) = await Run("tokens", "--out", target);

        Assert.True(exit == CliApp.Success, err);
        Assert.Contains("embellishments", text);
        Assert.Equal(File.ReadAllBytes(Committed), File.ReadAllBytes(target));
    }

    [Fact]
    public async Task Without_a_catalog_or_an_old_file_every_count_is_zero_and_the_rest_is_the_same()
    {
        var target = Path.Combine(_dir, "fresh.json");

        var (exit, _, err) = await Run("tokens", "--out", target);

        Assert.True(exit == CliApp.Success, err);
        using var fresh = JsonDocument.Parse(File.ReadAllBytes(target));
        using var committed = JsonDocument.Parse(File.ReadAllBytes(Committed));
        var counts = fresh.RootElement.GetProperty("embellishments").EnumerateArray().Select(e => e.GetProperty("corpusUses").GetInt32());
        Assert.All(counts, c => Assert.Equal(0, c));
        Assert.Equal(committed.RootElement.GetProperty("embellishments").GetArrayLength(), fresh.RootElement.GetProperty("embellishments").GetArrayLength());
        Assert.Equal(committed.RootElement.GetProperty("groups").ToString(), fresh.RootElement.GetProperty("groups").ToString());
    }

    [Fact]
    public async Task A_catalog_is_counted_by_embellishment_name_outside_quoted_text_and_binary_files_are_skipped()
    {
        var catalog = Path.Combine(_dir, "catalog");
        Directory.CreateDirectory(Path.Combine(catalog, "sub"));
        File.WriteAllText(Path.Combine(catalog, "a.bww"), "\"gg in a title\",(T,L,0,0,Times New Roman,14,700,0,0,18,0,0,0)\n& 4_4 gg C_4 gg D_4 thrd E_4 F_4 !t\n");
        File.WriteAllText(Path.Combine(catalog, "sub", "B.BWW"), "& 4_4 gg C_4 D_4 E_4 F_4 !t\n");
        File.WriteAllText(Path.Combine(catalog, "notes.txt"), "gg gg gg");
        File.WriteAllBytes(Path.Combine(catalog, "bin.bww"), Encoding.ASCII.GetBytes("gg \0 gg"));
        var target = Path.Combine(_dir, "counted.json");

        var (exit, _, err) = await Run("tokens", "--catalog", catalog, "--out", target);

        Assert.True(exit == CliApp.Success, err);
        using var doc = JsonDocument.Parse(File.ReadAllBytes(target));
        var uses = doc.RootElement.GetProperty("embellishments").EnumerateArray()
            .ToDictionary(e => e.GetProperty("name").GetString()!, e => e.GetProperty("corpusUses").GetInt32());
        Assert.Equal(3, uses["gg"]);
        Assert.Equal(1, uses["thrd"]);
        Assert.Equal(0, uses["dbhg"]);
    }

    [Fact]
    public async Task A_catalog_that_is_not_a_folder_is_a_usage_error()
    {
        var (exit, _, err) = await Run("tokens", "--catalog", Path.Combine(_dir, "nope"), "--out", Path.Combine(_dir, "x.json"));

        Assert.Equal(CliApp.Usage, exit);
        Assert.Contains("is not a folder", err);
        Assert.False(File.Exists(Path.Combine(_dir, "x.json")));
    }

    [CatalogFact]
    public async Task Over_the_catalog_both_committed_files_are_reproduced_byte_for_byte()
    {
        var target = Path.Combine(_dir, "catalog.json");

        var (exit, _, err) = await Run("tokens", "--catalog", Catalog.Dir!, "--out", target);

        Assert.True(exit == CliApp.Success, err);
        var made = File.ReadAllBytes(target);
        Assert.Equal(File.ReadAllBytes(Committed), made);
        var spec = Path.GetFullPath(Path.Combine(TestPaths.RepoRoot, "..", "bww-spec", "bww-tokens.json"));
        if (File.Exists(spec)) Assert.Equal(File.ReadAllBytes(spec), made); // the published copy, when the spec repository is next door
    }
}
