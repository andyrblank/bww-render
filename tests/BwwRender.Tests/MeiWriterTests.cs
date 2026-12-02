using System.Xml.Linq;
using BwwRender;

namespace BwwRender.Tests;

public class MeiWriterTests
{
    private static readonly XNamespace Mei = "http://www.music-encoding.org/ns/mei";
    private static readonly XNamespace XmlNs = XNamespace.Xml;

    private static XDocument Doc(BwwTune t, MeiOptions? o = null) => XDocument.Parse(MeiWriter.Write(t, o));

    private static XDocument Doc(string body, MeiOptions? o = null) => Doc(BwwFixtures.Tune(body), o);

    [Theory]
    [MemberData(nameof(BwwFixtures.AllNames), MemberType = typeof(BwwFixtures))]
    public void Fixture_produces_well_formed_mei_5(string name)
    {
        var doc = Doc(BwwFixtures.Load(name));
        Assert.Equal(Mei + "mei", doc.Root!.Name);
        Assert.Equal("5.0", (string?)doc.Root.Attribute("meiversion"));
        Assert.Equal(BwwFixtures.Load(name).Measures.Count, doc.Descendants(Mei + "measure").Count());
    }

    [Fact]
    public void Script_in_title_and_composer_is_escaped_not_injected()
    {
        var tune = BwwFixtures.Tune("& 4_4 C_4 !t");
        tune.Title = "<script>alert('x')</script> & more";
        tune.Composer = "A <b>Piper</b>";
        var xml = MeiWriter.Write(tune);
        Assert.DoesNotContain("<script>", xml);
        var doc = XDocument.Parse(xml);
        Assert.Equal("<script>alert('x')</script> & more", doc.Descendants(Mei + "title").Single().Value);
        Assert.Equal("A <b>Piper</b>", doc.Descendants(Mei + "persName").Single().Value);
        Assert.DoesNotContain(doc.Descendants(), e => e.Name.LocalName is "script" or "b");
    }

    [Fact]
    public void Header_option_controls_the_mei_head()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 !t");
        t.Title = "T";
        Assert.NotNull(Doc(t, new MeiOptions { Header = true }).Descendants(Mei + "meiHead").SingleOrDefault());
        Assert.Empty(Doc(t, new MeiOptions { Header = false }).Descendants(Mei + "meiHead"));
    }

    [Fact]
    public void Composer_is_omitted_when_empty()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 !t");
        t.Title = "T";
        Assert.Empty(Doc(t).Descendants(Mei + "persName"));
    }

    [Fact]
    public void Score_def_hides_measure_numbers_and_carries_key_and_meter()
    {
        var doc = Doc("& sharpf sharpc 6_8 C_8 !t");
        var sd = doc.Descendants(Mei + "scoreDef").Single();
        Assert.Equal("false", (string?)sd.Attribute("mnum.visible"));
        Assert.Equal("2s", (string?)sd.Descendants(Mei + "keySig").Single().Attribute("sig"));
        var ms = sd.Descendants(Mei + "meterSig").Single();
        Assert.Equal("6", (string?)ms.Attribute("count"));
        Assert.Equal("8", (string?)ms.Attribute("unit"));
    }

    [Fact]
    public void Notes_carry_pitch_octave_duration_dots_and_stem_down()
    {
        var doc = Doc("& 4_4 HA_4 'ha LG_8 !t");
        var notes = doc.Descendants(Mei + "note").ToList();
        Assert.Equal("n1", (string?)notes[0].Attribute(XmlNs + "id"));
        Assert.Equal("a", (string?)notes[0].Attribute("pname"));
        Assert.Equal("5", (string?)notes[0].Attribute("oct"));
        Assert.Equal("4", (string?)notes[0].Attribute("dur"));
        Assert.Equal("1", (string?)notes[0].Attribute("dots"));
        Assert.Equal("down", (string?)notes[0].Attribute("stem.dir"));
        Assert.Equal("g", (string?)notes[1].Attribute("pname"));
        Assert.Equal("4", (string?)notes[1].Attribute("oct"));
    }

    [Fact]
    public void Gracenotes_become_a_grace_group_with_stems_up_before_the_note()
    {
        var doc = Doc("& 4_4 gg strlg D_4 !t");
        var grp = doc.Descendants(Mei + "graceGrp").Single();
        var graces = grp.Descendants(Mei + "note").ToList();
        Assert.Equal(2, graces.Count);
        Assert.All(graces, g => Assert.Equal("up", (string?)g.Attribute("stem.dir")));
        Assert.All(graces, g => Assert.Equal("acc", (string?)g.Attribute("grace")));
        Assert.Equal("n1g0", (string?)graces[0].Attribute(XmlNs + "id"));
        Assert.Equal("n1", (string?)grp.ElementsAfterSelf().First().Attribute(XmlNs + "id"));
    }

    [Fact]
    public void Beam_marks_wrap_notes_in_a_beam_element()
    {
        var doc = Doc("& 4_4 Cr_8 Dl_8 E_4 !t");
        var beam = doc.Descendants(Mei + "beam").Single();
        Assert.Equal(2, beam.Elements(Mei + "note").Count());
    }

    [Fact]
    public void Ties_are_written_as_initial_and_terminal()
    {
        var notes = Doc("& 4_4 ^ts F_2 F_4 ^te !t").Descendants(Mei + "note").ToList();
        Assert.Equal("i", (string?)notes[0].Attribute("tie"));
        Assert.Equal("t", (string?)notes[1].Attribute("tie"));
    }

    [Fact]
    public void Triplets_are_wrapped_in_a_tuplet()
    {
        var doc = Doc("& 4_4 ^3s C_8 D_8 E_8 ^3e F_4 !t");
        var tup = doc.Descendants(Mei + "tuplet").Single();
        Assert.Equal("3", (string?)tup.Attribute("num"));
        Assert.Equal("2", (string?)tup.Attribute("numbase"));
        Assert.Equal(3, tup.Descendants(Mei + "note").Count());
    }

    [Fact]
    public void Irregular_tuplets_keep_the_written_and_played_note_counts()
    {
        var doc = Doc("& 4_4 ^2s C_8 D_8 ^2e !t");
        var tuplet = doc.Descendants(Mei + "tuplet").Single();

        Assert.Equal("2", (string?)tuplet.Attribute("num"));
        Assert.Equal("3", (string?)tuplet.Attribute("numbase"));
        Assert.Equal(2, tuplet.Descendants(Mei + "note").Count());
    }

    [Fact]
    public void Beam_running_across_the_end_of_a_triplet_stays_well_formed()
    {
        var doc = Doc("& 4_4 ^3s Cr_8 D_8 E_8 ^3e Fl_8 LG_8 !t");
        Assert.Equal(5, doc.Descendants(Mei + "note").Count(n => n.Attribute("dur") is { Value: "8" }));
    }

    [Fact]
    public void Repeat_barlines_and_endings_are_written()
    {
        var doc = Doc(BwwFixtures.Load("auld-lang-syne"));
        var measures = doc.Descendants(Mei + "measure").ToList();
        Assert.Equal("rptstart", (string?)measures[0].Attribute("left"));
        Assert.Equal("rptend", (string?)measures[8].Attribute("right"));
        Assert.Equal("end", (string?)measures[10].Attribute("right"));
        var endings = doc.Descendants(Mei + "ending").ToList();
        Assert.Equal(["1", "2"], endings.Select(e => (string?)e.Attribute("n")));
        Assert.Equal(2, endings[0].Elements(Mei + "measure").Count());
        Assert.Equal(2, endings[1].Elements(Mei + "measure").Count());
    }

    [Fact]
    public void Letters_are_blue_and_special_D_labels_are_red_bold()
    {
        var doc = Doc("& 4_4 HG_4 thrd D_4 gstd D_4 D_4 !t");
        var rends = doc.Descendants(Mei + "rend").ToList();
        Assert.Equal(["HG", "DT", "DS", "D"], rends.Select(r => r.Value));
        Assert.Equal("#1d4ed8", (string?)rends[0].Attribute("color"));
        Assert.Null(rends[0].Attribute("fontweight"));
        Assert.Equal("#c81e1e", (string?)rends[1].Attribute("color"));
        Assert.Equal("bold", (string?)rends[1].Attribute("fontweight"));
        Assert.Equal("#c81e1e", (string?)rends[2].Attribute("color"));
        Assert.Equal("#1d4ed8", (string?)rends[3].Attribute("color"));
        var verse = doc.Descendants(Mei + "verse").First();
        Assert.Equal("above", (string?)verse.Attribute("place"));
        Assert.Equal("1", (string?)verse.Attribute("n"));
    }

    [Fact]
    public void Letters_option_off_writes_no_verses()
    {
        var doc = Doc("& 4_4 C_4 !t", new MeiOptions { Letters = false });
        Assert.Empty(doc.Descendants(Mei + "verse"));
    }

    [Fact]
    public void A_note_after_a_birl_gets_a_smaller_birl_text_above_its_letter()
    {
        var doc = Doc("& 4_4 brl C_4 D_4 !t");
        var notes = doc.Descendants(Mei + "note").Where(n => n.Attribute("grace") is null).ToList();
        var first = notes[0].Elements(Mei + "verse").ToList();
        Assert.Equal(["birl", "C"], first.Select(v => v.Value)); // line 1 (outermost) is the birl, line 2 the letter
        Assert.Equal(["1", "2"], first.Select(v => (string?)v.Attribute("n")));
        Assert.All(first, v => Assert.Equal("above", (string?)v.Attribute("place")));
        Assert.NotNull(first[0].Descendants(Mei + "rend").Single().Attribute("fontsize"));
        Assert.Null(first[1].Descendants(Mei + "rend").Single().Attribute("fontsize"));
        var second = notes[1].Elements(Mei + "verse").Single(); // not birled: its letter sits on the same line as the birled letter
        Assert.Equal("D", second.Value);
        Assert.Equal("2", (string?)second.Attribute("n"));
    }

    [Fact]
    public void No_letters_variant_has_no_birl_text()
    {
        var doc = Doc("& 4_4 brl C_4 D_4 !t", new MeiOptions { Letters = false });
        Assert.Empty(doc.Descendants(Mei + "verse"));
        Assert.DoesNotContain("birl", doc.ToString());
    }

    [Fact]
    public void Tied_second_note_gets_its_own_letter()
    {
        var doc = Doc("& 4_4 ^ts F_2 F_4 ^te !t");
        Assert.Equal(["F", "F"], doc.Descendants(Mei + "rend").Select(r => r.Value));
    }

    [Fact]
    public void Encoded_breaks_option_controls_system_breaks()
    {
        const string body = "& 4_4 C_4 !t D_4 !t";
        Assert.Equal(2, Doc(body, new MeiOptions { EncodedBreaks = true }).Descendants(Mei + "sb").Count());
        Assert.Empty(Doc(body, new MeiOptions { EncodedBreaks = false }).Descendants(Mei + "sb"));
    }

    [Fact]
    public void Output_starts_with_a_utf8_xml_declaration()
    {
        var xml = MeiWriter.Write(BwwFixtures.Tune("& 4_4 C_4 !t"));
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", xml);
    }
}
