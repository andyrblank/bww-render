using BwwRender;

namespace BwwRender.Tests;

public class PartCompatibilityTests
{
    private static BwwTune Parse(string body) => BwwParser.Parse("& sharpf sharpc " + body).Tune;

    [Fact]
    public void Aligned_parts_with_matching_bars_play_together_and_stack()
    {
        var lead = Parse("2_4 I!'' LA_4 B_4 ! C_4 D_4 ''!I");
        var harmony = Parse("2_4 I!'' C_4 D_4 ! E_4 F_4 ''!I");

        var result = PartCompatibility.Check("Melody", lead, "Harmony", harmony);

        Assert.True(result.PlaysTogether);
        Assert.True(result.Stacks);
        Assert.Null(result.Reason);
    }

    [Fact]
    public void Aligned_parts_stack_as_written_without_unrolling()
    {
        var lead = Parse("2_4 I!'' LA_4 B_4 ! C_4 D_4 ''!I");

        var result = PartCompatibility.Check("Melody", lead, "Harmony", lead);

        Assert.False(result.Unrolled);
    }

    [Fact]
    public void Repeat_written_out_stacks_with_the_repeats_written_out()
    {
        var repeated = Parse("2_4 I!'' LA_4 B_4 ''!I");
        var writtenOut = Parse("2_4 LA_4 B_4 ! LA_4 B_4 !t");

        var result = PartCompatibility.Check("Melody", repeated, "Harmony", writtenOut);

        Assert.True(result.PlaysTogether);
        Assert.True(result.Stacks);
        Assert.True(result.Unrolled);
        Assert.Null(result.Reason);
    }

    [Fact]
    public void A_repeat_start_that_nothing_repeats_back_to_does_not_block_stacking()
    {
        // Bluebells of Scotland: the Thirds start their second line with I!, the melody does not, and neither repeats it.
        var melody = Parse("2_4 I!'' LA_4 B_4 ''!I\n& sharpf sharpc C_4 D_4 ! E_4 F_4 !I");
        var thirds = Parse("2_4 I!'' C_4 D_4 ''!I\n& sharpf sharpc I! E_4 F_4 ! HG_4 HA_4 !I");

        var result = PartCompatibility.Check("Melody", melody, "Thirds", thirds);

        Assert.True(result.Stacks, result.Reason);
        Assert.False(result.Unrolled);
    }

    [Fact]
    public void Different_repeats_stack_when_the_bars_line_up_as_played()
    {
        var melody = Parse("2_4 I!'' LA_4 B_4 ! C_4 D_4 ''!I");
        var seconds = Parse("2_4 LA_4 B_4 ! C_4 D_4 ! E_4 F_4 ! HG_4 HA_4 !I");

        var result = PartCompatibility.Check("Melody", melody, "Seconds", seconds);

        Assert.True(result.Stacks, result.Reason);
        Assert.True(result.Unrolled);
    }

    [Fact]
    public void Bars_that_differ_as_played_do_not_stack_even_unrolled()
    {
        var melody = Parse("2_4 I!'' LA_4 B_4 ! C_4 D_4 ''!I");
        var seconds = Parse("2_4 LA_4 ! B_4 C_4 D_4 ! E_4 F_4 ! HG_4 HA_4 !I");

        var result = PartCompatibility.Check("Melody", melody, "Seconds", seconds);

        Assert.True(result.PlaysTogether);
        Assert.False(result.Stacks);
        Assert.False(result.Unrolled);
        Assert.NotNull(result.Reason);
    }

    [Fact]
    public void Different_lengths_refuse_both_play_along_and_stacking()
    {
        var p1 = Parse("2_4 I!'' LA_4 B_4 ''!I");
        var p2 = Parse("2_4 LA_4 B_4 !t");

        var result = PartCompatibility.Check("Piper 1", p1, "Piper 2", p2);

        Assert.False(result.PlaysTogether);
        Assert.False(result.Stacks);
        Assert.Contains("shorter", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Different_meters_refuse_play_along()
    {
        var march = Parse("2_4 LA_4 B_4 !t");
        var reel = Parse("4_4 LA_4 B_4 C_4 D_4 !t");

        var result = PartCompatibility.Check("Part 1", march, "Part 2", reel);

        Assert.False(result.PlaysTogether);
        Assert.False(result.Stacks);
        Assert.Contains("4/4", result.Reason);
    }
}
