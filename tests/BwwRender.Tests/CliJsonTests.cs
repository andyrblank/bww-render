using System.Text.Json;
using BwwRender.Cli;

namespace BwwRender.Tests;

/// <summary><c>check --json</c> and <c>letters --json</c>: one JSON document on stdout, for programs (the omr pipeline).</summary>
public sealed class CliJsonTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bww-render-json-" + Guid.NewGuid().ToString("N"));

    public CliJsonTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private string Put(string rel, string text)
    {
        var path = Path.Combine(_dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static async Task<(int Exit, string Out, string Err)> Run(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = await CliApp.RunAsync(args, output, error);
        return (exit, output.ToString(), error.ToString());
    }

    /// <summary>Runs a command and parses the whole of stdout as one JSON document.</summary>
    private static async Task<(int Exit, JsonElement Json, string Raw)> RunJson(params string[] args)
    {
        var (exit, raw, err) = await Run(args);
        Assert.True(raw.Length > 0, "no output; stderr: " + err);
        return (exit, JsonDocument.Parse(raw).RootElement.Clone(), raw);
    }

    private static string[] Strings(JsonElement array) => array.EnumerateArray().Select(x => x.GetString()!).ToArray();

    [Fact]
    public async Task Check_json_describes_a_clean_file()
    {
        var path = Put("clean.bww", "\"Clean Tune\",(T,L,0,0,Times New Roman,14,700,0,0,18,0,0,0)\n& 4_4 C_4 D_4 E_4 F_4 !t\n");

        var (exit, json, raw) = await RunJson("check", path, "--json");

        Assert.Equal(CliApp.Success, exit);
        Assert.Equal(1, json.GetProperty("version").GetInt32());
        var file = Assert.Single(json.GetProperty("files").EnumerateArray());
        Assert.Equal("clean.bww", file.GetProperty("file").GetString());
        Assert.Equal("Clean Tune", file.GetProperty("title").GetString());
        Assert.Equal(["4/4"], Strings(file.GetProperty("meters")));
        Assert.Equal(1, file.GetProperty("barCount").GetInt32());
        Assert.Equal(4, file.GetProperty("noteCount").GetInt32());
        Assert.True(file.GetProperty("clean").GetBoolean());
        Assert.Equal(JsonValueKind.Null, file.GetProperty("error").ValueKind);
        Assert.Equal(0, file.GetProperty("diagnostics").GetArrayLength());
        Assert.Equal(0, file.GetProperty("barIssues").GetArrayLength());
        Assert.DoesNotContain("ok  ", raw); // none of the text output
        Assert.DoesNotContain('\r', raw); // LF on every platform
    }

    [Fact]
    public async Task Check_json_gives_line_and_column_of_diagnostics_and_the_bar_issues_and_exits_1()
    {
        Put("A/Odd.bww", "& 4_4 C_4 D_4 E_4 F_4 !\n C_4 zzz D_4 !t\n");
        Put("A/Bars.bww", "& 4_4 C_4 D_4 E_4 F_4 ! C_4 D_4 ! C_4 D_4 E_4 F_4 !t\n");
        File.WriteAllBytes(Path.Combine(_dir, "A", "Bin.bww"), [1, 0, 2, 0]);

        var (exit, json, _) = await RunJson("check", _dir, "--json");

        Assert.Equal(CliApp.Failure, exit);
        var files = json.GetProperty("files").EnumerateArray().ToDictionary(f => f.GetProperty("file").GetString()!);
        Assert.Equal(["A/Bars.bww", "A/Bin.bww", "A/Odd.bww"], files.Keys.Order(StringComparer.Ordinal));

        var diagnostic = Assert.Single(files["A/Odd.bww"].GetProperty("diagnostics").EnumerateArray());
        Assert.Equal(2, diagnostic.GetProperty("line").GetInt32());
        Assert.Equal(6, diagnostic.GetProperty("column").GetInt32());
        Assert.Contains("zzz", diagnostic.GetProperty("message").GetString());
        Assert.False(files["A/Odd.bww"].GetProperty("clean").GetBoolean());

        var issue = Assert.Single(files["A/Bars.bww"].GetProperty("barIssues").EnumerateArray());
        Assert.Equal(2, issue.GetProperty("bar").GetInt32());
        Assert.Equal(2, issue.GetProperty("beats").GetDouble());
        Assert.Equal(4, issue.GetProperty("expected").GetDouble());
        Assert.Equal("bar 2: 2 beats, expected 4", issue.GetProperty("message").GetString());

        Assert.Equal("not a text file", files["A/Bin.bww"].GetProperty("error").GetString());
        Assert.False(files["A/Bin.bww"].GetProperty("clean").GetBoolean());
    }

    [Fact]
    public async Task Letters_json_gives_the_letters_per_staff_and_bar_with_DT_DS_repeats_and_endings()
    {
        var (exit, json, _) = await RunJson("letters", TestPaths.Fixture("bww", "auld-lang-syne.bww"), "--json");

        Assert.Equal(CliApp.Success, exit);
        Assert.Equal(1, json.GetProperty("version").GetInt32());
        Assert.Equal("auld-lang-syne.bww", json.GetProperty("file").GetString());
        Assert.Equal("Auld Lang Syne", json.GetProperty("title").GetString());
        Assert.Equal("Slow March", json.GetProperty("type").GetString());
        Assert.Equal(["4/4"], Strings(json.GetProperty("meters")));
        Assert.Equal(0, json.GetProperty("diagnostics").GetArrayLength());

        var staves = json.GetProperty("staves").EnumerateArray().ToList();
        Assert.True(staves.Count >= 2);
        Assert.Equal(Enumerable.Range(1, staves.Count), staves.Select(s => s.GetProperty("staff").GetInt32()));
        var bars = staves.SelectMany(s => s.GetProperty("bars").EnumerateArray()).ToList();
        Assert.Equal(Enumerable.Range(1, 11), bars.Select(b => b.GetProperty("bar").GetInt32()));
        Assert.Equal(["E"], Strings(bars[0].GetProperty("letters")));
        Assert.True(bars[0].GetProperty("repeatStart").GetBoolean());
        Assert.Equal(JsonValueKind.Null, bars[0].GetProperty("ending").ValueKind);
        Assert.Equal(["F", "DT"], Strings(bars[4].GetProperty("letters")));
        Assert.Equal(["A", "G", "DS", "E"], Strings(bars[7].GetProperty("letters")));
        Assert.Equal("1.", bars[7].GetProperty("ending").GetString());
        Assert.True(bars[8].GetProperty("repeatEnd").GetBoolean());
    }

    [Fact]
    public async Task Letters_json_keeps_the_diagnostics_and_never_letters_rests_or_gracenotes()
    {
        var path = Put("odd.bww", "& 4_4 gg C_4 zzz REST_4 D_4 E_4 !t\n");

        var (exit, json, _) = await RunJson("letters", path, "--json");

        Assert.Equal(CliApp.Success, exit);
        var diagnostic = Assert.Single(json.GetProperty("diagnostics").EnumerateArray());
        Assert.Equal(1, diagnostic.GetProperty("line").GetInt32());
        Assert.Equal(1, json.GetProperty("staves").GetArrayLength());
        var bar = json.GetProperty("staves")[0].GetProperty("bars")[0];
        Assert.Equal(["C", "D", "E"], Strings(bar.GetProperty("letters")));
    }

    [Fact]
    public async Task Json_is_a_flag_of_check_and_letters_only_and_the_default_output_stays_text()
    {
        var (exit, _, err) = await Run("render", "x.bww", "-o", "out", "--json");
        Assert.Equal(CliApp.Usage, exit);
        Assert.Contains("Unknown option '--json'", err);

        var (letterExit, text, _) = await Run("letters", TestPaths.Fixture("spec", "march-2-4.bww"));
        Assert.Equal(CliApp.Success, letterExit);
        Assert.StartsWith("Example March, March, 2/4", text);
    }
}
