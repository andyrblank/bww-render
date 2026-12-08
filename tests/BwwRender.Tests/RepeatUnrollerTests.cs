namespace BwwRender.Tests;

public class RepeatUnrollerTests
{
    private static BwwTune Parse(string body) => BwwParser.Parse(body).Tune;

    [Fact]
    public void Bars_are_written_in_playing_order_without_repeat_marks()
    {
        var tune = Parse("& 2_4 I!'' LA_4 B_4 ! C_4 D_4 ''!I\n& E_4 F_4 !I");

        var unrolled = RepeatUnroller.Unroll(tune);

        Assert.Equal([1, 2, 3, 4, 5], unrolled.Measures.Select(m => m.Number));
        Assert.Equal(["LA", "B", "C", "D", "LA", "B", "C", "D", "E", "F"], unrolled.Notes.Select(n => n.Pitch));
        Assert.All(unrolled.Measures, m => Assert.Equal(LeftBar.None, m.LeftBar));
        Assert.DoesNotContain(unrolled.Measures, m => m.RightBar == RightBar.RepeatEnd || m.Ending is not null);
        Assert.Equal(RightBar.End, unrolled.Measures[^1].RightBar);
    }

    [Fact]
    public void Each_written_copy_of_a_note_gets_its_pass_number()
    {
        var tune = Parse("& 2_4 I!'' LA_4 B_4 ''!I C_4 D_4 !I");

        var unrolled = RepeatUnroller.Unroll(tune);

        Assert.Equal(["n1x1", "n2x1", "n1x2", "n2x2", "n3x1", "n4x1"], unrolled.Notes.Select(n => n.Id));
    }

    [Fact]
    public void Endings_play_once_each()
    {
        var tune = Parse("& 2_4 I!'' LA_4 B_4 ! '1 C_4 D_4 _' ''!I '2 E_4 F_4 _' !I");

        var unrolled = RepeatUnroller.Unroll(tune);

        Assert.Equal(["LA", "B", "C", "D", "LA", "B", "E", "F"], unrolled.Notes.Select(n => n.Pitch));
        Assert.All(unrolled.Measures, m => Assert.Null(m.EndingLabel));
    }

    [Fact]
    public void The_unrolled_tune_plays_exactly_like_the_written_one()
    {
        var tune = Parse("& 2_4 I!'' gg LA_4 dbc C_8 D_8 ! '1 E_4 F_4 _' ''!I '2 HG_2 _' !I");

        var played = Timeline.Build(tune);
        var unrolled = Timeline.Build(RepeatUnroller.Unroll(tune));

        Assert.Equal(played.TotalBeats, unrolled.TotalBeats);
        Assert.Equal(played.Events.Select(e => (e.P, e.B, e.D, string.Join(",", e.G))),
            unrolled.Events.Select(e => (e.P, e.B, e.D, string.Join(",", e.G))));
    }

    [Fact]
    public void A_slur_ends_on_the_copy_played_after_it()
    {
        var tune = Parse("& 2_4 I!'' LA_4 B_4 ''!I");
        tune.Measures[0].Notes[0].SlurTo = "n2";

        var unrolled = RepeatUnroller.Unroll(tune);

        Assert.Equal(["n2x1", null, "n2x2", null], unrolled.Notes.Select(n => n.SlurTo));
    }

    [Fact]
    public void The_meter_in_force_is_written_again_after_a_jump_back()
    {
        var tune = Parse("& 2_4 I!'' LA_4 B_4 ! 3_4 C_4 D_4 E_4 ''!I");

        var unrolled = RepeatUnroller.Unroll(tune);

        Assert.Equal(new BwwMeter(2, 4), unrolled.Measures[2].Meter);
        Assert.Equal(new BwwMeter(2, 4), unrolled.Meter);
    }

    [Fact]
    public void The_original_tune_is_left_alone()
    {
        var tune = Parse("& 2_4 I!'' LA_4 B_4 ''!I");

        RepeatUnroller.Unroll(tune);

        Assert.Equal(["n1", "n2"], tune.Notes.Select(n => n.Id));
        Assert.Equal(LeftBar.RepeatStart, tune.Measures[0].LeftBar);
    }
}
