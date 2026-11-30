using BwwRender;

namespace BwwRender.Tests;

/// <summary>Notation found in the public catalog that the parser used to report.</summary>
public class BwwCoverageTests
{
    private static BwwParseResult P(string text) => BwwParser.Parse(text);

    [Fact]
    public void C_is_common_time()
    {
        var r = P("& C C_4 D_4 E_4 F_4 !t");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(new BwwMeter(4, 4), r.Tune.Meter);
    }

    [Fact]
    public void C_underscore_is_cut_time()
    {
        var r = P("& sharpf sharpc C_ I! C_2 D_2 !");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(new BwwMeter(2, 2), r.Tune.Meter);
        Assert.Equal(4, r.Tune.Meter.BeatsPerBar);
    }

    [Theory]
    [InlineData("'22", 2, "2 of 2")]
    [InlineData("'24", 2, "2 of 4")] // second of 4
    [InlineData("'224", 2, "2 of 2 & 4")] // second and fourth (the label BMW prints; G4)
    [InlineData("'23", 2, "2 of 3")] // second of 3
    [InlineData("'1", 1, "1.")]
    public void Ending_marks_name_the_times_they_are_played(string token, int ending, string label)
    {
        var r = P($"& 4_4 C_4 D_4 E_4 F_4 !\n{token} C_4 D_4 E_4 F_4 _' !t");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(ending, r.Tune.Measures[1].Ending);
        Assert.Equal(label, r.Tune.Measures[1].EndingLabel);
        Assert.Null(r.Tune.Measures[0].Ending);
    }

    [Fact]
    public void Dot_belongs_to_the_note_before_even_when_drawn_at_another_pitch()
    {
        var r = P("& 4_4 gg Fr_8 'e El_16 Dr_4 C_4 !t");
        Assert.Empty(r.Diagnostics);
        var f = r.Tune.Notes.First();
        Assert.Equal(1, f.Dots);
        Assert.Empty(BarCheck.Run(r.Tune));
    }

    [Fact]
    public void Dot_with_no_note_before_it_is_still_reported()
    {
        Assert.Single(P("& 4_4 'e C_4 !t").Diagnostics);
    }

    [Theory]
    [InlineData("fermatla")]
    [InlineData("fermate")]
    [InlineData("fermatb")]
    [InlineData("fermatd")]
    [InlineData("fermatha")]
    public void Fermata_changes_nothing(string token)
    {
        var withMark = P($"& 4_4 C_4 LA_4 {token} 'la E_4 !t");
        Assert.Empty(withMark.Diagnostics);
        Assert.Equal(3, withMark.Tune.Notes.Count());
        Assert.Equal(1, withMark.Tune.Notes.ElementAt(1).Dots);
    }

    [Theory]
    [InlineData("fine")]
    [InlineData("dacapoalfine")]
    public void Fine_and_da_capo_are_display_only(string token) =>
        Assert.Empty(P($"& 4_4 C_4 D_4 E_4 F_4 {token} !t").Diagnostics);

    [Theory]
    [InlineData("naturalc")]
    [InlineData("naturalf")]
    [InlineData("'do")]
    [InlineData("'si")]
    [InlineData("'bis")]
    [InlineData("'intro")]
    public void Display_only_marks_are_accepted(string token) =>
        Assert.Empty(P($"& 4_4 {token} C_4 D_4 E_4 F_4 !t").Diagnostics);

    [Fact]
    public void Barline_glued_to_an_embellishment_is_split()
    {
        var r = P("& 4_4 C_4 D_4 E_4 F_4 !gg C_4 D_4 E_4 F_4 !t");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(2, r.Tune.Measures.Count);
        Assert.Equal(["HG"], r.Tune.Notes.ElementAt(4).Graces);
    }

    [Fact]
    public void Repeat_end_with_a_staff_break_is_one_token()
    {
        var r = P("& I!'' C_4 D_4 E_4 F_4 ''!It\n& C_4 D_4 E_4 F_4 !t");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(RightBar.RepeatEnd, r.Tune.Measures[0].RightBar);
        Assert.True(r.Tune.Measures[0].SystemBreakAfter);
    }

    [Fact]
    public void Rest_takes_time_in_the_bar_and_in_playback()
    {
        var r = P("& 4_4 C_4 D_4 REST_4 E_4 !t");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(3, r.Tune.Notes.Count());
        Assert.Equal(4, r.Tune.Measures[0].Beats);
        Assert.Empty(BarCheck.Run(r.Tune));
        var events = Timeline.Build(r.Tune).Events;
        Assert.Equal([0.0, 1.0, 3.0], events.Select(e => e.B).ToArray());
    }

    [Fact]
    public void Rest_at_the_end_of_a_bar_and_a_rest_only_bar_count()
    {
        var r = P("& 4_4 C_4 D_4 E_4 REST_4 ! REST_1 ! C_4 D_4 E_4 F_4 !t");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(3, r.Tune.Measures.Count);
        Assert.Equal(4, r.Tune.Measures[0].Beats);
        Assert.Equal(4, r.Tune.Measures[1].Beats);
        Assert.Empty(BarCheck.Run(r.Tune));
        Assert.Equal(12, Timeline.Build(r.Tune).TotalBeats);
    }

    [Fact]
    public void Rest_is_written_into_the_MEI()
    {
        var tune = P("& 4_4 C_4 REST_4 E_4 F_4 !t").Tune;
        var mei = MeiWriter.Write(tune, new MeiOptions());
        Assert.Contains("<rest", mei);
    }

    [Fact]
    public void Quoted_text_may_wrap_across_lines_and_carry_attributes()
    {
        var r = P("\"Converted from  Pipe Write file format\n BMWFC32.\",(T,L,0,0,Times New\nRoman,16,700,0,0,18,0,0,0)\n"
            + "\"My Tune\",(T,L,0,0,Times New Roman,14,700,0,0,18,0,0,0)\n"
            + "& 4_4 C_4 D_4 \"Line  1 ---\",(F,R,0,0,Times New Roman,12,400,0,0,18,0,0,0) E_4 F_4 !t\n");
        Assert.Empty(r.Diagnostics);
        Assert.Equal("My Tune", r.Tune.Title);
        Assert.Equal(4, r.Tune.Notes.Count());
    }

    [Fact]
    public void Dos_end_of_file_mark_is_ignored() =>
        Assert.Empty(P("& 4_4 C_4 D_4 E_4 F_4 !t\n\u001a").Diagnostics);

    [Fact]
    public void Old_style_triplet_marks_the_three_notes_before_it()
    {
        var r = P("& 4_4 C_4 Er_8 Fr_8 HGl_8 ^3hg D_4 !");
        Assert.Empty(r.Diagnostics);
        var notes = r.Tune.Notes.ToList();
        Assert.True(notes[1].TupletStart);
        Assert.True(notes[1].InTuplet && notes[2].InTuplet && notes[3].InTuplet);
        Assert.True(notes[3].TupletEnd);
        Assert.False(notes[0].InTuplet);
        Assert.False(notes[4].InTuplet);
        Assert.Equal(3, r.Tune.Measures[0].Beats, 6); // 1 + 3 * (1/2 * 2/3) + 1
    }

    [Fact]
    public void Old_style_triplet_with_too_few_notes_is_reported() =>
        Assert.Single(P("& 4_4 C_4 D_4 ^3hg E_4 F_4 !t").Diagnostics);
}

/// <summary>
/// One real catalog file per notation family; each used to report diagnostics. The catalog is not in this repository:
/// these run only when <c>BWW_CATALOG_DIR</c> is set.
/// </summary>
public class BwwCatalogFileTests
{
    private static BwwParseResult Load(string name) => BwwParser.Parse(Catalog.Text(name + ".bww"));

    [CatalogTheory]
    [InlineData("La_Cucaracha", "2/2", 9, 42)]
    [InlineData("Good_King_Wencelas", "4/4", 13, 41)]
    [InlineData("Twilights_Misty_Forests", "6/8", 16, 56)]
    [InlineData("Mhairi's_Wedding", "2/4", 16, 53)]
    [InlineData("Justin's_Spin_Top", "6/8", 36, 165)]
    [InlineData("Necessity", "4/4", 8, 67)]
    [InlineData("Yankee_Whalermen", "6/8", 9, 47)]
    [InlineData("Queen_of_My_Heart", "3/4", 31, 75)]
    [InlineData("Dalnahassaig", "4/4", 8, 58)]
    [InlineData("Lavenders_Blue", "3/4", 8, 28)]
    [InlineData("McKenna's_Dream_v2", "6/8", 26, 99)]
    public void Parses_cleanly_with_the_pinned_shape(string name, string meters, int bars, int notes)
    {
        var r = Load(name);
        Assert.Empty(r.Diagnostics);
        Assert.Empty(BarCheck.Run(r.Tune));
        Assert.Equal(meters, string.Join(",", r.Tune.Meters));
        Assert.Equal(bars, r.Tune.Measures.Count);
        Assert.Equal(notes, r.Tune.Notes.Count());
    }

    [CatalogFact]
    public void Second_endings_are_recognised() =>
        Assert.Contains(Load("Twilights_Misty_Forests").Tune.Measures, m => m.Ending == 2);

    [CatalogFact]
    public void Second_and_fourth_ending_has_its_own_label() =>
        Assert.Contains(Load("Justin's_Spin_Top").Tune.Measures, m => m.EndingLabel == "2 of 2 & 4");

    [CatalogFact]
    public void Rests_are_kept() =>
        Assert.Contains(Load("Queen_of_My_Heart").Tune.Measures, m => m.TrailingRests.Count > 0 || m.Notes.Any(n => n.RestsBefore.Count > 0));

    [CatalogFact]
    public void Old_triplets_are_marked() =>
        Assert.Contains(Load("Dalnahassaig").Tune.Notes, n => n.TupletEnd && n.InTuplet);

    [CatalogFact]
    public void Wrapped_text_does_not_hide_the_title() =>
        Assert.False(string.IsNullOrWhiteSpace(Load("Lavenders_Blue").Tune.Title));
}
