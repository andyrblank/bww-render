using System.Text.Json;
using BwwRender.Cli;
using BwwRender.Engraving;

namespace BwwRender.Tests;

public sealed class CliTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bww-render-cli-" + Guid.NewGuid().ToString("N"));

    public CliTests() => Directory.CreateDirectory(Path.Combine(_dir, "A"));

    public void Dispose() => Directory.Delete(_dir, true);

    private string Put(string rel, string text)
    {
        var path = Path.Combine(_dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private const string Clean = "\"Clean Tune\",(T,L,0,0,Times New Roman,14,700,0,0,18,0,0,0)\n& 4_4 C_4 D_4 E_4 F_4 !t\n";

    private static async Task<(int Exit, string Out, string Err)> Run(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = await CliApp.RunAsync(args, output, error);
        return (exit, output.ToString(), error.ToString());
    }

    /// <summary>Returns one page per layout and records what it was asked for.</summary>
    private sealed class FakeEngraver : IEngraver
    {
        public List<(string Mei, IReadOnlyList<EngraveLayout> Layouts)> Calls { get; } = [];

        public Task<EngraveResult> EngraveAsync(string mei, IReadOnlyList<EngraveLayout> layouts, CancellationToken ct = default)
        {
            Calls.Add((mei, layouts));
            var pages = layouts.ToDictionary(l => l.Name, l => (IReadOnlyList<string>)[Svg(l.Name)]);
            return Task.FromResult(new EngraveResult(pages, ""));
        }

        public static string Svg(string name) =>
            $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 2100 2970"><rect x="100" y="100" width="1900" height="300"/><text x="200" y="600">{name}</text></svg>""";
    }

    // check

    [Fact]
    public async Task Check_writes_a_row_per_file_and_a_summary_and_fails_when_any_file_has_problems()
    {
        Put("A/Clean.bww", Clean);
        Put("A/Copy.bww", Clean); // byte-identical
        Put("A/Odd.bww", "& 4_4 C_4 D_4 E_4 F_4 zzz !t\n");
        Put("A/Short.bww", "& 4_4 C_4 D_4 ! C_4 D_4 E_4 F_4 !t\n"); // bar 1 is a pickup, so this one is clean
        Put("A/Bars.bww", "& 4_4 C_4 D_4 E_4 F_4 ! C_4 D_4 ! C_4 D_4 E_4 F_4 !t\n");
        Put("A/Empty.bww", "Bagpipe Reader:1.0\n");
        File.WriteAllBytes(Path.Combine(_dir, "A", "Bin.bww"), [1, 0, 2, 0]);
        var tsv = Path.Combine(_dir, "report.tsv");

        var (exit, text, _) = await Run("check", _dir, "--tsv", tsv);

        Assert.Equal(CliApp.Failure, exit);
        var rows = File.ReadAllLines(tsv);
        Assert.Equal(CheckCommand.TsvHeader, rows[0]);
        Assert.Equal(7, rows.Length - 1);
        Assert.Contains(rows, r => r.StartsWith("A/Clean.bww\tClean Tune\t") && r.Contains("\t4/4\t1\t4\t0\t0\t"));
        Assert.Contains(rows, r => r.StartsWith("A/Odd.bww") && r.Contains("unknown token 'zzz'"));
        Assert.Contains("ok   A/Clean.bww: 1 bars, 4 notes, 4/4", text);
        Assert.Contains("FAIL A/Bars.bww", text);
        Assert.Contains("bar 2: 2 beats, expected 4", text);
        Assert.Contains("FAIL A/Bin.bww: not a text file", text);
        Assert.Contains("Files: 7", text);
        Assert.Contains("Clean: 3", text);
        Assert.Contains("Bar issues only: 1", text);
        Assert.Contains("Diagnostics: 1", text);
        Assert.Contains("No notes: 1", text);
        Assert.Contains("Unreadable: 1", text);
        Assert.Contains("Byte-identical duplicates: 1", text);
        Assert.Contains("unknown token 'zzz'", text);
    }

    [Fact]
    public async Task Check_passes_on_clean_files_including_uppercase_extensions()
    {
        Put("A/Upper.BWW", Clean);

        var (exit, text, _) = await Run("check", _dir);

        Assert.Equal(CliApp.Success, exit);
        Assert.Contains("ok   A/Upper.BWW", text);
    }

    [Fact]
    public async Task Check_passes_on_every_fixture()
    {
        foreach (var folder in TestPaths.FixtureFolders)
        {
            var (exit, text, _) = await Run("check", TestPaths.Fixture(folder));
            Assert.True(exit == CliApp.Success, text);
        }
    }

    [Fact]
    public async Task A_missing_path_is_a_usage_error()
    {
        var (exit, _, err) = await Run("check", Path.Combine(_dir, "nope"));

        Assert.Equal(CliApp.Usage, exit);
        Assert.Contains("is not a file or folder", err);
    }

    [Theory]
    [InlineData("frobnicate")]
    [InlineData("render")]
    [InlineData("render", "x.bww")]
    [InlineData("render", "x.bww", "-o", "out", "--format", "png")]
    [InlineData("render", "x.bww", "-o", "out", "--layout", "tabloid")]
    [InlineData("render", "x.bww", "-o", "out", "--timeout", "soon")]
    [InlineData("render", "x.bww", "-o", "out", "--verovio-data")]
    [InlineData("letters")]
    public async Task Bad_arguments_are_usage_errors(params string[] args)
    {
        var (exit, _, err) = await Run(args);

        Assert.Equal(CliApp.Usage, exit);
        Assert.StartsWith("error: ", err);
    }

    [Fact]
    public async Task Help_and_version_succeed()
    {
        Assert.Contains("bww-render render", (await Run("--help")).Out);
        var version = await Run("--version");
        Assert.Equal(CliApp.Success, version.Exit);
        Assert.Contains(EngraverVersion.Current, version.Out);
        Assert.Contains(EngraverVersion.Verovio, version.Out);
        Assert.Equal(CliApp.Usage, (await Run()).Exit);
    }

    // letters

    [Fact]
    public async Task Letters_prints_the_note_names_of_every_bar_with_throws_strikes_and_repeats()
    {
        var (exit, text, _) = await Run("letters", TestPaths.Fixture("bww", "auld-lang-syne.bww"));

        Assert.Equal(CliApp.Success, exit);
        var lines = text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Auld Lang Syne, Slow March, 4/4", lines[0]);
        Assert.Equal("Bar  1: E   (repeat from here)", lines[1]);
        Assert.Equal("Bar  5: F DT", lines[5]);
        Assert.Equal("Bar  8: A G DS E   (ending 1.)", lines[8]);
        Assert.Equal("Bar  9: A   (ending 1.; repeat back)", lines[9]);
        Assert.Equal(12, lines.Length);
    }

    [Fact]
    public void Letters_never_name_gracenotes_and_letter_tied_notes_again() =>
        Assert.Equal("4/4\nBar 1: HG D C C\n",LettersCommand.Format(BwwFixtures.Tune("& 4_4 dbhg HG_4 gg D_4 ^ts C_4 C_4 ^te !t")));

    // render

    [Fact]
    public async Task Render_writes_mei_and_timeline_without_an_engraver()
    {
        var input = TestPaths.Fixture("spec", "march-2-4.bww");
        var engraver = new FakeEngraver();
        var options = RenderCommand.Parse([input, "-o", _dir, "--format", "mei,timeline"]);

        var exit = await RenderCommand.RunAsync(options, engraver, TextWriter.Null, TextWriter.Null);

        Assert.Equal(CliApp.Success, exit);
        Assert.Empty(engraver.Calls);
        var tune = BwwParser.Parse(File.ReadAllText(input)).Tune;
        Assert.Equal(MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = true, Header = true }),
            File.ReadAllText(Path.Combine(_dir, "march-2-4.mei")));
        Assert.Equal(JsonSerializer.Serialize(Timeline.Build(tune), JsonSerializerOptions.Web),
            File.ReadAllText(Path.Combine(_dir, "march-2-4.timeline.json")));
    }

    [Theory]
    [InlineData("desktop", true, MusicLayouts.Desktop)]
    [InlineData("phone", false, MusicLayouts.Phone)]
    [InlineData("a4", true, MusicLayouts.Print)]
    public async Task Render_engraves_the_chosen_layout_with_the_matching_mei(string layout, bool breaks, string layoutName)
    {
        var input = TestPaths.Fixture("bww", "auld-lang-syne.bww");
        var engraver = new FakeEngraver();
        var options = RenderCommand.Parse([input, "-o", _dir, "--format", "svg", "--layout", layout, "--no-letters"]);

        Assert.Equal(CliApp.Success, await RenderCommand.RunAsync(options, engraver, TextWriter.Null, TextWriter.Null));

        var call = Assert.Single(engraver.Calls);
        var tune = BwwFixtures.Load("auld-lang-syne");
        Assert.Equal(MeiWriter.Write(tune, new MeiOptions { Letters = false, EncodedBreaks = breaks, Header = true }), call.Mei);
        Assert.Equal(layoutName, Assert.Single(call.Layouts).Name);
        Assert.Equal(FakeEngraver.Svg(layoutName), File.ReadAllText(Path.Combine(_dir, "auld-lang-syne.svg")));
    }

    [Fact]
    public async Task Render_makes_the_pdf_from_an_a4_print_layout_with_letters_and_the_key_line()
    {
        var engraver = new FakeEngraver();
        var options = RenderCommand.Parse([TestPaths.Fixture("bww", "amazing-grace.bww"), "-o", _dir]);

        Assert.Equal(CliApp.Success, await RenderCommand.RunAsync(options, engraver, TextWriter.Null, TextWriter.Null));

        var call = Assert.Single(engraver.Calls);
        Assert.Equal([MusicLayouts.Desktop, "pdf"], call.Layouts.Select(l => l.Name));
        var print = call.Layouts[1];
        Assert.Equal(2100, print.Options["pageWidth"]);
        Assert.Contains(">A</rend>", print.Mei);
        Assert.True(File.Exists(Path.Combine(_dir, "amazing-grace.svg")));
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(File.ReadAllBytes(Path.Combine(_dir, "amazing-grace.pdf")));
        var page = pdf.GetPage(1);
        Assert.Equal(595, page.Width, 0);
        Assert.Contains("strike", string.Join(" ", page.GetWords().Select(w => w.Text)));
    }

    [Fact]
    public async Task Render_with_the_letter_layout_makes_us_letter_pdf_pages_from_one_engraving()
    {
        var engraver = new FakeEngraver();
        var options = RenderCommand.Parse([TestPaths.Fixture("bww", "amazing-grace.bww"), "-o", _dir, "--layout", "letter"]);

        Assert.Equal(CliApp.Success, await RenderCommand.RunAsync(options, engraver, TextWriter.Null, TextWriter.Null));

        var layout = Assert.Single(Assert.Single(engraver.Calls).Layouts);
        Assert.Equal(2159, layout.Options["pageWidth"]);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(File.ReadAllBytes(Path.Combine(_dir, "amazing-grace.pdf")));
        Assert.Equal(612, pdf.GetPage(1).Width, 0);
        Assert.Equal(792, pdf.GetPage(1).Height, 0);
    }

    [Fact]
    public async Task Render_keeps_subfolders_reports_problems_and_carries_on()
    {
        Put("A/one.bww", Clean);
        Put("B/two.bww", Clean.Replace("C_4", "C_4 zzz", StringComparison.Ordinal));
        File.WriteAllBytes(Path.Combine(_dir, "A", "bad.bww"), [1, 0, 2, 0]);
        var output = Path.Combine(_dir, "out");
        var (stdout, stderr) = (new StringWriter(), new StringWriter());

        var exit = await RenderCommand.RunAsync(RenderCommand.Parse([_dir, "-o", output, "--format", "mei"]), new FakeEngraver(), stdout, stderr);

        Assert.Equal(CliApp.Failure, exit);
        Assert.True(File.Exists(Path.Combine(output, "A", "one.mei")));
        Assert.True(File.Exists(Path.Combine(output, "B", "two.mei")));
        Assert.Contains("A/bad.bww: error: not a text file", stderr.ToString());
        Assert.Contains("B/two.bww(2,", stderr.ToString());
        Assert.Contains("warning: ", stderr.ToString());
        Assert.Contains("Rendered 2 of 3 files.", stdout.ToString());
    }
}
