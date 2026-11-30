using System.Xml.Linq;
using BwwRender;
using BwwRender.Engraving;

namespace BwwRender.Tests;

/// <summary>G1: everything the parser reads is kept in the model and drawn by the engraver.</summary>
public class DrawEveryTokenTests
{
    private static readonly XNamespace Mei = "http://www.music-encoding.org/ns/mei";

    private static BwwParseResult P(string text) => BwwParser.Parse(text);

    private static BwwTune Clean(string text)
    {
        var r = P(text);
        Assert.Empty(r.Diagnostics);
        return r.Tune;
    }

    private static XDocument Doc(string text, MeiOptions? o = null) => XDocument.Parse(MeiWriter.Write(Clean(text), o));

    private static XElement NoteById(XDocument d, string id) =>
        d.Descendants(Mei + "note").Single(n => (string?)n.Attribute(XNamespace.Xml + "id") == id);

    // ---------------------------------------------------------------- model

    [Theory]
    [InlineData("C", 4, 4, "common")]
    [InlineData("C_", 2, 2, "cut")]
    [InlineData("2_4", 2, 4, null)]
    public void A_time_signature_is_kept_on_the_bar_it_starts_with_its_symbol(string token, int count, int unit, string? symbol)
    {
        var t = Clean($"& {token} D_4 E_4 !t");
        Assert.Equal(new BwwMeter(count, unit), t.Measures[0].Meter);
        Assert.Equal(symbol, t.Measures[0].MeterSymbol);
    }

    [Fact]
    public void A_meter_change_is_kept_on_its_bar()
    {
        var t = Clean("& 2_4 D_4 E_4 ! 3_4 D_4 E_4 F_4 !t");
        Assert.Equal(new BwwMeter(2, 4), t.Measures[0].Meter);
        Assert.Equal(new BwwMeter(3, 4), t.Measures[1].Meter);
    }

    [Fact]
    public void Bars_are_checked_against_the_meter_in_force()
    {
        var t = Clean("& 2_4 D_4 E_4 ! 3_4 D_4 E_4 F_4 ! D_4 E_4 F_4 ! D_4 E_4 F_4 !t");
        Assert.Empty(BarCheck.Run(t));
        var wrong = Clean("& 2_4 D_4 E_4 ! 3_4 D_4 E_4 F_4 ! D_4 E_4 ! D_4 E_4 F_4 !t");
        Assert.Equal(3, Assert.Single(BarCheck.Run(wrong)).Bar);
    }

    [Theory]
    [InlineData("naturalc", "C_4", "n")]
    [InlineData("cnat", "C_4", "n")]
    [InlineData("naturalf", "F_4", "n")]
    [InlineData("flatc", "C_4", "f")]
    [InlineData("sharpd", "D_4", "s")]
    public void An_accidental_belongs_to_the_next_note(string token, string note, string accid)
    {
        var t = Clean($"& 4_4 {token} {note} D_4 E_4 F_4 !t");
        Assert.Equal(accid, t.Notes.ElementAt(0).Accidental);
        Assert.Null(t.Notes.ElementAt(1).Accidental);
    }

    [Fact]
    public void Key_signature_sharps_on_later_staves_are_not_accidentals()
    {
        var t = Clean("& sharpf sharpc 4_4 C_4 D_4 E_4 F_4 !t & sharpf sharpc F_4 C_4 D_4 E_4 !t");
        Assert.All(t.Notes, n => Assert.Null(n.Accidental));
        Assert.Equal(2, t.KeySharps);
    }

    [Fact]
    public void A_fermata_belongs_to_the_note_before_it()
    {
        var t = Clean("& 4_4 D_4 E_4 F_4 HG_4 fermathg !t");
        Assert.True(t.Notes.Last().Fermata);
        Assert.False(t.Notes.First().Fermata);
    }

    [Theory]
    [InlineData("fine", "fine")]
    [InlineData("dacapoalfine", "dacapoalfine")]
    [InlineData("dalsegno", "dalsegno")]
    [InlineData("dacapoalcoda", "dacapoalcoda")]
    [InlineData("segno", "segno")]
    [InlineData("coda", "coda")]
    [InlineData("codasection", "codasection")]
    public void Text_marks_are_kept_before_the_note_that_follows(string token, string kind)
    {
        var t = Clean($"& 4_4 D_4 {token} E_4 F_4 HG_4 !t");
        var d = Assert.Single(t.Measures[0].Directions);
        Assert.Equal(kind, d.Kind);
        Assert.Equal(1, d.NoteIndex);
    }

    [Fact]
    public void A_mark_at_the_end_of_a_bar_points_past_its_last_note()
    {
        var t = Clean("& 4_4 D_4 E_4 F_4 HG_4 fine !I");
        Assert.Equal(4, Assert.Single(t.Measures[0].Directions).NoteIndex);
    }

    [Fact]
    public void Inline_text_lines_are_kept_on_the_bar_that_follows_them()
    {
        var t = Clean("& 4_4 D_4 E_4 F_4 HG_4 !t\n\"Variation I\",(I,L,0,0,Times New Roman,11,700,0,0,0,0,0,0)\n& D_4 E_4 F_4 HG_4 !t");
        Assert.Empty(t.Measures[0].Directions);
        var d = Assert.Single(t.Measures[1].Directions);
        Assert.Equal(("text", 0, "Variation I"), (d.Kind, d.NoteIndex, d.Text));
    }

    // BWW writes ties and slurs with the same marks. Over one repeated pitch they are a tie (a chain when there are
    // more than two notes); over different pitches a slur, which is played as written.
    [Fact]
    public void A_tie_mark_over_one_repeated_pitch_ties_every_note()
    {
        var n = Clean("& 4_4 ^ts D_4 D_4 D_4 ^te E_4 !t").Notes.ToList();
        Assert.Equal([(true, false), (true, true), (false, true), (false, false)], n.Select(x => (x.TieStart, x.TieEnd)));
        Assert.All(n, x => Assert.Null(x.SlurTo));
    }

    [Theory]
    [InlineData("& 4_4 ^ts B_4 C_4 D_4 ^te E_4 !t", "n3")]
    [InlineData("& 4_4 ^ts B_4 C_4 ^te D_4 E_4 !t", "n2")]
    [InlineData("& 4_4 B_4 ^tb C_4 D_4 E_4 !t", "n2")]
    [InlineData("& 4_4 ^ts D_4 dg D_4 ^te E_4 F_4 !t", "n2")] // a gracenote sounds the note again: not a tie
    [InlineData("& 4_4 D_4 ^td gg D_4 E_4 F_4 !t", "n2")]
    public void A_tie_mark_over_different_pitches_is_a_slur(string text, string end)
    {
        var t = Clean(text);
        Assert.All(t.Notes, x => Assert.False(x.TieStart || x.TieEnd));
        Assert.Equal(end, t.Notes.First().SlurTo);
        Assert.All(Timeline.Build(t).Events, e => Assert.False(e.Tie)); // every note is sounded
        Assert.Equal(4, Timeline.Build(t).Events.Count);
    }

    [Fact]
    public void A_tie_mark_around_one_note_ties_it_to_the_next_note_and_both_are_heard()
    {
        var t = Clean("& 4_4 ^ts C_2 'c ^te ! C_2 D_4 E_4 !t");
        var n = t.Notes.ToList();
        Assert.Equal([(true, false), (false, true), (false, false), (false, false)], n.Select(x => (x.TieStart, x.TieEnd)));
        var first = Timeline.Build(t).Events[0];
        Assert.Equal((false, 5.0), (first.Tie, first.D)); // sounded, held through the tied note
    }

    // ---------------------------------------------------------------- MEI

    [Fact]
    public void A_tie_chain_is_written_initial_medial_terminal() =>
        Assert.Equal(["i", "m", "t", null],
            Doc("& 4_4 ^ts D_4 D_4 D_4 ^te E_4 !t").Descendants(Mei + "note").Select(n => (string?)n.Attribute("tie")));

    [Fact]
    public void A_new_tuplet_start_closes_one_left_open() =>
        Assert.Equal([3, 3], Doc("& 2_4 ^3s Dr_8 E_8 Fl_8 ^3s Dr_8 E_8 Fl_8 ^3e !t")
            .Descendants(Mei + "tuplet").Select(t => t.Descendants(Mei + "note").Count()));

    [Fact]
    public void A_slur_is_written_from_its_first_to_its_last_note()
    {
        var slur = Doc("& 4_4 ^ts B_4 C_4 D_4 ^te E_4 !t").Descendants(Mei + "slur").Single();
        Assert.Equal(("#n1", "#n3"), ((string?)slur.Attribute("startid"), (string?)slur.Attribute("endid")));
        Assert.Equal("measure", slur.Parent!.Name.LocalName);
    }

    [Theory]
    [InlineData("C", "4", "4", "common")]
    [InlineData("C_", "2", "2", "cut")]
    public void Common_and_cut_time_are_written_as_symbols(string token, string count, string unit, string sym)
    {
        var ms = Doc($"& {token} D_2 E_2 !t").Descendants(Mei + "meterSig").Single();
        Assert.Equal((count, unit, sym), ((string?)ms.Attribute("count"), (string?)ms.Attribute("unit"), (string?)ms.Attribute("sym")));
    }

    [Fact]
    public void Numbers_time_signatures_have_no_symbol() =>
        Assert.Null(Doc("& 6_8 D_4 'd E_4 'e !t").Descendants(Mei + "meterSig").Single().Attribute("sym"));

    // In the layer, not a new scoreDef: at a line break a scoreDef makes Verovio add a courtesy meter at the end of the
    // line before, which Bagpipe Music Writer never prints.
    [Fact]
    public void A_meter_change_is_written_at_the_start_of_its_bar()
    {
        var d = Doc("& 2_4 D_4 E_4 ! 3_4 D_4 E_4 F_4 ! D_4 E_4 F_4 !t");
        Assert.Empty(d.Descendants(Mei + "section").Single().Elements(Mei + "scoreDef"));
        var ms = d.Descendants(Mei + "layer").Descendants(Mei + "meterSig").Single();
        Assert.Equal(("3", "4"), ((string?)ms.Attribute("count"), (string?)ms.Attribute("unit")));
        Assert.Equal("2", (string?)ms.Ancestors(Mei + "measure").Single().Attribute("n"));
        Assert.Null(ms.ElementsBeforeSelf().FirstOrDefault());
    }

    [Fact]
    public void The_same_meter_written_again_writes_no_change() =>
        Assert.Empty(Doc("& 2_4 D_4 E_4 !t & 2_4 D_4 E_4 !t").Descendants(Mei + "layer").Descendants(Mei + "meterSig"));

    [Fact]
    public void Accidentals_are_written_on_their_note_instead_of_the_key_default()
    {
        var n = NoteById(Doc("& sharpf sharpc 4_4 naturalc C_4 C_4 E_4 F_4 !t"), "n1");
        Assert.Equal("n", (string?)n.Attribute("accid"));
        Assert.Null(n.Attribute("accid.ges"));
        Assert.Equal("s", (string?)NoteById(Doc("& sharpf sharpc 4_4 naturalc C_4 C_4 E_4 F_4 !t"), "n2").Attribute("accid.ges"));
    }

    [Fact]
    public void Fermatas_are_written_above_their_note() =>
        Assert.Equal("above", (string?)NoteById(Doc("& 4_4 D_4 E_4 F_4 HG_4 fermathg !t"), "n4").Attribute("fermata"));

    [Theory]
    [InlineData("fine", "Fine")]
    [InlineData("dacapoalfine", "D.C. al Fine")]
    [InlineData("dalsegno", "D.S.")]
    [InlineData("dacapoalcoda", "D.C. al Coda")]
    public void Text_marks_are_written_as_directions_on_the_next_note(string token, string text)
    {
        var dir = Doc($"& 4_4 D_4 {token} E_4 F_4 HG_4 !t").Descendants(Mei + "dir").Single();
        Assert.Equal(text, dir.Value);
        Assert.Equal("#n2", (string?)dir.Attribute("startid"));
        Assert.Equal("above", (string?)dir.Attribute("place"));
        Assert.Equal("measure", dir.Parent!.Name.LocalName);
    }

    [Theory]
    [InlineData("segno", "segno")]
    [InlineData("coda", "coda")]
    [InlineData("codasection", "coda")]
    public void Segno_and_coda_are_repeat_marks(string token, string func)
    {
        // <repeatMark> makes Verovio draw a real glyph (<use>), which shows in every browser and PDF. A SMuFL <symbol>
        // in a <dir> came out as text in the Leipzig font: an empty box wherever that font isn't installed.
        var d = Doc($"& 4_4 {token} D_4 E_4 F_4 HG_4 !t");
        var mark = d.Descendants(Mei + "repeatMark").Single();
        Assert.Equal((func, "#n1", "above"), ((string?)mark.Attribute("func"), (string?)mark.Attribute("startid"), (string?)mark.Attribute("place")));
        Assert.Empty(d.Descendants(Mei + "dir"));
    }

    [Fact]
    public void A_mark_after_the_last_note_attaches_to_that_note() =>
        Assert.Equal("#n4", (string?)Doc("& 4_4 D_4 E_4 F_4 HG_4 fine !I").Descendants(Mei + "dir").Single().Attribute("startid"));

    [Fact]
    public void A_mark_in_a_bar_without_notes_uses_the_first_beat()
    {
        var dir = Doc("& 4_4 D_4 E_4 F_4 HG_4 ! fine REST_1 !I").Descendants(Mei + "dir").Single();
        Assert.Null(dir.Attribute("startid"));
        Assert.Equal("1", (string?)dir.Attribute("tstamp"));
    }

    [Fact]
    public void Inline_text_is_a_bold_direction()
    {
        var dir = Doc("\"Variation I\",(I,L,0,0,Times New Roman,11,700,0,0,0,0,0,0)\n& 4_4 D_4 E_4 F_4 HG_4 !t").Descendants(Mei + "dir").Single();
        var rend = dir.Element(Mei + "rend")!;
        Assert.Equal(("Variation I", "bold"), (rend.Value, (string?)rend.Attribute("fontweight")));
    }

    private const string Header =
        "\"My Tune\",(T,C,0,0,Times New Roman,18,700,0,0,18,0,0,0)\n\"March\",(Y,L,0,0,Times New Roman,12,700,255,0,18,0,0,0)\n" +
        "\"A. Piper\",(M,R,0,0,Times New Roman,12,700,255,0,18,0,0,0)\n\"Pipes & Drums\",(F,R,0,0,Times New Roman,12,400,0,0,18,0,0,0)\n";

    [Fact]
    public void The_page_header_has_the_title_type_and_composer_and_the_footer()
    {
        var d = Doc(Header + "& 4_4 D_4 E_4 F_4 HG_4 !t");
        var head = d.Descendants(Mei + "pgHead").Single();
        var parts = head.Elements(Mei + "rend").Select(r => ((string?)r.Attribute("halign"), r.Value)).ToList();
        Assert.Equal([("center", "My Tune"), ("left", "March"), ("right", "A. Piper")], parts);
        var foot = d.Descendants(Mei + "pgFoot").Single().Elements(Mei + "rend").Single();
        Assert.Equal(("right", "Pipes & Drums"), ((string?)foot.Attribute("halign"), foot.Value));
    }

    [Fact]
    public void Empty_header_parts_are_left_out()
    {
        var d = Doc("\"My Tune\",(T,C,0,0,Times New Roman,18,700,0,0,18,0,0,0)\n& 4_4 D_4 E_4 F_4 HG_4 !t");
        Assert.Equal(["My Tune"], d.Descendants(Mei + "pgHead").Single().Elements(Mei + "rend").Select(r => r.Value));
        Assert.Empty(d.Descendants(Mei + "pgFoot"));
    }

    [Fact]
    public void Header_off_writes_no_page_header_or_footer()
    {
        var d = Doc(Header + "& 4_4 D_4 E_4 F_4 HG_4 !t", new MeiOptions { Header = false });
        Assert.Empty(d.Descendants(Mei + "pgHead"));
        Assert.Empty(d.Descendants(Mei + "pgFoot"));
    }

    // ---------------------------------------------------------------- Verovio

    private const string Everything = Header +
        "& sharpf sharpc C I!'' segno naturalc C_4 D_4 E_4 F_4 fermatf ! 'si ^ts D_4 E_4 ^te F_4 HG_4 _' !t\n" +
        "\"Part 2\",(I,L,0,0,Times New Roman,11,700,0,0,0,0,0,0)\n" +
        "& sharpf sharpc 3_4 D_4 E_4 F_4 ! D_4 E_4 F_4 fine ''!I";

    [NativeFact]
    public async Task Verovio_draws_every_mark()
    {
        var mei = MeiWriter.Write(Clean(Everything), new MeiOptions { Letters = true, EncodedBreaks = true, Header = true });
        var result = await WorkerTestEnvironment.Engraver().EngraveAsync(mei, [MusicLayouts.DesktopLayout(), MusicLayouts.PrintLayout()]);

        var desktop = Assert.Single(result.Pages[MusicLayouts.Desktop]);
        Assert.Contains("class=\"fermata\"", desktop);
        Assert.Contains("class=\"slur\"", desktop);
        Assert.Contains("class=\"accid\"", desktop);
        Assert.Equal(2, CountOf(desktop, "class=\"dir\"")); // Part 2, Fine
        Assert.Equal(1, CountOf(desktop, "class=\"repeatMark\"")); // segno
        Assert.Contains("class=\"ending systemMilestone\"", desktop); // the Singling bracket (G4)
        Assert.Equal(2, CountOf(desktop, "class=\"meterSig\""));
        Assert.Contains("#E08A", desktop); // the common-time glyph
        Assert.Contains("E047", desktop); // segno, drawn as a glyph (<use xlink:href="#…E047…">)
        Assert.DoesNotContain("font-family=\"Leipzig\"", desktop); // music-font text shows as a box without the font
        Assert.Contains(">Singling<", desktop);
        Assert.Contains(">Part 2<", desktop);
        Assert.DoesNotContain(">A. Piper<", desktop); // no page header on screen

        var print = string.Concat(result.Pages[MusicLayouts.Print]);
        foreach (var text in new[] { ">My Tune<", ">March<", ">A. Piper<" })
        {
            Assert.Contains(text, print);
        }
    }

    private static int CountOf(string s, string what)
    {
        var n = 0;
        for (var i = s.IndexOf(what, StringComparison.Ordinal); i >= 0; i = s.IndexOf(what, i + what.Length, StringComparison.Ordinal))
        {
            n++;
        }

        return n;
    }
}
