using BwwRender.Engraving;

namespace BwwRender.Tests;

public class TuneSheetsTests
{
    private sealed class FakeEngraver(Func<string, int> pagesFor) : IEngraver
    {
        public List<(string Mei, IReadOnlyList<EngraveLayout> Layouts, CancellationToken Token)> Calls { get; } = [];

        public Task<EngraveResult> EngraveAsync(string mei, IReadOnlyList<EngraveLayout> layouts, CancellationToken ct = default)
        {
            Calls.Add((mei, layouts, ct));
            var pages = layouts.ToDictionary(
                l => l.Name,
                l => (IReadOnlyList<string>)Enumerable.Range(1, pagesFor(l.Name)).Select(n => $"<svg>{l.Name}-{n}</svg>").ToList());
            return Task.FromResult(new EngraveResult(pages, "the log"));
        }
    }

    private static BwwTune Tune() => BwwFixtures.Load("auld-lang-syne");

    private static string Mei(BwwTune tune, bool letters, bool breaks) =>
        MeiWriter.Write(tune, new MeiOptions { Letters = letters, EncodedBreaks = breaks, Header = true });

    private static void AssertSameOptions(EngraveLayout expected, EngraveLayout actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Options.OrderBy(p => p.Key).Select(p => (p.Key, p.Value)),
            actual.Options.OrderBy(p => p.Key).Select(p => (p.Key, p.Value)));
    }

    [Fact]
    public void The_recipe_is_four_layouts_in_the_defined_order_each_with_its_own_mei()
    {
        var tune = Tune();

        var sheets = TuneSheets.Layouts(tune);

        Assert.Equal(Mei(tune, letters: true, breaks: true), sheets.Mei);
        Assert.Equal(["desktop", "print", "phone", "print-plain"], sheets.Layouts.Select(l => l.Name));
        AssertSameOptions(MusicLayouts.DesktopLayout(), sheets.Layouts[0]);
        AssertSameOptions(MusicLayouts.PrintLayout(), sheets.Layouts[1]);
        AssertSameOptions(MusicLayouts.PhoneLayout(), sheets.Layouts[2]);
        AssertSameOptions(MusicLayouts.PrintLayout() with { Name = MusicLayouts.PrintPlain }, sheets.Layouts[3]);
        Assert.Null(sheets.Layouts[0].Mei);   // desktop and print engrave the main MEI
        Assert.Null(sheets.Layouts[1].Mei);
        Assert.Equal(Mei(tune, letters: true, breaks: false), sheets.Layouts[2].Mei);   // phone: reflowed
        Assert.Equal(Mei(tune, letters: false, breaks: true), sheets.Layouts[3].Mei);   // plain: no letters
        Assert.NotEqual(sheets.Mei, sheets.Layouts[2].Mei);
        Assert.NotEqual(sheets.Mei, sheets.Layouts[3].Mei);
    }

    [Fact]
    public async Task One_engraver_call_gets_the_main_mei_and_the_four_layouts()
    {
        var tune = Tune();
        var engraver = new FakeEngraver(_ => 1);
        using var cts = new CancellationTokenSource();

        await TuneSheets.EngraveAsync(tune, engraver, cts.Token);

        var call = Assert.Single(engraver.Calls);
        var expected = TuneSheets.Layouts(tune);
        Assert.Equal(expected.Mei, call.Mei);
        Assert.Equal(expected.Layouts.Select(l => (l.Name, l.Mei)), call.Layouts.Select(l => (l.Name, l.Mei)));
        Assert.Equal(cts.Token, call.Token);
    }

    [Fact]
    public async Task The_result_carries_the_pages_the_timeline_and_the_log()
    {
        var tune = Tune();
        var engraver = new FakeEngraver(name => name is "print" or "print-plain" ? 2 : 1);

        var result = await TuneSheets.EngraveAsync(tune, engraver, CancellationToken.None);

        Assert.Equal("<svg>desktop-1</svg>", result.DesktopSvg);
        Assert.Equal("<svg>phone-1</svg>", result.PhoneSvg);
        Assert.Equal(["<svg>print-1</svg>", "<svg>print-2</svg>"], result.PrintLetters);
        Assert.Equal(["<svg>print-plain-1</svg>", "<svg>print-plain-2</svg>"], result.PrintPlain);
        Assert.Equal("the log", result.Log);
        var timeline = Timeline.Build(tune);
        Assert.Equal(timeline.TotalBeats, result.Timeline.TotalBeats);
        Assert.Equal(timeline.Bars, result.Timeline.Bars);
        Assert.Equal(timeline.Events.Count, result.Timeline.Events.Count);
    }

    [Theory]
    [InlineData("desktop")]
    [InlineData("phone")]
    public async Task A_screen_layout_of_more_than_one_page_is_an_engraving_error(string layout)
    {
        var engraver = new FakeEngraver(name => name == layout ? 2 : 1);

        var ex = await Assert.ThrowsAsync<EngravingException>(() => TuneSheets.EngraveAsync(Tune(), engraver, CancellationToken.None));

        Assert.Equal($"The tune is too long for one screen page: the {layout} layout made 2 pages.", ex.Message);
    }

    [Fact]
    public async Task More_than_one_print_page_is_fine()
    {
        var engraver = new FakeEngraver(name => name.StartsWith("print") ? 3 : 1);

        var result = await TuneSheets.EngraveAsync(Tune(), engraver, CancellationToken.None);

        Assert.Equal(3, result.PrintLetters.Count);
        Assert.Equal(3, result.PrintPlain.Count);
    }
}
