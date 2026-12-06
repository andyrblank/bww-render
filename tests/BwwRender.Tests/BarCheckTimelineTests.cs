using System.Text.Json;
using BwwRender;

namespace BwwRender.Tests;

public class BarCheckTests
{
    [Fact]
    public void A_five_beat_bar_in_a_second_ending_is_flagged()
    {
        // The second ending of auld-lang-syne with one extra beat in its first bar.
        var text = BwwFixtures.Text("auld-lang-syne").Replace("'2 gg LA_4 'la LG_8 thrd D_4 dbe E_4", "'2 gg LA_4 'la LG_8 thrd D_4 dbe E_4 E_4");
        var issue = Assert.Single(BarCheck.Run(BwwParser.Parse(text).Tune));
        Assert.Equal(10, issue.Bar);
        Assert.Equal(5, issue.Beats);
        Assert.Equal(4, issue.Expected);
        Assert.Equal("bar 10: 5 beats, expected 4", issue.Message);
    }

    [Theory]
    [MemberData(nameof(BwwFixtures.AllNames), MemberType = typeof(BwwFixtures))]
    public void Fixture_tunes_have_no_bar_problems(string name) =>
        Assert.Empty(BarCheck.Run(BwwFixtures.Load(name)));

    [Fact]
    public void Short_bar_in_the_middle_of_a_part_is_flagged()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 C_4 C_4 C_4 ! C_4 C_4 C_4 ! C_4 C_4 C_4 C_4 !t");
        var issue = Assert.Single(BarCheck.Run(t));
        Assert.Equal(2, issue.Bar);
        Assert.Equal(3, issue.Beats);
    }

    [Fact]
    public void A_bar_split_across_a_staff_break_is_allowed_when_the_halves_make_a_full_bar()
    {
        // 3 beats at the end of a staff, completed by a 1-beat pickup at the start of the next staff (no repeat sign).
        var t = BwwFixtures.Tune("& 4_4 C_4 C_4 C_4 C_4 ! C_4 C_4 C_4 !t\n& C_4 ! C_4 C_4 C_4 C_4 !t");
        Assert.Empty(BarCheck.Run(t));
    }

    [Fact]
    public void A_split_bar_whose_halves_do_not_make_a_full_bar_is_still_flagged()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 C_4 C_4 C_4 ! C_4 C_4 !t\n& C_4 ! C_4 C_4 C_4 C_4 !t");
        Assert.Equal([2, 3], BarCheck.Run(t).Select(i => i.Bar));
    }

    [Fact]
    public void Short_first_bar_is_a_pickup_and_allowed()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 ! C_4 C_4 C_4 C_4 !t");
        Assert.Empty(BarCheck.Run(t));
    }

    [Fact]
    public void Short_bar_ending_a_repeat_or_the_tune_is_allowed()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 C_4 C_4 C_4 ! C_4 C_4 C_4 ''!I C_4 C_4 C_4 C_4 ! C_4 !I");
        Assert.Empty(BarCheck.Run(t));
    }

    [Fact]
    public void Short_bar_that_starts_a_new_part_after_a_repeat_end_is_a_pickup()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 C_4 C_4 C_4 ! C_4 C_4 C_4 ''!I C_4 ! C_4 C_4 C_4 C_4 !I");
        Assert.Empty(BarCheck.Run(t));
    }

    [Fact]
    public void Triplets_count_as_two_thirds()
    {
        var t = BwwFixtures.Tune("& 4_4 C_4 C_4 ^3s D_8 D_8 D_8 ^3e C_4 !t");
        Assert.Empty(BarCheck.Run(t));
        Assert.Equal(4, t.Measures[0].Beats, 6);
    }
}

public class TimelineTests
{
    [Fact]
    public void Auld_lang_syne_plays_bars_1_to_9_then_the_repeat_up_to_7_then_the_second_ending()
    {
        var tl = Timeline.Build(BwwFixtures.Load("auld-lang-syne"));
        var expected = Enumerable.Range(1, 9).Concat(Enumerable.Range(1, 7)).Concat([10, 11]).ToList();
        Assert.Equal(expected, tl.Bars);
    }

    [Fact]
    public void Auld_lang_syne_total_beats_match_the_bar_sums()
    {
        // pickup 1 + bars 2-7 (6 x 4) + first ending 4+3 = 32 first time;
        // second time 1 + 24 = 25 plus second ending 4+3 = 7. Total 64.
        var tl = Timeline.Build(BwwFixtures.Load("auld-lang-syne"));
        Assert.Equal(64, tl.TotalBeats);
    }

    [Fact]
    public void Event_count_matches_the_notes_of_the_bars_played()
    {
        var tune = BwwFixtures.Load("auld-lang-syne");
        var tl = Timeline.Build(tune);
        Assert.Equal(tl.Bars.Sum(b => tune.Measures[b - 1].Notes.Count), tl.Events.Count);
    }

    [Fact]
    public void Events_start_at_zero_increase_and_end_at_the_total()
    {
        var tl = Timeline.Build(BwwFixtures.Load("auld-lang-syne"));
        Assert.Equal(0, tl.Events[0].B);
        for (var i = 1; i < tl.Events.Count; i++)
            Assert.True(tl.Events[i].B > tl.Events[i - 1].B);
        var last = tl.Events[^1];
        Assert.Equal(tl.TotalBeats, last.B + last.D, 3);
    }

    [Fact]
    public void A_repeat_barline_at_the_end_of_the_second_ending_still_plays_one_ending_per_pass()
    {
        var tune = BwwParser.Parse(File.ReadAllText(TestPaths.Fixture("crosscheck", "repeat-after-second-ending.bww"))).Tune;
        var timeline = Timeline.Build(tune);
        Assert.Equal([1, 2, 1, 3, 4, 5, 4, 6, 7], timeline.Bars);
        Assert.Equal(27, timeline.TotalBeats);
    }

    [Fact]
    public void Repeat_without_endings_plays_part_one_twice()
    {
        // pickup 0.5, part one (3 + 3 + 3 + 2.5) twice, part two 0.5 + 3 + 3 + 3 + 2.5.
        var tl = Timeline.Build(BwwFixtures.Load("campbells-are-coming"));
        Assert.Equal([1, 2, 3, 4, 5, 2, 3, 4, 5, 6, 7, 8, 9, 10], tl.Bars);
        Assert.Equal(35.5, tl.TotalBeats);
    }

    [Fact]
    public void Repeat_end_without_a_start_repeats_from_the_beginning()
    {
        // pickup 1 (a dotted eighth and a sixteenth) + six bars of 2 + a last bar of 1 = 14, played twice.
        var tl = Timeline.Build(BwwFixtures.Load("barren-rocks-of-aden"));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 1, 2, 3, 4, 5, 6, 7, 8], tl.Bars);
        Assert.Equal(28, tl.TotalBeats);
    }

    [Fact]
    public void Tune_without_repeats_plays_once()
    {
        // pickup 1 + fourteen bars of 3 + a last bar of 2.
        Assert.Equal(45, Timeline.Build(BwwFixtures.Load("amazing-grace")).TotalBeats);
    }

    [Fact]
    public void Tied_notes_are_merged_so_the_first_event_sounds_for_both_lengths()
    {
        var tl = Timeline.Build(BwwFixtures.Tune("& 4_4 ^ts F_2 F_4 ^te E_4 !t"));
        Assert.Equal(3, tl.Events.Count);
        Assert.False(tl.Events[0].Tie);
        Assert.Equal(3, tl.Events[0].D);   // half + quarter
        Assert.True(tl.Events[1].Tie);     // second note keeps its own start for highlighting
        Assert.Equal(2, tl.Events[1].B);
        Assert.Equal(1, tl.Events[1].D);
        Assert.Equal(4, tl.TotalBeats);
    }

    [Fact]
    public void Event_carries_id_pitch_and_gracenotes()
    {
        var e = Timeline.Build(BwwFixtures.Tune("& 4_4 thrd D_4 !t")).Events.Single();
        Assert.Equal("n1", e.Id);
        Assert.Equal("D", e.P);
        Assert.Equal(["LG", "D", "C"], e.G);
    }

    [Fact]
    public void Events_serialise_with_short_camel_case_names()
    {
        var e = Timeline.Build(BwwFixtures.Tune("& 4_4 gg C_4 !t")).Events;
        var json = JsonSerializer.Serialize(e, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("""[{"id":"n1","p":"C","b":0,"d":1,"g":["HG"],"tie":false,"m":1}]""", json);
    }

    [Fact]
    public void Events_carry_the_bar_number_they_are_played_in_including_repeats()
    {
        var tl = Timeline.Build(BwwFixtures.Tune("& 4_4 C_4 C_4 C_4 C_4 ! D_4 D_4 D_4 D_4 ''!I"));
        Assert.Equal([1, 1, 1, 1, 2, 2, 2, 2, 1, 1, 1, 1, 2, 2, 2, 2], tl.Events.Select(e => e.M));
    }

    [Fact]
    public void Every_event_bar_is_one_of_the_bars_played()
    {
        var tl = Timeline.Build(BwwFixtures.Load("auld-lang-syne"));
        Assert.All(tl.Events, e => Assert.Contains(e.M, tl.Bars));
    }
}
