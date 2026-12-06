using System.Security.Cryptography;
using System.Text;
using BwwRender;
using Xunit.Abstractions;

namespace BwwRender.Tests;

public class BwwRealWorldTests(ITestOutputHelper output)
{
    private static string WebText(string name) => Catalog.Text(name + ".bww");

    private static string Signature(BwwTune t)
    {
        var sb = new StringBuilder();
        foreach (var m in t.Measures)
        {
            sb.Append($"{m.Number}|{m.LeftBar}|{m.RightBar}|{m.Ending}|{m.SystemBreakAfter}|");
            foreach (var n in m.Notes)
            {
                sb.Append($"{n.Pitch}{n.Duration}.{n.Dots}{n.Beam}{n.TieStart}{n.TieEnd}{n.TupletStart}{n.TupletEnd}{n.InTuplet}[{string.Join(',', n.Graces)}]");
            }

            sb.Append('\n'); // not AppendLine: the hash must be the same on every OS
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    public static IEnumerable<object[]> ExistingFiles() =>
        TestPaths.FixtureFolders.SelectMany(f => TestPaths.FixtureFiles(f).Select(p => new object[] { f + "/" + Path.GetFileName(p) }));

    // Guard: measure count, note count and a hash of every measure (notes, graces, bars, endings) of every fixture.
    private static readonly Dictionary<string, (int Measures, int Notes, string Hash)> Pinned = new()
    {
        ["bww/amazing-grace.bww"] = (16, 34, "1EFF4B9156CCF44A"),
        ["bww/auld-lang-syne.bww"] = (11, 33, "D27438828B861CE1"),
        ["bww/birls.bww"] = (4, 9, "6FBBF8BB354292AD"),
        ["bww/barren-rocks-of-aden.bww"] = (8, 24, "83BDD82F32484711"),
        ["bww/campbells-are-coming.bww"] = (10, 46, "00BF2AD4E2252C7B"),
        ["crosscheck/marks-test.bww"] = (10, 38, "83B46B00BA72DAE4"),
        ["crosscheck/piobaireachd-test.bww"] = (6, 24, "10C1B20205C4033D"),
        ["spec/jig-6-8.bww"] = (4, 16, "E0689908FE93D886"),
        ["spec/march-2-4.bww"] = (4, 10, "898DD1A0539E3E59"),
        ["crosscheck/repeat-after-second-ending.bww"] = (7, 14, "395FBF11E259D80D"),
        ["spec/slow-air-3-4.bww"] = (4, 9, "716AE9A4ECBDEA7C"),
    };

    [Fact]
    public void Pin_table_covers_every_existing_file() =>
        Assert.Equal(Pinned.Keys.Order(), ExistingFiles().Select(a => (string)a[0]).Order());

    [Theory]
    [MemberData(nameof(ExistingFiles))]
    public void Existing_files_parse_to_the_same_measures_as_before(string rel)
    {
        var t = BwwParser.Parse(File.ReadAllText(TestPaths.Fixture(rel.Split('/')))).Tune;
        var actual = (t.Measures.Count, t.Notes.Count(), Signature(t));
        output.WriteLine($"PIN [\"{rel}\"] = {actual.Item1}, {actual.Item2}, \"{actual.Item3}\"");
        Assert.True(Pinned.TryGetValue(rel, out var expected), "not pinned: " + rel);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Space_token_is_accepted_silently()
    {
        var r = BwwParser.Parse("& 4_4 C_4 space D_4 space E_4 F_4 !t");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(4, r.Tune.Notes.Count());
        Assert.Single(r.Tune.Measures);
    }

    [Fact]
    public void Bar_continues_across_a_line_that_does_not_start_with_an_ampersand()
    {
        var r = BwwParser.Parse("& 4_4 C_4 D_4 E_4 ^tb\nF_4 !t\n");
        Assert.Empty(r.Diagnostics);
        var bar = Assert.Single(r.Tune.Measures);
        Assert.Equal(4, bar.Notes.Count);
        Assert.Empty(BarCheck.Run(r.Tune));
    }

    [Fact]
    public void Bis_marker_is_accepted_and_leaves_the_ending_open_until_the_closing_bracket()
    {
        var r = BwwParser.Parse("& 4_4 C_4 D_4 E_4 F_4 !\n'1 C_4 D_4 E_4 F_4 bis_'\n! _' '2 C_4 D_4 E_4 F_4 !t");
        Assert.Empty(r.Diagnostics);
        Assert.Equal([null, 1, 2], r.Tune.Measures.Select(m => m.Ending).ToArray());
    }

    [CatalogTheory]
    [InlineData("Minstrel_Boy")]
    [InlineData("Caissons_Go_Rolling_Along_The")]
    public void Web_files_parse_cleanly_and_bars_add_up(string name)
    {
        var r = BwwParser.Parse(WebText(name));
        Assert.Empty(r.Diagnostics);
        Assert.Empty(BarCheck.Run(r.Tune));
    }

    [CatalogFact]
    public void Marine_Corps_Hymn_parses_without_diagnostics() =>
        Assert.Empty(BwwParser.Parse(WebText("Marine_Corps_Hymn")).Diagnostics);

    [CatalogFact] // bars 5/6, 10/11, 15/16: a 3-beat bar ending a staff plus a 1-beat pickup starting the next one
    public void Marine_Corps_Hymn_bars_add_up() =>
        Assert.Empty(BarCheck.Run(BwwParser.Parse(WebText("Marine_Corps_Hymn")).Tune));

    [CatalogFact]
    public void Balmoral_parses_without_diagnostics()
    {
        var r = BwwParser.Parse(WebText("Balmoral"));
        Assert.Empty(r.Diagnostics);
        output.WriteLine("BarCheck: " + string.Join("; ", BarCheck.Run(r.Tune)));
    }
}
