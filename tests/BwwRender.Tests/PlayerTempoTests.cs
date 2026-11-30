namespace BwwRender.Tests;

public class PlayerTempoTests
{
    [Fact]
    public void The_limits_and_default_are_shared_player_values()
    {
        Assert.Equal(20, PlayerTempo.MinTempo);
        Assert.Equal(300, PlayerTempo.MaxTempo);
        Assert.Equal(80, PlayerTempo.Default);
    }

    [Theory]
    [InlineData(null, 80)]
    [InlineData(0, 80)]
    [InlineData(-5, 80)]
    [InlineData(19, 80)]
    [InlineData(20, 20)]
    [InlineData(96, 96)]
    [InlineData(300, 300)]
    [InlineData(301, 80)]
    public void The_tunes_tempo_is_used_when_it_is_in_range_else_the_default(int? fromTune, int expected)
    {
        Assert.Equal(expected, PlayerTempo.For(fromTune));
    }
}
