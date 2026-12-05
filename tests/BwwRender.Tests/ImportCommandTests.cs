using BwwRender.Cli;

namespace BwwRender.Tests;

public sealed class ImportCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bww-render-import-" + Guid.NewGuid().ToString("N"));

    public ImportCommandTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Imports_each_part_into_a_distinct_file_in_score_order()
    {
        var input = PutScore();
        var target = Path.Combine(_root, "out");

        var (exit, output, error) = await Run("import", input, "-o", target);

        Assert.True(exit == CliApp.Success, error);
        Assert.Contains("Harmony/1", output);
        var files = Directory.GetFiles(target).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["Test-score-part-01.bww", "Test-score-part-02.bww"], files.Select(Path.GetFileName));
        Assert.Equal(
            new[] { new[] { "LG", "LA", "B", "C" }, new[] { "D", "E", "F", "HG" } },
            files.Select(file => BwwParser.Parse(File.ReadAllText(file)).Tune.Notes.Select(n => n.Pitch).ToArray()).ToArray());
    }

    [Fact]
    public async Task An_occupied_output_path_leaves_the_existing_files_intact()
    {
        var input = PutScore();
        var target = Directory.CreateDirectory(Path.Combine(_root, "out")).FullName;
        var existing = Path.Combine(target, "Test-score-part-02.bww");
        File.WriteAllText(existing, "already present");

        var (exit, _, error) = await Run("import", input, "-o", target);

        Assert.Equal(CliApp.Failure, exit);
        Assert.Contains("already exists", error);
        Assert.Single(Directory.GetFiles(target));
        Assert.Equal("already present", File.ReadAllText(existing));
    }

    [Fact]
    public async Task Saved_html_fails_without_creating_the_output_directory()
    {
        var input = Path.Combine(_root, "missing.cepx");
        File.WriteAllText(input, "<html><title>404</title></html>");
        var target = Path.Combine(_root, "out");

        var (exit, _, error) = await Run("import", input, "-o", target);

        Assert.Equal(CliApp.Failure, exit);
        Assert.Contains("missing.cepx", error);
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task Bar_findings_are_reported_without_discarding_the_draft()
    {
        var score = BwwParser.Parse("& 4_4 LG_4 LA_4 B_4 C_4 ! D_4 E_4 ! D_4 E_4 F_4 HG_4 !t").Tune;
        var input = Path.Combine(_root, "Review.musicxml");
        File.WriteAllText(input, MusicXmlWriter.Write(score));
        var target = Path.Combine(_root, "out");

        var (exit, _, error) = await Run("import", input, "-o", target);

        Assert.Equal(CliApp.Success, exit);
        Assert.Contains("warning:", error);
        Assert.Contains("bar 2", error);
        Assert.Single(Directory.GetFiles(target));
    }

    [Fact]
    public async Task An_output_directory_is_required()
    {
        var (exit, _, error) = await Run("import", PutScore());

        Assert.Equal(CliApp.Usage, exit);
        Assert.Contains("-o", error);
    }

    private string PutScore()
    {
        var melody = BwwParser.Parse("& 4_4 LG_4 LA_4 B_4 C_4 !t").Tune;
        var harmony = BwwParser.Parse("& 4_4 D_4 E_4 F_4 HG_4 !t").Tune;
        var path = Path.Combine(_root, "Test score.musicxml");
        File.WriteAllText(path, MusicXmlWriter.WriteScore([new("Harmony/1", [melody]), new("Harmony/1", [harmony])]));
        return path;
    }

    private static async Task<(int Exit, string Output, string Error)> Run(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = await CliApp.RunAsync(args, output, error);
        return (exit, output.ToString(), error.ToString());
    }
}
