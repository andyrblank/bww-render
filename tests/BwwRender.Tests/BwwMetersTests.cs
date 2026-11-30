using BwwRender;

namespace BwwRender.Tests;

public class BwwMetersTests
{
    [Theory]
    [InlineData("amazing-grace", 3, 4)]
    [InlineData("auld-lang-syne", 4, 4)]
    [InlineData("barren-rocks-of-aden", 2, 4)]
    [InlineData("campbells-are-coming", 6, 8)]
    public void Fixture_has_exactly_one_meter_matching_its_token(string name, int count, int unit)
    {
        var tune = BwwFixtures.Load(name);
        Assert.Equal([new BwwMeter(count, unit)], tune.Meters);
        Assert.Equal(new BwwMeter(count, unit), tune.Meter);
    }

    [Fact]
    public void Meter_changes_are_kept_distinct_in_order_and_meter_is_the_first()
    {
        var t = BwwFixtures.Tune("& 6_8 C_8 ! & 2_4 C_4 ! & 6_8 C_8 !t");
        Assert.Equal([new BwwMeter(6, 8), new BwwMeter(2, 4)], t.Meters);
        Assert.Equal(new BwwMeter(6, 8), t.Meter);
    }

    [Fact]
    public void Mid_tune_time_signature_adds_no_diagnostic()
    {
        var r = BwwParser.Parse("& 6_8 C_8 ! & 2_4 C_4 !t");
        Assert.Empty(r.Diagnostics);
    }

    [Fact]
    public void No_time_signature_gives_empty_meters_and_four_four()
    {
        var t = BwwFixtures.Tune("& C_4 !t");
        Assert.Empty(t.Meters);
        Assert.Equal(new BwwMeter(4, 4), t.Meter);
    }

    [Fact]
    public void Meter_formats_as_count_slash_unit()
    {
        Assert.Equal("6/8", new BwwMeter(6, 8).ToString());
        Assert.Equal("2/4", new BwwMeter(2, 4).ToString());
    }

    [Fact]
    public void TuneTempo_is_read_as_an_integer()
    {
        var r = BwwParser.Parse("TuneTempo,90\n& 4_4 C_4 !t");
        Assert.Equal(90, r.Tune.Tempo);
        Assert.Empty(r.Diagnostics);
    }

    [Theory]
    [InlineData("TuneTempo,abc")]
    [InlineData("TuneTempo,0")]
    [InlineData("TuneTempo,-5")]
    [InlineData("TuneTempo,")]
    [InlineData("TuneTempo,90.5")]
    public void Bad_TuneTempo_gives_a_diagnostic_and_null(string line)
    {
        var r = BwwParser.Parse(line + "\n& 4_4 C_4 !t");
        Assert.Null(r.Tune.Tempo);
        var d = Assert.Single(r.Diagnostics);
        Assert.Equal(1, d.Line);
    }

    [Fact]
    public void Missing_TuneTempo_leaves_tempo_null()
    {
        Assert.Null(BwwFixtures.Tune("& 4_4 C_4 !t").Tempo);
    }
}
