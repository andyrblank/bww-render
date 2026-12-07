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
    public void Repeat_written_out_plays_together_without_stacking()
    {
        var repeated = Parse("2_4 I!'' LA_4 B_4 ''!I");
        var writtenOut = Parse("2_4 LA_4 B_4 ! LA_4 B_4 !t");

        var result = PartCompatibility.Check("Melody", repeated, "Harmony", writtenOut);

        Assert.True(result.PlaysTogether);
        Assert.False(result.Stacks);
        Assert.Contains("repeat out", result.Reason, StringComparison.OrdinalIgnoreCase);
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
