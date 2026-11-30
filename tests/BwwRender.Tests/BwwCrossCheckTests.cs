using System.Text.Json;
using System.Xml.Linq;
using BwwRender;

namespace BwwRender.Tests;

/// <summary>
/// What the cross-check against other BWW readers changed (<c>docs/bww-crosscheck.md</c>). Bagpipe Music Writer's
/// own symbol map puts <c>'si</c>, <c>'do</c>, <c>'bis</c> and <c>'intro</c> with the endings (time lines closed by <c>_'</c>,
/// or <c>bis_'</c> for bis), and WebPiper and limepipes draw them that way: labelled brackets, not text.
/// </summary>
public class BwwCrossCheckTests
{
    private static readonly XNamespace Mei = "http://www.music-encoding.org/ns/mei";

    private static BwwTune Clean(string text)
    {
        var r = BwwParser.Parse(text);
        Assert.Empty(r.Diagnostics);
        return r.Tune;
    }

    private static XDocument Doc(string text) => XDocument.Parse(MeiWriter.Write(Clean(text)));

    private const string Bar = "C_4 D_4 E_4 F_4";

    private static string Brackets(BwwTune t) => string.Join(',', t.Measures.Select(m => m.Bracket ?? "-"));

    private static string Labels(XDocument d) => string.Join(',', d.Descendants(Mei + "ending").Select(e => (string?)e.Attribute("label")));

    [Theory]
    [InlineData("'si", "si")]
    [InlineData("'do", "do")]
    [InlineData("'intro", "intro")]
    [InlineData("'bis", "bis")]
    public void A_bracket_runs_from_its_bar_to_the_closing_mark(string token, string kind)
    {
        var t = Clean($"& 4_4 {Bar} ! {token} {Bar} ! {Bar} _' ! {Bar} !t");

        Assert.Equal($"-,{kind},{kind},-", Brackets(t));
        Assert.All(t.Measures, m => Assert.Null(m.Ending));
        Assert.All(t.Measures, m => Assert.Empty(m.Directions));
    }

    [Fact]
    public void Bis_closes_with_its_own_mark()
    {
        var t = Clean($"& 4_4 'bis {Bar} ! {Bar} bis_' ! {Bar} !t");

        Assert.Equal("bis,bis,-", Brackets(t));
    }

    [Fact]
    public void A_bracket_written_after_a_note_starts_with_the_next_bar()
    {
        var t = Clean($"& 4_4 C_4 'si D_4 E_4 F_4 ! {Bar} _' !t");

        Assert.Equal("-,si", Brackets(t));
    }

    [Fact]
    public void The_closing_mark_closes_an_ending_before_a_bracket()
    {
        var t = Clean($"& 4_4 'bis {Bar} ! '1 {Bar} _' ! {Bar} bis_' ! {Bar} !t");

        Assert.Equal([null, 1, null, null], t.Measures.Select(m => m.Ending).ToArray());
        Assert.Equal("bis,bis,bis,-", Brackets(t));
    }

    [Fact]
    public void Bis_mark_inside_an_ending_still_leaves_the_ending_open()
    {
        var t = Clean($"& 4_4 {Bar} ! '1 {Bar} bis_' ! _' '2 {Bar} !t");

        Assert.Equal([null, 1, 2], t.Measures.Select(m => m.Ending).ToArray());
        Assert.All(t.Measures, m => Assert.Null(m.Bracket));
    }

    [Fact]
    public void Brackets_do_not_change_playback()
    {
        var with = Clean($"& 4_4 I!'' 'si {Bar} ! {Bar} _' ''!I 'do {Bar} ! {Bar} _' !I");
        var without = Clean($"& 4_4 I!'' {Bar} ! {Bar} ''!I {Bar} ! {Bar} !I");

        Assert.Equal(JsonSerializer.Serialize(Timeline.Build(without)), JsonSerializer.Serialize(Timeline.Build(with)));
    }

    [Theory]
    [InlineData("'si", "Singling")]
    [InlineData("'do", "Doubling")]
    [InlineData("'bis", "bis")]
    [InlineData("'intro", "Introduction")]
    public void A_bracket_is_drawn_like_an_ending_with_its_label(string token, string label)
    {
        var d = Doc($"& 4_4 {Bar} ! {token} {Bar} ! {Bar} _' ! {Bar} !t");

        var ending = Assert.Single(d.Descendants(Mei + "ending"));
        Assert.Equal(label, (string?)ending.Attribute("label"));
        Assert.Equal(2, ending.Elements(Mei + "measure").Count());
        Assert.Equal("solid", (string?)ending.Attribute("lform"));
        Assert.Empty(d.Descendants(Mei + "dir"));
    }

    [Fact]
    public void Brackets_next_to_each_other_are_drawn_apart()
    {
        var d = Doc($"& 4_4 'si {Bar} _' ! 'do {Bar} _' !t");

        Assert.Equal("Singling,Doubling", Labels(d));
    }

    [Fact]
    public void Where_an_ending_and_a_bracket_overlap_the_ending_is_drawn()
    {
        var d = Doc($"& 4_4 'bis {Bar} ! '1 {Bar} _' ! {Bar} bis_' !t");

        Assert.Equal("bis,1.,bis", Labels(d));
    }

    [Theory]
    [InlineData("'2", "2.")]
    [InlineData("'22", "2 of 2")]
    [InlineData("'23", "2 of 3")]
    [InlineData("'25", "2 of 5")]
    [InlineData("'224", "2 of 2 & 4")]
    public void Ending_labels_follow_what_bmw_prints(string token, string label) =>
        Assert.Equal(label, (string?)Doc($"& 4_4 {Bar} ! {token} {Bar} _' !t").Descendants(Mei + "ending").Single().Attribute("label"));

    [Fact]
    public void Endings_next_to_each_other_with_the_same_number_are_drawn_apart() =>
        Assert.Equal("2 of 3,2 of 2 & 4", Labels(Doc("& 3_4 C_4 D_4 E_4 ! '23 E_4 F_4 HG_4 _' ! '224 E_4 D_4 C_4 _' !t")));

    [Fact]
    public void Coda_section_is_a_text_mark() =>
        Assert.Equal("codasection", Assert.Single(Clean($"& 4_4 codasection {Bar} !t").Measures[0].Directions).Kind);
}
