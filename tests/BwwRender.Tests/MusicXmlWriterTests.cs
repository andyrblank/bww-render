using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using BwwRender;

namespace BwwRender.Tests;

public class MusicXmlWriterTests
{
    private static XDocument Xml(string xml) => XDocument.Parse(xml);

    private static XDocument Doc(BwwTune t, MusicXmlOptions? o = null) => Xml(MusicXmlWriter.Write(t, o));

    private static XDocument Doc(string body, MusicXmlOptions? o = null) => Doc(BwwFixtures.Tune(body), o);

    private static IEnumerable<XElement> Measures(XDocument d, int part = 0) =>
        d.Root!.Elements("part").ElementAt(part).Elements("measure");

    private static bool IsGrace(XElement n) => n.Element("grace") is not null;

    /// <summary>Melody notes and rests (everything but gracenotes), in order.</summary>
    private static List<XElement> Played(XDocument d, int part = 0) =>
        Measures(d, part).SelectMany(m => m.Elements("note")).Where(n => !IsGrace(n)).ToList();

    private static List<XElement> MelodyNotes(XDocument d) => Played(d).Where(n => n.Element("pitch") is not null).ToList();

    private static string Pitch(XElement n)
    {
        var p = n.Element("pitch")!;
        var alter = (int?)p.Element("alter") ?? 0;
        return (string)p.Element("step")! + (alter == 1 ? "#" : alter == -1 ? "b" : "") + (string)p.Element("octave")!;
    }

    private static int Divisions(XDocument d) => (int)d.Descendants("divisions").First();

    /// <summary>Length in quarter-note beats.</summary>
    private static double Beats(XDocument d, XElement n) => (double)n.Element("duration")! / Divisions(d);

    private static readonly Dictionary<string, string> NamePitch = new()
    {
        ["LG"] = "G4", ["LA"] = "A4", ["B"] = "B4", ["C"] = "C5", ["D"] = "D5", ["E"] = "E5", ["F"] = "F5", ["HG"] = "G5", ["HA"] = "A5",
    };

    private static string KeyedPitch(string pitch, int sharps) =>
        "fcgdaeb"[..Math.Min(sharps, 7)].Contains(char.ToLowerInvariant(pitch[0])) ? pitch[0] + "#" + pitch[1] : pitch;

    // --- shape ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Root_is_score_partwise_4_0_with_one_part()
    {
        var d = Doc(BwwFixtures.Load("amazing-grace"));
        Assert.Equal("score-partwise", d.Root!.Name.LocalName);
        Assert.Equal("4.0", (string?)d.Root.Attribute("version"));
        Assert.Single(d.Root.Elements("part"));
        Assert.Single(d.Root.Element("part-list")!.Elements("score-part"));
        Assert.Equal("P1", (string?)d.Root.Element("part")!.Attribute("id"));
        Assert.Equal("P1", (string?)d.Root.Element("part-list")!.Element("score-part")!.Attribute("id"));
    }

    // --- pitches and durations -----------------------------------------------------------------------------------

    [Fact]
    public void Simple_march_has_the_pitches_and_durations_of_the_bww()
    {
        var march = BwwParser.Parse(File.ReadAllText(TestPaths.Fixture("spec", "march-2-4.bww"))).Tune;
        var d = Doc(march);
        var notes = MelodyNotes(d);
        var bww = march.Notes.ToList();
        Assert.Equal(bww.Count, notes.Count);
        for (var i = 0; i < bww.Count; i++)
        {
            Assert.Equal(KeyedPitch(NamePitch[bww[i].Pitch], march.KeySharps), Pitch(notes[i]));
            Assert.Equal(bww[i].Beats, Beats(d, notes[i]), 6);
        }

        Assert.Equal(2, (int)d.Descendants("fifths").First());
        Assert.Equal("2", (string?)d.Descendants("beats").First());
        Assert.Equal("4", (string?)d.Descendants("beat-type").First());
        Assert.Equal("G", (string?)d.Descendants("clef").First().Element("sign"));
        Assert.Equal("2", (string?)d.Descendants("clef").First().Element("line"));
    }

    [Fact]
    public void Written_notes_are_in_the_bagpipe_scale_from_low_g_to_high_a()
    {
        var d = Doc("& 4_4 LG_8 LA_8 B_8 C_8 D_8 E_8 F_8 HG_8 !t");
        Assert.Equal(["G4", "A4", "B4", "C5", "D5", "E5", "F5", "G5"], MelodyNotes(d).Select(Pitch));
        d = Doc("& 4_4 HA_4 !t");
        Assert.Equal(["A5"], MelodyNotes(d).Select(Pitch));
    }

    [Fact]
    public void Key_of_two_sharps_raises_f_and_c_and_a_written_natural_cancels_it()
    {
        var d = Doc("& sharpf sharpc 4_4 F_4 C_4 E_4 naturalf F_4 !t");
        var notes = MelodyNotes(d);
        Assert.Equal(["F#5", "C#5", "E5", "F5"], notes.Select(Pitch));
        Assert.Equal("natural", (string?)notes[3].Element("accidental"));
        Assert.Null(notes[0].Element("accidental"));
    }

    [Fact]
    public void Dotted_and_cut_rhythms_have_dots_types_and_durations()
    {
        var d = Doc("& 2_4 LA_8 'la B_16 C_4 'c D_16 !t");
        var notes = MelodyNotes(d);
        Assert.Equal(["eighth", "16th", "quarter", "16th"], notes.Select(n => (string)n.Element("type")!));
        Assert.Equal([1, 0, 1, 0], notes.Select(n => n.Elements("dot").Count()));
        Assert.Equal(0.75, Beats(d, notes[0]), 6);
        Assert.Equal(0.25, Beats(d, notes[1]), 6);
        Assert.Equal(1.5, Beats(d, notes[2]), 6);
        Assert.Equal(0.25, Beats(d, notes[3]), 6);
    }

    [Fact]
    public void Double_dot_and_32nd_notes_are_whole_numbers_of_divisions()
    {
        var d = Doc("& 4_4 LA_4 ''la B_32 C_32 D_32 E_32 F_8 !t");
        var notes = MelodyNotes(d);
        Assert.Equal(2, notes[0].Elements("dot").Count());
        Assert.Equal(1.75, Beats(d, notes[0]), 6);
        Assert.Equal("32nd", (string?)notes[1].Element("type"));
        Assert.Equal(0.125, Beats(d, notes[1]), 6);
        Assert.All(d.Descendants("duration"), x => Assert.True((int)x > 0));
    }

    [Fact]
    public void Rests_are_written_with_their_durations()
    {
        var d = Doc("& 4_4 LA_4 REST_4 B_4 REST_8 C_8 !t");
        var played = Played(d);
        Assert.Equal(5, played.Count);
        Assert.NotNull(played[1].Element("rest"));
        Assert.Equal(1.0, Beats(d, played[1]), 6);
        Assert.NotNull(played[3].Element("rest"));
        Assert.Equal(0.5, Beats(d, played[3]), 6);
    }

    [Fact]
    public void Triplet_has_time_modification_and_tuplet_marks()
    {
        var d = Doc("& 4_4 ^3s C_8 D_8 E_8 ^3e F_4 !t");
        var notes = MelodyNotes(d);
        for (var i = 0; i < 3; i++)
        {
            var tm = notes[i].Element("time-modification")!;
            Assert.Equal("3", (string?)tm.Element("actual-notes"));
            Assert.Equal("2", (string?)tm.Element("normal-notes"));
            Assert.Equal("eighth", (string?)notes[i].Element("type"));
            Assert.Equal(1.0 / 3, Beats(d, notes[i]), 6);
        }

        Assert.Null(notes[3].Element("time-modification"));
        Assert.Equal("start", (string?)notes[0].Descendants("tuplet").Single().Attribute("type"));
        Assert.Equal("stop", (string?)notes[2].Descendants("tuplet").Single().Attribute("type"));
        Assert.Empty(notes[1].Descendants("tuplet"));
        Assert.Equal(1.0, notes.Take(3).Sum(n => Beats(d, n)), 6);
    }

    [Fact]
    public void Divisions_hold_every_length_in_the_tune()
    {
        var d = Doc("& 4_4 ^3s C_32 ''c D_32 E_32 ^3e F_4 !t");
        foreach (var n in Played(d))
        {
            var units = Beats(d, n) * Divisions(d);
            Assert.Equal(Math.Round(units), units, 9);
        }
    }

    // --- gracenotes ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("gg LA_4")]
    [InlineData("thrd D_4")]
    [InlineData("gstd D_4")]
    [InlineData("grp D_4")]
    [InlineData("dblg HG_4")]
    [InlineData("pella E_4")]
    public void Gracenotes_are_grace_notes_matching_the_timeline(string body)
    {
        var tune = BwwFixtures.Tune("& 4_4 " + body + " B_4 !t");
        var d = Doc(tune);
        var expected = Timeline.Build(tune).Events[0].G;
        Assert.NotEmpty(expected);
        var all = Measures(d).SelectMany(m => m.Elements("note")).ToList();
        var graces = all.TakeWhile(IsGrace).ToList();
        Assert.Equal(expected.Select(g => NamePitch[g]), graces.Select(Pitch));
        Assert.All(graces, g =>
        {
            Assert.Equal("up", (string?)g.Element("stem"));
            Assert.Equal("32nd", (string?)g.Element("type"));
            Assert.Null(g.Element("duration"));
        });
        Assert.False(IsGrace(all[graces.Count])); // they come directly before their melody note
    }

    [Fact]
    public void A_single_gracenote_is_slashed_and_several_are_beamed_together_without_a_slash()
    {
        var d = Doc("& 4_4 gg LA_4 thrd D_4 !t");
        var all = Measures(d).SelectMany(m => m.Elements("note")).ToList();
        var single = all[0];
        Assert.Equal("yes", (string?)single.Element("grace")!.Attribute("slash"));
        Assert.Empty(single.Elements("beam"));
        var group = all.Skip(2).TakeWhile(IsGrace).ToList();
        Assert.Equal(3, group.Count);
        Assert.All(group, g => Assert.Null(g.Element("grace")!.Attribute("slash")));
        foreach (var level in new[] { "1", "2", "3" })
        {
            Assert.Equal(["begin", "continue", "end"],
                group.Select(g => (string)g.Elements("beam").First(b => (string?)b.Attribute("number") == level)));
        }
    }

    // --- beams, ties, fermatas -----------------------------------------------------------------------------------

    [Fact]
    public void Beams_follow_the_bww_beam_marks_and_sixteenths_get_a_second_level()
    {
        var d = Doc("& 2_4 LAr_8 'la Bl_16 Cr_8 Dl_8 E_4 !t");
        var notes = MelodyNotes(d);
        static string BeamOf(XElement n, int level) =>
            (string?)n.Elements("beam").FirstOrDefault(b => (int?)b.Attribute("number") == level) ?? "";
        Assert.Equal("begin", BeamOf(notes[0], 1));
        Assert.Equal("end", BeamOf(notes[1], 1));
        Assert.Equal("backward hook", BeamOf(notes[1], 2));
        Assert.Equal("begin", BeamOf(notes[2], 1));
        Assert.Equal("end", BeamOf(notes[3], 1));
        Assert.Empty(notes[4].Elements("beam"));
        Assert.Equal("down", (string?)notes[0].Element("stem"));
    }

    [Fact]
    public void Tie_is_written_as_tie_and_tied_pairs()
    {
        var d = Doc("& 4_4 ^ts F_2 F_4 ^te C_4 !t");
        var notes = MelodyNotes(d);
        Assert.Equal("start", (string?)notes[0].Element("tie")!.Attribute("type"));
        Assert.Equal("start", (string?)notes[0].Descendants("tied").Single().Attribute("type"));
        Assert.Equal("stop", (string?)notes[1].Element("tie")!.Attribute("type"));
        Assert.Equal("stop", (string?)notes[1].Descendants("tied").Single().Attribute("type"));
        Assert.Null(notes[2].Element("tie"));
    }

    [Fact]
    public void Tie_mark_over_different_pitches_is_a_slur()
    {
        var d = Doc("& 4_4 ^ts F_2 E_4 ^te C_4 !t");
        var notes = MelodyNotes(d);
        Assert.Equal("start", (string?)notes[0].Descendants("slur").Single().Attribute("type"));
        Assert.Equal("stop", (string?)notes[1].Descendants("slur").Single().Attribute("type"));
        Assert.Null(notes[0].Element("tie"));
    }

    [Fact]
    public void Fermata_is_written_on_its_note()
    {
        var d = Doc("& 4_4 C_4 D_2 fermatd !t");
        var notes = MelodyNotes(d);
        Assert.Equal(1, notes.Sum(n => n.Descendants("fermata").Count()));
        Assert.Single(notes[1].Descendants("fermata"));
    }

    // --- meters, repeats, endings --------------------------------------------------------------------------------

    [Fact]
    public void Meter_change_in_the_middle_is_written_in_that_measure()
    {
        var d = Doc("& 4_4 C_4 C_4 C_4 C_4 ! 3_4 D_4 D_4 D_4 ! 3_4 E_4 E_4 E_4 !t");
        var ms = Measures(d).ToList();
        Assert.Equal(3, ms.Count);
        Assert.Equal("4", (string?)ms[0].Descendants("beats").Single());
        Assert.Equal("3", (string?)ms[1].Descendants("beats").Single());
        Assert.Equal("4", (string?)ms[1].Descendants("beat-type").Single());
        Assert.Empty(ms[2].Descendants("time")); // the same meter again is not a change
    }

    [Fact]
    public void Common_and_cut_time_use_the_symbol()
    {
        Assert.Equal("common", (string?)Doc("& C C_4 C_4 C_4 C_4 !t").Descendants("time").First().Attribute("symbol"));
        Assert.Equal("cut", (string?)Doc("& C_ C_4 C_4 !t").Descendants("time").First().Attribute("symbol"));
    }

    [Fact]
    public void Repeats_and_endings_become_barlines()
    {
        var tune = BwwFixtures.Load("auld-lang-syne");
        var ms = Measures(Doc(tune)).ToList();
        var bww = tune.Measures;
        Assert.Equal(bww.Count, ms.Count);

        static XElement Left(XElement m) => m.Elements("barline").Single(b => (string?)b.Attribute("location") == "left");
        static XElement Right(XElement m) => m.Elements("barline").Single(b => (string?)b.Attribute("location") == "right");

        Assert.Equal("forward", (string?)Left(ms[0]).Element("repeat")!.Attribute("direction"));

        var first = Enumerable.Range(0, bww.Count).Where(i => bww[i].Ending == 1).ToList();
        var second = Enumerable.Range(0, bww.Count).Where(i => bww[i].Ending == 2).ToList();
        Assert.NotEmpty(first);
        Assert.NotEmpty(second);

        var start1 = Left(ms[first[0]]).Element("ending")!;
        Assert.Equal("1", (string?)start1.Attribute("number"));
        Assert.Equal("start", (string?)start1.Attribute("type"));
        var end1 = Right(ms[first[^1]]);
        Assert.Equal("1", (string?)end1.Element("ending")!.Attribute("number"));
        Assert.Equal("stop", (string?)end1.Element("ending")!.Attribute("type"));
        Assert.Equal("backward", (string?)end1.Element("repeat")!.Attribute("direction"));

        var start2 = Left(ms[second[0]]).Element("ending")!;
        Assert.Equal("2", (string?)start2.Attribute("number"));
        Assert.Equal("start", (string?)start2.Attribute("type"));
        var end2 = Right(ms[second[^1]]).Element("ending")!;
        Assert.Equal("2", (string?)end2.Attribute("number"));
        Assert.Equal("discontinue", (string?)end2.Attribute("type"));
    }

    [Fact]
    public void Barline_styles_for_double_and_final_bars()
    {
        var d = Doc("& 4_4 C_4 C_4 C_4 C_4 !! D_4 D_4 D_4 D_4 !I");
        var ms = Measures(d).ToList();
        Assert.Equal("light-light", (string?)ms[0].Elements("barline").Single().Element("bar-style"));
        Assert.Equal("light-heavy", (string?)ms[1].Elements("barline").Single().Element("bar-style"));
    }

    [Fact]
    public void A_repeat_end_with_no_repeat_start_is_still_a_backward_repeat()
    {
        var d = Doc(BwwFixtures.Load("barren-rocks-of-aden"));
        var repeats = Measures(d).SelectMany(m => m.Elements("barline")).Select(b => (string?)b.Element("repeat")?.Attribute("direction")).ToList();
        Assert.Contains("backward", repeats);
        Assert.DoesNotContain("forward", repeats);
    }

    [Fact]
    public void A_short_first_bar_is_an_implicit_pickup_numbered_zero()
    {
        var d = Doc(BwwFixtures.Load("amazing-grace"));
        var ms = Measures(d).ToList();
        Assert.Equal("0", (string?)ms[0].Attribute("number"));
        Assert.Equal("yes", (string?)ms[0].Attribute("implicit"));
        Assert.Equal("1", (string?)ms[1].Attribute("number"));
        Assert.Null(ms[1].Attribute("implicit"));
    }

    // --- metadata ------------------------------------------------------------------------------------------------

    [Fact]
    public void Title_composer_and_tune_type_are_written()
    {
        var d = Doc(BwwFixtures.Load("auld-lang-syne"));
        Assert.Equal("Auld Lang Syne", (string?)d.Root!.Element("work")!.Element("work-title"));
        Assert.Equal("Auld Lang Syne", (string?)d.Root.Element("movement-title"));
        var composer = d.Root.Element("identification")!.Elements("creator").Single();
        Assert.Equal("composer", (string?)composer.Attribute("type"));
        Assert.Equal("Traditional", (string?)composer);
        var field = d.Root.Element("identification")!.Element("miscellaneous")!.Elements("miscellaneous-field").Single();
        Assert.Equal("tune-type", (string?)field.Attribute("name"));
        Assert.Equal("Slow March", (string?)field);
        Assert.Contains("bww-render", (string?)d.Root.Element("identification")!.Element("encoding")!.Element("software"));
    }

    [Fact]
    public void Missing_composer_and_type_are_left_out_and_text_is_escaped()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 !t");
        t.Title = "<b>Tune</b> & more";
        var xml = MusicXmlWriter.Write(t);
        Assert.DoesNotContain("<b>", xml);
        var d = Xml(xml);
        Assert.Equal("<b>Tune</b> & more", (string?)d.Root!.Element("work")!.Element("work-title"));
        Assert.Empty(d.Descendants("creator"));
        Assert.Empty(d.Descendants("miscellaneous"));
    }

    [Fact]
    public void Options_override_title_and_composer()
    {
        var d = Doc(BwwFixtures.Load("auld-lang-syne"), new MusicXmlOptions { Title = "Other", Composer = "Me" });
        Assert.Equal("Other", (string?)d.Root!.Element("work")!.Element("work-title"));
        Assert.Equal("Me", (string?)d.Root.Element("identification")!.Element("creator"));
    }

    [Fact]
    public void There_are_no_letters_in_the_musicxml()
    {
        var d = Doc(BwwFixtures.Load("auld-lang-syne"));
        Assert.Empty(d.Descendants("lyric"));
        var words = d.Descendants("words").Select(w => (string)w).ToList();
        Assert.DoesNotContain("DT", words);
        Assert.DoesNotContain("DS", words);
        Assert.DoesNotContain("HG", words);
    }

    // --- several sources, several parts --------------------------------------------------------------------------

    [Fact]
    public void Several_sources_follow_one_another_in_one_part_with_a_double_bar_between()
    {
        var a = BwwFixtures.Tune("& 4_4 C_4 C_4 C_4 C_4 !I");
        var b = BwwFixtures.Tune("& 6_8 D_8 D_8 D_8 D_8 D_8 D_8 !I");
        a.Title = "First";
        b.Title = "Second";
        var d = Xml(MusicXmlWriter.Write([a, b]));
        Assert.Single(d.Root!.Elements("part"));
        var ms = Measures(d).ToList();
        Assert.Equal(2, ms.Count);
        Assert.Equal(["C5", "C5", "C5", "C5", "D5", "D5", "D5", "D5", "D5", "D5"], MelodyNotes(d).Select(Pitch));
        Assert.Equal("light-light", (string?)ms[0].Elements("barline").Single().Element("bar-style"));
        Assert.Equal("6", (string?)ms[1].Descendants("beats").Single());
        Assert.Equal("8", (string?)ms[1].Descendants("beat-type").Single());
        Assert.Equal("First", (string?)d.Root.Element("work")!.Element("work-title"));
        Assert.Equal(["1", "2"], ms.Select(m => (string)m.Attribute("number")!));
    }

    [Fact]
    public void Several_sources_repeat_the_key_only_when_it_changes()
    {
        var a = BwwFixtures.Tune("& sharpf sharpc 4_4 C_4 C_4 C_4 C_4 !t");
        var b = BwwFixtures.Tune("& sharpf sharpc 4_4 D_4 D_4 D_4 D_4 !t");
        var c = BwwFixtures.Tune("& 4_4 E_4 E_4 E_4 E_4 !t");
        var d = Xml(MusicXmlWriter.Write([a, b, c]));
        var ms = Measures(d).ToList();
        Assert.Empty(ms[1].Descendants("key"));
        Assert.Equal("0", (string?)ms[2].Descendants("fifths").Single());
        Assert.Equal("E5", Pitch(MelodyNotes(d).Last()));
    }

    [Fact]
    public void A_repeat_at_the_end_of_a_source_is_kept_between_sources()
    {
        var a = BwwFixtures.Tune("& 4_4 C_4 C_4 C_4 C_4 !t");
        a.Measures[0].RightBar = RightBar.RepeatEnd;
        var b = BwwFixtures.Tune("& 4_4 D_4 D_4 D_4 D_4 !t");
        var d = Xml(MusicXmlWriter.Write([a, b]));
        Assert.Equal("backward", (string?)Measures(d).First().Descendants("repeat").Single().Attribute("direction"));
    }

    [Fact]
    public void Score_writes_each_part_as_its_own_score_part_and_parts_may_differ_in_length()
    {
        var melody = BwwFixtures.Tune("& 4_4 C_4 C_4 C_4 C_4 ! D_4 D_4 D_4 D_4 !t");
        var harmony = BwwFixtures.Tune("& 4_4 E_4 E_4 E_4 E_4 !t");
        var d = Xml(MusicXmlWriter.WriteScore([new MusicXmlPart("Melody", [melody]), new MusicXmlPart("Harmony", [harmony])]));
        var sp = d.Root!.Element("part-list")!.Elements("score-part").ToList();
        Assert.Equal(["P1", "P2"], sp.Select(s => (string)s.Attribute("id")!));
        Assert.Equal(["Melody", "Harmony"], sp.Select(s => (string)s.Element("part-name")!));
        var parts = d.Root.Elements("part").ToList();
        Assert.Equal(["P1", "P2"], parts.Select(p => (string)p.Attribute("id")!));
        Assert.Equal(2, parts[0].Elements("measure").Count());
        Assert.Single(parts[1].Elements("measure"));
        Assert.Equal(["C5", "C5", "C5", "C5", "D5", "D5", "D5", "D5"], parts[0].Descendants("note").Select(Pitch));
        Assert.Equal(["E5", "E5", "E5", "E5"], parts[1].Descendants("note").Select(Pitch));
        Assert.All(parts, p => Assert.Single(p.Elements("measure").First().Elements("attributes")));
    }

    [Fact]
    public void Score_takes_title_and_composer_from_the_first_part_unless_given()
    {
        var a = BwwFixtures.Load("auld-lang-syne");
        var b = BwwFixtures.Load("amazing-grace");
        var d = Xml(MusicXmlWriter.WriteScore([new MusicXmlPart("One", [a]), new MusicXmlPart("Two", [b])]));
        Assert.Equal("Auld Lang Syne", (string?)d.Root!.Element("work")!.Element("work-title"));
        d = Xml(MusicXmlWriter.WriteScore([new MusicXmlPart("One", [a])], new MusicXmlOptions { Title = "Set" }));
        Assert.Equal("Set", (string?)d.Root!.Element("work")!.Element("work-title"));
    }

    // --- every fixture -------------------------------------------------------------------------------------------

    public static IEnumerable<object[]> AllFixtureFiles() =>
        TestPaths.FixtureFolders.SelectMany(f => TestPaths.FixtureFiles(f)).Select(p => new object[] { p });

    private static BwwTune Load(string path) => BwwParser.Parse(BwwText.Decode(File.ReadAllBytes(path), out _)!).Tune;

    [Theory]
    [MemberData(nameof(AllFixtureFiles))]
    public void Every_fixture_gives_well_formed_musicxml_with_every_bar_and_note(string path)
    {
        var tune = Load(path);
        var d = Xml(MusicXmlWriter.Write(tune));
        Assert.Equal("score-partwise", d.Root!.Name.LocalName);
        Assert.Equal(tune.Measures.Count, Measures(d).Count());
        Assert.Equal(tune.Notes.Count(), MelodyNotes(d).Count);
        Assert.Equal(tune.Notes.Sum(n => n.Graces.Count), Measures(d).SelectMany(m => m.Elements("note")).Count(IsGrace));
        Assert.All(d.Descendants("duration"), x => Assert.True((int)x > 0));
        var bww = tune.Measures.Select(m => Math.Round(m.Beats, 4)).ToList();
        var xml = Measures(d).Select(m => Math.Round(m.Elements("note").Where(n => !IsGrace(n)).Sum(n => Beats(d, n)), 4)).ToList();
        Assert.Equal(bww, xml);
    }

    // --- XSD -----------------------------------------------------------------------------------------------------

    private sealed class LocalXsdResolver(string folder) : XmlResolver
    {
        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            var local = Path.Combine(folder, Path.GetFileName(absoluteUri.LocalPath));
            return File.Exists(local) ? File.OpenRead(local) : null;
        }
    }

    [XsdFact]
    public void Every_fixture_validates_against_the_musicxml_4_xsd()
    {
        var xsd = TestPaths.Fixture("musicxml", "musicxml.xsd");
        var resolver = new LocalXsdResolver(Path.GetDirectoryName(xsd)!);
        var set = new XmlSchemaSet { XmlResolver = resolver };
        using (var r = XmlReader.Create(xsd, new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = resolver }))
        {
            set.Add(null, r);
        }

        set.Compile();
        var problems = new List<string>();

        void Check(string xml, string name) =>
            XDocument.Parse(xml).Validate(set, (_, e) => problems.Add($"{name}: {e.Message}"));

        foreach (var path in TestPaths.FixtureFolders.SelectMany(f => TestPaths.FixtureFiles(f)))
        {
            Check(MusicXmlWriter.Write(Load(path)), Path.GetFileName(path));
        }

        var a = BwwFixtures.Load("auld-lang-syne");
        var b = BwwFixtures.Load("amazing-grace");
        Check(MusicXmlWriter.Write([a, b]), "several sources");
        Check(MusicXmlWriter.WriteScore([new MusicXmlPart("One", [a]), new MusicXmlPart("Two", [b])]), "score");
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems.Take(20)));
    }
}

/// <summary>Runs only when the MusicXML 4.0 schema is in <c>Fixtures/musicxml</c>.</summary>
internal sealed class XsdFactAttribute : FactAttribute
{
    public XsdFactAttribute()
    {
        if (!File.Exists(TestPaths.Fixture("musicxml", "musicxml.xsd")))
        {
            Skip = "No MusicXML 4.0 schema: put musicxml.xsd (with xml.xsd and xlink.xsd) in tests/BwwRender.Tests/Fixtures/musicxml/.";
        }
    }
}
