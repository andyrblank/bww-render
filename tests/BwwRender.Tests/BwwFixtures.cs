namespace BwwRender.Tests;

/// <summary>
/// The test tunes in <c>Fixtures/bww</c>: short settings of public-domain melodies written for this repository (CC0).
/// <list type="bullet">
/// <item><c>amazing-grace</c>: 3/4, a pickup, no repeats.</item>
/// <item><c>auld-lang-syne</c>: 4/4, a repeat from bar 1 with first and second endings, a throw and a strike on D.</item>
/// <item><c>campbells-are-coming</c>: 6/8, a pickup, then a repeated first part and a second part played once.</item>
/// <item><c>barren-rocks-of-aden</c>: 2/4, a repeat end with no repeat start.</item>
/// </list>
/// </summary>
internal static class BwwFixtures
{
    public static readonly string[] Names =
        ["amazing-grace", "auld-lang-syne", "barren-rocks-of-aden", "campbells-are-coming"];

    public static string Text(string name) => File.ReadAllText(TestPaths.Fixture("bww", name + ".bww"));

    public static BwwTune Load(string name) => BwwParser.Parse(Text(name)).Tune;

    public static IEnumerable<object[]> AllNames() => Names.Select(n => new object[] { n });

    /// <summary>Parses a single staff line such as <c>&amp; 4_4 gg C_4 !</c> and returns the tune.</summary>
    public static BwwTune Tune(string body) => BwwParser.Parse(body).Tune;

    /// <summary>The first note of a one-bar snippet.</summary>
    public static BwwNote Note(string body, int index = 0) =>
        BwwParser.Parse("& 4_4 " + body + " !t").Tune.Notes.ElementAt(index);
}
