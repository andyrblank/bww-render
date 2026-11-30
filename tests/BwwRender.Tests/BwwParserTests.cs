using BwwRender;

namespace BwwRender.Tests;

public class BwwParserTests
{
    [Theory]
    [MemberData(nameof(BwwFixtures.AllNames), MemberType = typeof(BwwFixtures))]
    public void Fixture_parses_with_no_diagnostics(string name)
    {
        var result = BwwParser.Parse(BwwFixtures.Text(name));
        Assert.Empty(result.Diagnostics);
        Assert.NotEmpty(result.Tune.Measures);
    }

    [Fact]
    public void Header_lines_set_title_type_composer_and_footer()
    {
        var t = BwwParser.Parse("""
            "My Tune",(T,L,0,0,Times New Roman,16,700,0,0,18,0,0,0)
            "March",(Y,C,0,0,Times New Roman,14,400,0,0,18,0,0,0)
            "A. Piper",(M,R,0,0,Times New Roman,14,400,0,0,18,0,0,0)
            "A pipe band",(F,R,0,0,Times New Roman,10,400,0,0,18,0,0,0)
            & 4_4 C_4 !t
            """).Tune;
        Assert.Equal("My Tune", t.Title);
        Assert.Equal("March", t.TuneType);
        Assert.Equal("A. Piper", t.Composer);
        Assert.Equal("A pipe band", t.Footer);
    }

    [Fact]
    public void Machinery_header_lines_are_skipped_without_diagnostics()
    {
        var r = BwwParser.Parse("""
            Bagpipe Reader:1.0
            MIDINoteMappings,(2,1,0,0)
            FrequencyMappings,(1,2,3)
            InstrumentMappings,(1,2)
            GracenoteDurations,(20,40)
            FontSizes,(90,100)
            TuneFormat,(1,0)
            TuneTempo,80
            & 4_4 C_4 !t
            """);
        Assert.Empty(r.Diagnostics);
        Assert.Single(r.Tune.Notes);
    }

    [Fact]
    public void Key_and_time_signature_are_read_from_the_first_staff()
    {
        var t = BwwFixtures.Tune("& sharpf sharpc 6_8 C_8 ! & sharpf sharpc C_8 !t");
        Assert.Equal(2, t.KeySharps);
        Assert.Equal(new BwwMeter(6, 8), t.Meter);
    }

    [Fact]
    public void Lowercase_c_is_common_time()
    {
        var result = BwwParser.Parse("& c C_4 LA_4 B_4 C_4 !t");

        Assert.Empty(result.Diagnostics);
        Assert.Equal(new BwwMeter(4, 4), result.Tune.Meter);
    }

    [Fact]
    public void Segno_and_coda_navigation_marks_are_accepted()
    {
        var result = BwwParser.Parse("& 4_4 C_4 !t segno dalsegno dacapoalcoda coda");

        Assert.Empty(result.Diagnostics);
        Assert.Single(result.Tune.Notes);
    }

    [Fact]
    public void Tune_without_key_signature_has_zero_sharps_and_defaults_to_four_four()
    {
        var t = BwwFixtures.Tune("& C_4 !t");
        Assert.Equal(0, t.KeySharps);
        Assert.Equal(new BwwMeter(4, 4), t.Meter);
    }

    [Theory]
    [InlineData("LG_4", "LG", 4, BeamMark.None)]
    [InlineData("LA_2", "LA", 2, BeamMark.None)]
    [InlineData("B_1", "B", 1, BeamMark.None)]
    [InlineData("Dr_8", "D", 8, BeamMark.Right)]
    [InlineData("El_16", "E", 16, BeamMark.Left)]
    [InlineData("F_32", "F", 32, BeamMark.None)]
    [InlineData("HGr_8", "HG", 8, BeamMark.Right)]
    [InlineData("HAl_8", "HA", 8, BeamMark.Left)]
    [InlineData("C_4", "C", 4, BeamMark.None)]
    public void Note_token_gives_pitch_duration_and_beam(string token, string pitch, int dur, BeamMark beam)
    {
        var n = BwwFixtures.Note(token);
        Assert.Equal(pitch, n.Pitch);
        Assert.Equal(dur, n.Duration);
        Assert.Equal(beam, n.Beam);
    }

    [Fact]
    public void Note_ids_run_from_n1_and_record_line_and_column()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 D_4\n  E_4 F_4 !t");
        var notes = t.Notes.ToList();
        Assert.Equal(["n1", "n2", "n3", "n4"], notes.Select(n => n.Id));
        Assert.Equal(1, notes[0].Line);
        Assert.Equal(7, notes[0].Column);
        Assert.Equal(2, notes[2].Line);
        Assert.Equal(3, notes[2].Column);
    }

    [Fact]
    public void Single_and_double_dots_lengthen_the_note()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 'c D_4 ''d E_4 !t");
        var n = t.Notes.ToList();
        Assert.Equal(1, n[0].Dots);
        Assert.Equal(1.5, n[0].Beats);
        Assert.Equal(2, n[1].Dots);
        Assert.Equal(1.75, n[1].Beats);
        Assert.Equal(0, n[2].Dots);
        Assert.Equal(1.0, n[2].Beats);
    }

    [Fact]
    public void Dot_with_no_note_before_it_is_a_diagnostic()
    {
        var r = BwwParser.Parse("& 4_4 'd C_4 !t");
        var d = Assert.Single(r.Diagnostics);
        Assert.Equal(1, d.Line);
        Assert.Equal(7, d.Column);
        Assert.Contains("dot", d.Message);
    }

    [Fact]
    public void Gracenote_tokens_attach_to_the_following_note_and_accumulate()
    {
        var n = BwwFixtures.Note("gg strlg D_4");
        Assert.Equal(["HG", "LG"], n.Graces);
        Assert.Equal(["gg", "strlg"], n.EmbellishmentNames);
        Assert.Equal("D", n.Pitch);
    }

    [Fact]
    public void Gracenotes_do_not_leak_onto_the_next_note()
    {
        var notes = BwwFixtures.Tune("& 4_4 thrd D_4 C_4 !t").Notes.ToList();
        Assert.Equal(["LG", "D", "C"], notes[0].Graces);
        Assert.Empty(notes[1].Graces);
    }

    [Fact]
    public void New_style_tie_marks_start_and_end()
    {
        var n = BwwFixtures.Tune("& 4_4 ^ts F_2 F_4 ^te !t").Notes.ToList();
        Assert.True(n[0].TieStart);
        Assert.False(n[0].TieEnd);
        Assert.False(n[1].TieStart);
        Assert.True(n[1].TieEnd);
    }

    [Fact]
    public void Old_style_tie_written_after_the_first_note_ties_to_the_next()
    {
        var n = BwwFixtures.Tune("& 4_4 F_2 ^tf F_4 E_4 !t").Notes.ToList();
        Assert.True(n[0].TieStart);
        Assert.True(n[1].TieEnd);
        Assert.False(n[2].TieEnd);
    }

    [Fact]
    public void Triplet_marks_flag_notes_and_shorten_them_to_two_thirds()
    {
        var n = BwwFixtures.Tune("& 4_4 ^3s C_8 D_8 E_8 ^3e F_4 !t").Notes.ToList();
        Assert.True(n[0].TupletStart);
        Assert.False(n[1].TupletStart);
        Assert.True(n[2].TupletEnd);
        Assert.All(n.Take(3), x => Assert.True(x.InTuplet));
        Assert.False(n[3].InTuplet);
        Assert.Equal(1.0, n.Take(3).Sum(x => x.Beats), 6);
    }

    [Fact]
    public void Plain_barline_closes_a_measure_and_numbers_run_from_one()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 D_4 E_4 F_4 ! LG_4 LA_4 B_4 C_4 !t");
        Assert.Equal([1, 2], t.Measures.Select(m => m.Number));
        Assert.Equal(RightBar.Single, t.Measures[0].RightBar);
        Assert.Equal(4, t.Measures[0].Notes.Count);
    }

    [Fact]
    public void Double_bar_and_final_bar_are_recorded()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 !! D_4 !! E_4 !I");
        Assert.Equal([RightBar.Double, RightBar.Double, RightBar.End], t.Measures.Select(m => m.RightBar));
    }

    [Theory]
    [InlineData("& 4_4 C_4 D_4 E_4 F_4 ! ''!I", RightBar.RepeatEnd)]
    [InlineData("& 4_4 C_4 D_4 E_4 F_4 ! !I", RightBar.End)]
    [InlineData("& 4_4 C_4 D_4 E_4 F_4 ! !!", RightBar.Double)]
    public void Barline_after_an_empty_bar_upgrades_the_previous_bars_right_barline(string source, RightBar expected)
    {
        var t = BwwFixtures.Tune(source);
        Assert.Single(t.Measures);
        Assert.Equal(expected, t.Measures[0].RightBar);
    }

    [Fact]
    public void Repeat_start_and_end_barlines_are_recorded()
    {
        var t = BwwFixtures.Tune("& 4_4 I!'' C_4 ! D_4 ''!I E_4 !I");
        Assert.Equal(LeftBar.RepeatStart, t.Measures[0].LeftBar);
        Assert.Equal(RightBar.RepeatEnd, t.Measures[1].RightBar);
        Assert.Equal(LeftBar.None, t.Measures[1].LeftBar);
    }

    [Fact]
    public void Repeat_start_can_be_joined_to_the_next_embellishment()
    {
        var result = BwwParser.Parse("& 4_4 I!''gg LG_4 LA_4 B_4 C_4 !t");

        Assert.Empty(result.Diagnostics);
        Assert.Equal(LeftBar.RepeatStart, result.Tune.Measures[0].LeftBar);
        Assert.Equal(["HG"], result.Tune.Notes.First().Graces);
    }

    [Theory]
    [InlineData("^2s", "^2e", 2, 3)]
    [InlineData("^3s", "^3e", 3, 2)]
    [InlineData("^43s", "^43e", 4, 3)]
    [InlineData("^46s", "^46e", 4, 6)]
    [InlineData("^53s", "^53e", 5, 3)]
    [InlineData("^54s", "^54e", 5, 4)]
    [InlineData("^64s", "^64e", 6, 4)]
    [InlineData("^74s", "^74e", 7, 4)]
    [InlineData("^76s", "^76e", 7, 6)]
    public void Irregular_group_tokens_preserve_the_written_and_played_note_counts(
        string start, string end, int visible, int played)
    {
        string[] pitches = ["LG", "LA", "B", "C", "D", "E", "F", "HG", "HA"];
        var notes = string.Join(' ', pitches.Take(visible).Select(pitch => $"{pitch}_8"));
        var result = BwwParser.Parse($"& 4_4 {start} {notes} {end} !t");

        Assert.Empty(result.Diagnostics);
        Assert.Equal(visible, result.Tune.Notes.Count());
        Assert.Equal(played / 2.0, result.Tune.Notes.Sum(note => note.Beats), 6);
    }

    [Fact]
    public void Whole_rest_legacy_alias_is_a_full_bar_rest()
    {
        var result = BwwParser.Parse("& 4_4 wrst !t");

        Assert.Empty(result.Diagnostics);
        var measure = Assert.Single(result.Tune.Measures);
        Assert.Equal([1], measure.TrailingRests);
        Assert.Equal(4, measure.Beats);
    }

    [Fact]
    public void Catalog_half_rest_alias_counts_as_two_beats()
    {
        var result = BwwParser.Parse("& 4_4 LA_2 hrst !t");

        Assert.Empty(result.Diagnostics);
        var measure = Assert.Single(result.Tune.Measures);
        Assert.Equal([2], measure.TrailingRests);
        Assert.Equal(4, measure.Beats);
    }

    [Fact]
    public void Catalog_c_natural_alias_is_display_only()
    {
        var result = BwwParser.Parse("& 4_4 cnat C_4 !t");

        Assert.Empty(result.Diagnostics);
        Assert.Equal("C", Assert.Single(result.Tune.Notes).Pitch);
    }

    [Fact]
    public void Flat_accidental_tokens_are_accepted_as_display_only()
    {
        var result = BwwParser.Parse("& 4_4 flatc C_4 !t");

        Assert.Empty(result.Diagnostics);
        Assert.Equal("C", Assert.Single(result.Tune.Notes).Pitch);
    }

    [Fact]
    public void Light_repeat_start_token_is_also_a_repeat_start()
    {
        var t = BwwFixtures.Tune("& 4_4 I! C_4 ! D_4 ''!I");
        Assert.Equal(LeftBar.RepeatStart, t.Measures[0].LeftBar);
    }

    [Fact]
    public void First_and_second_endings_are_assigned_until_closed()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 ! '1 D_4 ! E_4 _' ''!I '2 F_4 ! LG_4 _' !I");
        Assert.Equal([null, 1, 1, 2, 2], t.Measures.Select(m => m.Ending));
    }

    [Fact]
    public void New_staff_after_a_closed_bar_is_a_system_break()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 ! D_4 !\n& E_4 ! F_4 !t");
        Assert.Equal([false, true, false, true], t.Measures.Select(m => m.SystemBreakAfter));
    }

    [Fact]
    public void Line_break_barline_marks_a_system_break()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 !t D_4 !t");
        Assert.True(t.Measures[0].SystemBreakAfter);
    }

    [Fact]
    public void Unknown_token_is_reported_with_line_and_column_and_not_silently_dropped()
    {
        var r = BwwParser.Parse("& 4_4 C_4 !\n  D_4 bogusnote E_4 !t");
        var d = Assert.Single(r.Diagnostics);
        Assert.Equal(2, d.Line);
        Assert.Equal(7, d.Column);
        Assert.Contains("bogusnote", d.Message);
        Assert.Equal(3, r.Tune.Notes.Count());
    }

    [Fact]
    public void Leading_byte_order_mark_is_ignored()
    {
        var r = BwwParser.Parse("﻿\"T\",(T,L,0)\n& 4_4 C_4 !t");
        Assert.Empty(r.Diagnostics);
        Assert.Equal("T", r.Tune.Title);
    }

    [Fact]
    public void Auld_lang_syne_has_expected_structure()
    {
        var t = BwwFixtures.Load("auld-lang-syne");
        Assert.Equal(11, t.Measures.Count);
        Assert.Equal(LeftBar.RepeatStart, t.Measures[0].LeftBar);
        Assert.Equal(RightBar.RepeatEnd, t.Measures[8].RightBar);
        Assert.Equal(RightBar.End, t.Measures[10].RightBar);
        Assert.Equal("Auld Lang Syne", t.Title);
        Assert.Equal("Slow March", t.TuneType);
        Assert.Equal("Traditional", t.Composer);
        Assert.Equal("Test fixture for bww-render (CC0)", t.Footer);
        Assert.Equal(2, t.KeySharps);
        Assert.Equal(70, t.Tempo);
        Assert.Equal([8, 9], t.Measures.Where(m => m.Ending == 1).Select(m => m.Number));
        Assert.Equal([10, 11], t.Measures.Where(m => m.Ending == 2).Select(m => m.Number));
    }
}
