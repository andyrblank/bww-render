using System.Text;

namespace BwwRender.Tests;

public sealed class MusicXmlImporterStructureTests
{
    private const string Meter = """
        <attributes><divisions>1</divisions><time><beats>2</beats><beat-type>4</beat-type></time></attributes>
        """;
    private const string E = """
        <note><pitch><step>E</step><octave>5</octave></pitch><duration>1</duration><type>quarter</type></note>
        """;
    private const string D = """
        <note><pitch><step>D</step><octave>5</octave></pitch><duration>1</duration><type>quarter</type></note>
        """;
    private const string Grace = """
        <note><grace/><pitch><step>G</step><octave>5</octave></pitch><type>32nd</type></note>
        """;
    private const string ThickLeft = """
        <barline location="left"><bar-style>heavy-light</bar-style></barline>
        """;

    [Fact]
    public void Celtic_endings_follow_note_indices_including_gracenotes()
    {
        var part = Import($"""
            <measure number="1">{Meter}{E}{Grace}{D}
                {Marker("first,start,2,0,")}{Marker("first,stop,3,0,")}
            </measure>
            <measure number="2">{Grace}{D}{E}
                {Marker("second,start,1,24,")}{Marker("second,stop,3,0,")}
            </measure>
            """);
        var bars = BwwParser.Parse(part.Bww).Tune.Measures;
        Assert.Equal(2, bars.Count);
        Assert.Contains("E_4 '1 gg D_4 _'", part.Bww);
        Assert.Null(bars[0].Ending);
        Assert.Equal(2, bars[1].Ending);
        Assert.Equal("2 of 2 & 4", bars[1].EndingLabel);
    }

    [Fact]
    public void Celtic_empty_layout_measure_carries_meter_and_repeat_without_adding_a_rest()
    {
        var part = Import($"""
            <measure number="1">{Meter}{ThickLeft}</measure>
            <measure number="2">{E}{D}</measure>
            """);
        var tune = BwwParser.Parse(part.Bww).Tune;
        var bar = Assert.Single(tune.Measures);
        Assert.Equal(new BwwMeter(2, 4), tune.Meter);
        Assert.Equal(LeftBar.RepeatStart, bar.LeftBar);
        Assert.All(bar.Notes, note => Assert.Empty(note.RestsBefore));
        Assert.Empty(part.BarIssues);
        Assert.Contains(part.Warnings, warning => warning.Contains("empty Celtic Pipes layout measure"));
    }

    [Theory]
    [InlineData("CelticPipes 4", LeftBar.RepeatStart)]
    [InlineData("Other application", LeftBar.None)]
    public void Bare_heavy_light_repeat_is_specific_to_celtic_pipes_4(string software, LeftBar expected)
    {
        var part = Import($"<measure>{Meter}{ThickLeft}{E}{D}</measure>", software);
        var bar = Assert.Single(BwwParser.Parse(part.Bww).Tune.Measures);
        Assert.Equal(expected, bar.LeftBar);
    }

    [Theory]
    [InlineData("CelticPipes 4", RightBar.End)]
    [InlineData("CelticPipes 3", RightBar.Double)]
    [InlineData("Other application", RightBar.Double)]
    public void Light_light_section_ending_is_specific_to_celtic_pipes_4(string software, RightBar expected)
    {
        var part = Import($"""
            <measure>{Meter}{E}{D}<barline location="right"><bar-style>light-light</bar-style></barline></measure>
            <measure>{E}{D}</measure>
            """, software);
        var bars = BwwParser.Parse(part.Bww).Tune.Measures;
        Assert.Equal(2, bars.Count);
        Assert.Equal(expected, bars[0].RightBar);
    }

    private static string Marker(string marker) =>
        "<direction><direction-type><other-direction>{m;" + marker + "}</other-direction></direction-type></direction>";

    private static MusicXmlImportedPart Import(string measures, string software = "CelticPipes 4")
    {
        var xml = $"""
            <score-partwise>
                <identification><encoding><software>{software}</software></encoding></identification>
                <part-list><score-part id="P1"><part-name>Pipes</part-name></score-part></part-list>
                <part id="P1">{measures}</part>
            </score-partwise>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return Assert.Single(MusicXmlImporter.Convert(stream).Parts);
    }
}
