using System.Text.RegularExpressions;
using BwwRender.Cli;
using BwwRender.Engraving;

namespace BwwRender.Tests;

/// <summary><c>bww-render coverage</c>: does every token the parser keeps put ink on the page?</summary>
public sealed class CoverageCommandTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bww-render-coverage-" + Guid.NewGuid().ToString("N"));

    public CoverageCommandTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private static async Task<(int Exit, string Out, string Err)> Run(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = await CliApp.RunAsync(args, output, error);
        return (exit, output.ToString(), error.ToString());
    }

    private static string[] VerovioOptions =>
        ["--verovio-data", NativeTestEnvironment.Options!.ResourcePath, "--verovio-library", NativeTestEnvironment.Options.LibraryPath!];

    /// <summary>The "Not drawn" cell of every class row of the report's table.</summary>
    private static Dictionary<string, int> NotDrawn(string report) =>
        Regex.Matches(report, @"^\| ([^|]+?)(?: \(at least\))? \| (\d+) \| (\d+) \| (\d+) \|", RegexOptions.Multiline)
            .ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[4].Value));

    [Theory]
    [InlineData("coverage")]
    [InlineData("coverage", "--catalog")]
    [InlineData("coverage", "--catalog", "does-not-exist-folder")]
    public async Task Coverage_needs_a_catalog_folder(params string[] args)
    {
        var (exit, _, err) = await Run(args);

        Assert.Equal(CliApp.Usage, exit);
        Assert.StartsWith("error: ", err);
        Assert.DoesNotContain("Unknown command", err);
    }

    /// <summary>An engraver that draws nothing, or fails.</summary>
    private sealed class BlankEngraver(bool fail = false) : IEngraver
    {
        public Task<EngraveResult> EngraveAsync(string mei, IReadOnlyList<EngraveLayout> layouts, CancellationToken ct = default) =>
            fail
                ? throw new EngravingException("Verovio could not load it.\nsecond line")
                : Task.FromResult(new EngraveResult(layouts.ToDictionary(l => l.Name, _ => (IReadOnlyList<string>)["<svg xmlns=\"http://www.w3.org/2000/svg\"/>"]), ""));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tokens_that_are_not_drawn_are_counted_listed_and_fail_the_run(bool engraverFails)
    {
        var report = Path.Combine(_dir, "missing.md");
        var options = CoverageCommand.Parse(["--catalog", TestPaths.Fixture("spec"), "--out", report, "--workers", "2"]);

        var exit = await CoverageCommand.RunAsync(options, new BlankEngraver(engraverFails), TextWriter.Null, TextWriter.Null);

        Assert.Equal(CliApp.Failure, exit);
        var md = File.ReadAllText(report);
        var notDrawn = NotDrawn(md);
        Assert.True(notDrawn["melody note"] > 0);
        Assert.True(notDrawn["letter"] > 0);
        Assert.True(notDrawn["title"] > 0);
        Assert.Matches(@"\| melody note \| \d+ \| 3 \| \d+ \| 3 \|[^|]*\| [^|]*\(0 of \d+\)", md); // examples name the file and the counts
        if (engraverFails) Assert.Contains("Verovio could not load the MEI: Verovio could not load it.", md.Replace("`", ""));
    }

    [NativeFact]
    public async Task The_fixtures_put_every_token_on_the_page_and_the_report_says_so()
    {
        var report = Path.Combine(_dir, "COVERAGE.md");

        var (exit, text, err) = await Run(["coverage", "--catalog", TestPaths.Fixture("spec"), "--out", report, .. VerovioOptions]);

        Assert.True(exit == CliApp.Success, err + text);
        var md = File.ReadAllText(report);
        Assert.StartsWith("# Engraver coverage\n", md);
        Assert.Contains("| Class | Tokens | Files | Not drawn | Files with misses | Drawn more than expected | Examples |", md);
        var notDrawn = NotDrawn(md);
        Assert.Equal(17, notDrawn.Count);
        Assert.All(notDrawn, kv => Assert.True(kv.Value == 0, $"{kv.Key}: {kv.Value} not drawn"));
        Assert.Matches(@"\| melody note \| (?!0 )\d+ \| 3 \| 0 \|", md); // the three spec tunes are all in the melody row
        Assert.Contains("Files: 3; engraved: 3;", md);
        Assert.Contains("melody note", text); // the table is also printed
    }

    [NativeFact]
    public async Task The_crosscheck_and_piobaireachd_fixtures_are_fully_drawn_too()
    {
        var report = Path.Combine(_dir, "cross.md");

        var (exit, text, err) = await Run(["coverage", "--catalog", TestPaths.Fixture("crosscheck"), "--out", report, .. VerovioOptions]);

        Assert.True(exit == CliApp.Success, err + text);
        Assert.All(NotDrawn(File.ReadAllText(report)), kv => Assert.True(kv.Value == 0, $"{kv.Key}: {kv.Value} not drawn"));
    }

    [NativeFact]
    public async Task A_file_with_no_music_is_skipped_and_listed()
    {
        var catalog = Path.Combine(_dir, "cat");
        Directory.CreateDirectory(catalog);
        File.WriteAllText(Path.Combine(catalog, "empty.bww"), "Bagpipe Reader:1.0\n");
        File.Copy(TestPaths.Fixture("spec", "march-2-4.bww"), Path.Combine(catalog, "march.bww"));
        var report = Path.Combine(_dir, "skip.md");

        var (exit, _, err) = await Run(["coverage", "--catalog", catalog, "--out", report, .. VerovioOptions]);

        Assert.True(exit == CliApp.Success, err);
        var md = File.ReadAllText(report);
        Assert.Contains("Files: 2; engraved: 1;", md);
        Assert.Contains("skipped: 1", md);
        Assert.Contains("- empty.bww (", md);
    }

    [NativeFact]
    public async Task A_title_wrapped_over_two_lines_counts_as_drawn()
    {
        var catalog = Path.Combine(_dir, "wrapped");
        Directory.CreateDirectory(catalog);
        File.WriteAllText(Path.Combine(catalog, "wrapped.bww"),
            "\"Hard Times\nCome Again\",(T,C,0,0,Times New Roman,20,700,0,0,18,0,0,0)\n& 4_4 C_4 D_4 E_4 F_4 !t\n");
        var report = Path.Combine(_dir, "wrapped.md");

        var (exit, text, err) = await Run(["coverage", "--catalog", catalog, "--out", report, .. VerovioOptions]);

        Assert.True(exit == CliApp.Success, err + text);
        Assert.Matches(@"\| title \| 1 \| 1 \| 0 \|", File.ReadAllText(report));
    }

    [CatalogFact]
    public async Task A_sample_of_real_catalog_files_is_fully_drawn()
    {
        if (!NativeTestEnvironment.Available)
        {
            Assert.Fail("native Verovio is needed for this test: " + NativeTestEnvironment.MissingReason);
        }

        var sample = Path.Combine(_dir, "sample");
        Directory.CreateDirectory(sample);
        foreach (var name in new[] { "La_Cucaracha", "Justin's_Spin_Top", "Queen_of_My_Heart", "Dalnahassaig", "Twilights_Misty_Forests", "Lavenders_Blue" })
        {
            File.Copy(Catalog.FilePath(name + ".bww"), Path.Combine(sample, name + ".bww"));
        }

        var report = Path.Combine(_dir, "sample.md");

        var (exit, text, err) = await Run(["coverage", "--catalog", sample, "--out", report, .. VerovioOptions]);

        Assert.True(exit == CliApp.Success, err + text);
        Assert.All(NotDrawn(File.ReadAllText(report)), kv => Assert.True(kv.Value == 0, $"{kv.Key}: {kv.Value} not drawn"));
    }
}
