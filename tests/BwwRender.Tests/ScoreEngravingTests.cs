using System.Xml.Linq;
using BwwRender.Engraving;

namespace BwwRender.Tests;

public class ScoreEngravingTests
{
    private static readonly XNamespace Mei = "http://www.music-encoding.org/ns/mei";

    private static MeiScorePart Part(long sourceId, string name, string body, string? description = null) =>
        new(sourceId, new BwwmPart(name, name, description, 1, body, BwwParser.Parse(body)));

    private static MeiScorePart[] Parts() =>
    [
        Part(12, "lead", "& 2_4 I!'' gg LA_4 brl LA_4 ! thrd D_4 D_4 ''!I", "Lead & pipes"),
        Part(34, "harmony", "& 2_4 I!'' gg C_4 C_4 ! gstd D_4 D_4 ''!I", "Harmony"),
    ];

    [Fact]
    public void Score_aligns_staff_notes_ids_letters_and_references()
    {
        var parts = Parts();
        var doc = XDocument.Parse(MeiWriter.WriteScore(parts));
        var group = Assert.Single(doc.Descendants(Mei + "staffGrp"));
        Assert.Equal("bracket", (string?)group.Attribute("symbol"));
        Assert.Equal(["Lead & pipes", "Harmony"], group.Elements(Mei + "staffDef").Select(x => (string?)x.Attribute("label")));
        var bars = doc.Descendants(Mei + "measure").ToArray();
        Assert.Equal(2, bars.Length);
        Assert.All(bars, bar => Assert.Equal(["1", "2"], bar.Elements(Mei + "staff").Select(s => (string?)s.Attribute("n"))));
        var notes = doc.Descendants(Mei + "note").ToArray();
        var ids = notes.Select(n => (string)n.Attribute(XNamespace.Xml + "id")!).ToArray();
        Assert.Equal(ids.Length, ids.Distinct().Count());
        foreach (var part in parts)
        {
            foreach (var e in Timeline.Build(part.Part.Parsed.Tune).Events)
                Assert.Contains($"s{part.SourceId}{e.Id}", ids);
        }
        Assert.Contains("s12n1g0", ids);
        Assert.All(bars.SelectMany(b => b.Elements(Mei + "staff")), staff =>
            Assert.NotEmpty(staff.Descendants(Mei + "verse")));
        Assert.Contains(doc.Descendants(Mei + "rend"), e => e.Value == "birl");
        Assert.Contains(doc.Descendants(Mei + "rend"), e => e.Value == "DT");
        Assert.Contains(doc.Descendants(Mei + "rend"), e => e.Value == "DS");
    }

    [Theory]
    [InlineData("& 2_4 LA_4 LA_4 !t")]
    [InlineData("& 3_4 I!'' LA_4 LA_4 ! D_4 D_4 ''!I")]
    [InlineData("& 2_4 I!'' LA_4 ! D_4 D_4 ''!I")]
    [InlineData("& 2_4 LA_4 LA_4 ! D_4 D_4 !t")]
    public void Incompatible_written_bars_are_refused(string candidate)
    {
        var parts = Parts();
        parts[1] = Part(34, "other", candidate);
        Assert.Throws<ArgumentException>(() => MeiWriter.WriteScore(parts));
    }

    [Fact]
    public void A_repeat_start_nothing_repeats_back_to_does_not_stop_the_score()
    {
        var parts = new[]
        {
            Part(1, "melody", "& 2_4 C_4 D_4 ! E_4 F_4 !I"),
            Part(2, "thirds", "& 2_4 I! E_4 F_4 ! HG_4 HA_4 !I"),
        };

        var doc = XDocument.Parse(MeiWriter.WriteScore(parts));

        Assert.Equal(2, doc.Descendants(Mei + "measure").Count());
        Assert.Contains(doc.Descendants(Mei + "note"), n => (string?)n.Attribute(XNamespace.Xml + "id") == "s2n1");
    }

    [Fact]
    public void Parts_that_line_up_only_as_played_are_stacked_with_the_repeats_written_out()
    {
        var parts = new[]
        {
            Part(12, "melody", "& 2_4 I!'' LA_4 LA_4 ! D_4 D_4 ''!I"),
            Part(34, "seconds", "& 2_4 C_4 C_4 ! E_4 E_4 ! F_4 F_4 ! HG_4 HG_4 !I"),
        };

        var doc = XDocument.Parse(MeiWriter.WriteScore(parts));

        var bars = doc.Descendants(Mei + "measure").ToArray();
        Assert.Equal(4, bars.Length);
        Assert.DoesNotContain(bars, bar => (string?)bar.Attribute("left") == "rptstart" || (string?)bar.Attribute("right") == "rptend");
        var ids = doc.Descendants(Mei + "note").Select(n => (string)n.Attribute(XNamespace.Xml + "id")!).ToArray();
        Assert.Equal(ids.Length, ids.Distinct().Count());
        foreach (var part in parts)
        {
            var seen = new Dictionary<string, int>();
            foreach (var e in Timeline.Build(part.Part.Parsed.Tune).Events)
            {
                var pass = seen[e.Id] = seen.GetValueOrDefault(e.Id) + 1;
                Assert.Contains($"s{part.SourceId}{e.Id}x{pass}", ids);
            }
        }
    }

    [Fact]
    public void Invalid_source_ids_are_refused()
    {
        var parts = Parts();
        parts[1] = parts[1] with { SourceId = parts[0].SourceId };
        Assert.Throws<ArgumentException>(() => MeiWriter.WriteScore(parts));
        Assert.Throws<ArgumentException>(() => MeiWriter.WriteScore([]));
        parts[1] = parts[1] with { SourceId = 0 };
        Assert.Throws<ArgumentException>(() => MeiWriter.WriteScore(parts));
        Assert.Throws<ArgumentException>(() => MeiWriter.WriteScore([Part(1, "empty", "")]));
    }

    [Fact]
    public void Score_accepts_parts_read_from_a_bwwm_document_in_header_order()
    {
        var doc = BwwmReader.Read("""
            <bwwm version="1"><header>
              <part id="lead" name="Lead" order="1" />
              <part id="harmony" name="Harmony" order="2" />
            </header><blocks>
              <block part="harmony"><![CDATA[& 2_4 C_4 C_4 !t]]></block>
              <block part="lead"><![CDATA[& 2_4 LA_4 LA_4 !t]]></block>
            </blocks></bwwm>
            """);
        var mei = XDocument.Parse(MeiWriter.WriteScore(doc.Parts.Select((p, i) => new MeiScorePart(i + 1, p)).ToArray()));
        Assert.Equal(["Lead", "Harmony"], mei.Descendants(Mei + "staffDef").Select(s => (string?)s.Attribute("label")));
    }

    [Fact]
    public void Slurs_and_directions_point_to_their_own_staff_notes()
    {
        var parts = Parts();
        foreach (var part in parts)
        {
            var measure = part.Part.Parsed.Tune.Measures[0];
            measure.Notes[0].SlurTo = measure.Notes[1].Id;
            measure.Directions.Add(new BwwDirection("fine", 0));
        }

        var doc = XDocument.Parse(MeiWriter.WriteScore(parts, new MeiOptions { Letters = false }));
        Assert.Empty(doc.Descendants(Mei + "verse"));
        Assert.Equal(["#s12n1", "#s34n1"], doc.Descendants(Mei + "slur").Select(s => (string?)s.Attribute("startid")));
        Assert.Equal(["#s12n2", "#s34n2"], doc.Descendants(Mei + "slur").Select(s => (string?)s.Attribute("endid")));
        Assert.Equal(["#s12n1", "#s34n1"], doc.Descendants(Mei + "dir").Select(s => (string?)s.Attribute("startid")));
    }

    [Fact]
    public void Only_first_part_controls_system_breaks()
    {
        var parts = Parts();
        parts[0].Part.Parsed.Tune.Measures[0].SystemBreakAfter = true;
        parts[1].Part.Parsed.Tune.Measures[1].SystemBreakAfter = true;
        var score = XDocument.Parse(MeiWriter.WriteScore(parts));
        var breaks = score.Descendants(Mei + "sb").ToArray();
        Assert.Single(breaks);
        Assert.Equal("1", (string?)breaks[0].ElementsBeforeSelf(Mei + "measure").Last().Attribute("n"));
        Assert.Empty(XDocument.Parse(MeiWriter.WriteScore(parts, new MeiOptions { EncodedBreaks = false })).Descendants(Mei + "sb"));
    }

    [Fact]
    public void Changed_meter_must_match_at_the_same_bar()
    {
        var a = Part(1, "a", "& 2_4 LA_4 LA_4 ! 3_4 LA_4 LA_4 LA_4 !t");
        var b = Part(2, "b", "& 2_4 C_4 C_4 ! 3_4 C_4 C_4 C_4 !t");
        var doc = XDocument.Parse(MeiWriter.WriteScore([a, b]));
        var second = doc.Descendants(Mei + "measure").Last();
        Assert.Equal(2, second.Descendants(Mei + "meterSig").Count());
        b.Part.Parsed.Tune.Measures[1].Meter = new BwwMeter(6, 8);
        Assert.Throws<ArgumentException>(() => MeiWriter.WriteScore([a, b]));
    }

    [Fact]
    public async Task Sheet_recipe_uses_score_breaks_and_returns_every_layout()
    {
        var parts = Parts();
        parts[0].Part.Parsed.Tune.Measures[0].SystemBreakAfter = true;
        var engraver = new FakeEngraver();
        var result = await TuneSheets.EngraveScoreAsync(parts, engraver);
        var call = Assert.Single(engraver.Calls);
        Assert.Single(XDocument.Parse(call.Mei).Descendants(Mei + "sb"));
        var phone = call.Layouts.Single(l => l.Name == MusicLayouts.Phone);
        Assert.Empty(XDocument.Parse(phone.Mei!).Descendants(Mei + "sb"));
        Assert.Equal("auto", phone.Options["breaks"]);
        Assert.Equal("desktop", result.DesktopSvg);
        Assert.Equal("phone", result.PhoneSvg);
        Assert.Equal(["print"], result.PrintLetters);
        Assert.Equal(["print-plain"], result.PrintPlain);
    }

    [NativeFact]
    public async Task Real_engraving_draws_both_staves_in_each_screen_layout()
    {
        var bww = BwwFixtures.Text("auld-lang-syne");
        var parts = new[] { Part(1, "Lead", bww), Part(2, "Harmony", bww.Replace("LA_", "C_", StringComparison.Ordinal)) };
        var result = await TuneSheets.EngraveScoreAsync(parts, WorkerTestEnvironment.Engraver());
        Assert.Contains("s1n1", result.DesktopSvg);
        Assert.Contains("s2n1", result.DesktopSvg);
        Assert.Contains("s1n1", result.PhoneSvg);
        Assert.Contains("s2n1", result.PhoneSvg);
        Assert.Single(result.PrintLetters);
        Assert.Single(result.PrintPlain);
        Assert.Contains("s1n1", result.PrintLetters[0]);
        Assert.Contains("s2n1", result.PrintLetters[0]);
    }

    private sealed class FakeEngraver : IEngraver
    {
        public List<(string Mei, IReadOnlyList<EngraveLayout> Layouts)> Calls { get; } = [];
        public Task<EngraveResult> EngraveAsync(string mei, IReadOnlyList<EngraveLayout> layouts, CancellationToken ct = default)
        {
            Calls.Add((mei, layouts));
            return Task.FromResult(new EngraveResult(layouts.ToDictionary(l => l.Name, l => (IReadOnlyList<string>)[l.Name]), ""));
        }
    }
}
