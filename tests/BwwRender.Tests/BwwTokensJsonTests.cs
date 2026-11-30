using System.Text.Json;
using System.Text.RegularExpressions;
using BwwRender;

namespace BwwRender.Tests;

/// <summary>
/// <c>docs/bww-tokens.json</c> (the machine-readable half of the BWW format spec, also published by bww-format-spec)
/// must say exactly what the parser, the letters and the engraver do. Regenerate it with
/// <c>bww-render tokens</c> (<c>--catalog</c> recounts the embellishment uses).
/// </summary>
public class BwwTokensJsonTests
{
    private static readonly Lazy<JsonElement> Doc = new(() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "docs", "bww-tokens.json"))).RootElement);

    private static JsonElement Root => Doc.Value;

    private static string RepoRoot() => TestPaths.RepoRoot;

    private static IEnumerable<JsonElement> Items(string name) => Root.GetProperty(name).EnumerateArray();

    private static IEnumerable<JsonElement> GroupTokens() =>
        Items("groups").SelectMany(g => g.GetProperty("tokens").EnumerateArray());

    private static string[] Strings(JsonElement e) => e.EnumerateArray().Select(x => x.GetString()!).ToArray();

    private static void AssertClean(string text, string why)
    {
        var r = BwwParser.Parse(text);
        Assert.True(r.Diagnostics.Count == 0,
            $"{why}: \"{text}\" gave {string.Join("; ", r.Diagnostics.Select(d => d.Message))}");
    }

    private static string Mei(string text) =>
        MeiWriter.Write(BwwParser.Parse(text).Tune, new MeiOptions { Letters = false, Header = false });

    private static string? WithoutLast(string text, string token)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var at = words.LastIndexOf(token);
        if (at < 0)
        {
            return null;
        }

        words.RemoveAt(at);
        return string.Join(' ', words);
    }

    [Fact]
    public void Embellishments_match_the_parser_table_exactly()
    {
        var json = Items("embellishments").ToDictionary(e => e.GetProperty("name").GetString()!, e => Strings(e.GetProperty("graces")));
        Assert.Equal(Embellishments.Names.OrderBy(n => n, StringComparer.Ordinal), json.Keys.OrderBy(n => n, StringComparer.Ordinal));
        foreach (var (name, graces) in json)
        {
            Assert.True(Embellishments.TryGet(name, out var expected));
            Assert.Equal(expected, graces);
        }
    }

    [Fact]
    public void Each_embellishment_gives_the_letter_printed_on_a_D()
    {
        foreach (var e in Items("embellishments"))
        {
            var note = new BwwNote { Id = "n1", Pitch = "D", Duration = 4, Graces = Strings(e.GetProperty("graces")) };
            Assert.Equal(Letters.For(note).Label, e.GetProperty("beforeD").GetString());
        }
    }

    [Fact]
    public void Canonical_names_draw_the_same_gracenotes()
    {
        var graces = Items("embellishments").ToDictionary(e => e.GetProperty("name").GetString()!, e => string.Join(' ', Strings(e.GetProperty("graces"))));
        foreach (var e in Items("embellishments"))
        {
            var name = e.GetProperty("name").GetString()!;
            var canonical = e.GetProperty("canonical").GetString()!;
            Assert.True(graces.ContainsKey(canonical), $"{name}: canonical {canonical} is not an embellishment");
            Assert.Equal(graces[name], graces[canonical]);
            var canonicalEntry = Items("embellishments").Single(x => x.GetProperty("name").GetString() == canonical);
            Assert.Equal(canonical, canonicalEntry.GetProperty("canonical").GetString());
        }

        // Exactly one canonical name per distinct gracenote sequence.
        var canonicals = Items("embellishments").Select(e => e.GetProperty("canonical").GetString()!).Distinct().ToList();
        Assert.Equal(graces.Values.Distinct().Count(), canonicals.Count);
    }

    [Fact]
    public void Every_written_note_the_spec_allows_is_read()
    {
        var pitches = Items("pitches").Select(p => p.GetProperty("token").GetString()!).ToArray();
        Assert.Equal(["LG", "LA", "B", "C", "D", "E", "F", "HG", "HA"], pitches);
        var durations = Root.GetProperty("durations").EnumerateArray().Select(d => d.GetInt32()).ToArray();
        Assert.Equal([1, 2, 4, 8, 16, 32], durations);
        foreach (var pitch in pitches)
        {
            foreach (var beam in Strings(Root.GetProperty("beamMarks")))
            {
                foreach (var dur in durations)
                {
                    var token = $"{pitch}{beam}_{dur}";
                    var r = BwwParser.Parse($"& 4_4 {token} !t");
                    Assert.Empty(r.Diagnostics);
                    var note = Assert.Single(r.Tune.Notes);
                    Assert.Equal(pitch, note.Pitch);
                    Assert.Equal(dur, note.Duration);
                }
            }
        }
    }

    [Fact]
    public void Pattern_examples_match_their_pattern_and_parse_cleanly()
    {
        foreach (var p in Items("patterns"))
        {
            var id = p.GetProperty("id").GetString()!;
            var regex = new Regex(p.GetProperty("regex").GetString()!);
            var context = p.GetProperty("context").GetString()!;
            var examples = Strings(p.GetProperty("examples"));
            Assert.NotEmpty(examples);
            foreach (var token in examples)
            {
                Assert.True(regex.IsMatch(token), $"pattern {id}: {token} does not match {regex}");
                AssertClean(context.Replace("{token}", token, StringComparison.Ordinal), $"pattern {id}");
            }
        }
    }

    [Fact]
    public void Every_listed_token_example_parses_cleanly()
    {
        foreach (var t in GroupTokens())
        {
            var token = t.GetProperty("token").GetString()!;
            var example = t.GetProperty("example").GetString()!;
            Assert.Contains(token, example.Split(' '));
            AssertClean(example, $"token {token}");
        }
    }

    [Fact]
    public void Drawn_says_whether_the_engraver_puts_the_token_on_the_page()
    {
        foreach (var t in GroupTokens())
        {
            var token = t.GetProperty("token").GetString()!;
            var example = t.GetProperty("example").GetString()!;
            var without = WithoutLast(example, token);
            if (without is null || BwwParser.Parse(without).Diagnostics.Count > 0)
            {
                continue; // removing it breaks the example (for example a staff start), so nothing to compare
            }

            var drawn = t.GetProperty("drawn").GetBoolean();
            var changed = Mei(example) != Mei(without);
            Assert.True(drawn == changed,
                $"token {token}: bww-tokens.json says drawn={drawn.ToString().ToLowerInvariant()}, but the MEI {(changed ? "changes" : "does not change")} without it. Regenerate the JSON.");
        }
    }

    [Fact]
    public void Names_the_parser_reports_are_listed_as_not_expanded()
    {
        var names = Strings(Root.GetProperty("notExpanded"));
        Assert.NotEmpty(names);
        foreach (var name in names)
        {
            Assert.False(Embellishments.TryGet(name, out _), $"{name} is in the table now; move it out of notExpanded");
            var r = BwwParser.Parse($"& 4_4 {name} D_4 !t");
            Assert.Contains(r.Diagnostics, d => d.Message.Contains($"'{name}'", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_file_is_the_spec_shape_with_corpus_counts()
    {
        Assert.Equal("bww-tokens", Root.GetProperty("format").GetString());
        Assert.Equal("CC-BY-4.0", Root.GetProperty("license").GetString());
        Assert.All(Items("embellishments"), e =>
        {
            Assert.True(e.TryGetProperty("corpusUses", out var uses) && uses.GetInt32() >= 0);
            Assert.False(e.TryGetProperty("catalogUses", out _));
        });
        Assert.True(Items("embellishments").Single(e => e.GetProperty("name").GetString() == "gg").GetProperty("corpusUses").GetInt32() > 0);
    }

    [Fact]
    public void Every_bww_example_in_the_readme_parses_and_fills_its_bars()
    {
        var doc = File.ReadAllText(Path.Combine(RepoRoot(), "README.md")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var blocks = Regex.Matches(doc, "```bww\n(.*?)```", RegexOptions.Singleline).Select(m => m.Groups[1].Value).ToList();
        Assert.True(blocks.Count >= 1, $"expected at least 1 bww example, found {blocks.Count}");
        foreach (var block in blocks)
        {
            AssertClean(block, "README.md example");
            Assert.Empty(BarCheck.Run(BwwParser.Parse(block).Tune));
        }
    }
}
