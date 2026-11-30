using System.Text.Json;
using System.Xml.Linq;
using BwwRender;

namespace BwwRender.Tests;

/// <summary>
/// The piobaireachd movements, cadences and echo beats are expanded with the notes Bagpipe Music Writer's symbol
/// map plays for them, and the taorluath, crunluath and lemluath abbreviations are drawn as T, c and L under the note
/// before, as WebPiper draws them (<c>docs/bww-crosscheck.md</c>).
/// </summary>
public class PiobaireachdTests
{
    private static readonly XNamespace Mei = "http://www.music-encoding.org/ns/mei";

    private static BwwTune Clean(string text)
    {
        var r = BwwParser.Parse(text);
        Assert.Empty(r.Diagnostics);
        return r.Tune;
    }

    [Theory]
    [InlineData("edre", "E LA F LA")]
    [InlineData("dare", "F E HG E")]
    [InlineData("crunl", "LG D LG E LA F LA")]
    [InlineData("tra", "LG D C")]
    [InlineData("darodo", "LG D LG C LG")]
    [InlineData("hiharin", "D LA LG LA LG")]
    [InlineData("cadged", "HG E D")]
    [InlineData("fcadged", "HG E D")]
    [InlineData("echolg", "LG")]
    [InlineData("din", "LG")]
    [InlineData("pgrp", "LG D LG")]
    [InlineData("pdili", "HA HG")]
    [InlineData("ptripla", "HG LA D LA E")]
    [InlineData("pcmb", "HG B LG D LG B E B F B")]
    [InlineData("htarlabrea", "D LA E")]
    public void Movements_are_expanded_with_the_notes_bmw_plays(string name, string graces)
    {
        Assert.True(Embellishments.TryGet(name, out var found), name);
        Assert.Equal(graces, string.Join(' ', found));
        var note = Clean($"& 4_4 {name} LA_4 B_4 C_4 D_4 !t").Notes.First();
        Assert.Equal(graces, string.Join(' ', note.Graces));
    }

    [Fact]
    public void Abbreviations_are_marks_under_the_note_before()
    {
        var t = Clean("& 4_4 LA_4 pt E_4 pc E_4 pl LA_4 !t");

        Assert.All(t.Notes, n => Assert.Empty(n.Graces));
        Assert.Equal("abbrev:0:T abbrev:1:c abbrev:2:L",
            string.Join(' ', t.Measures[0].Directions.Select(d => $"{d.Kind}:{d.NoteIndex}:{d.Text}")));
    }

    [Theory]
    [InlineData("phtla", "T")]
    [InlineData("ptbrea", "T")]
    [InlineData("pcbbrea", "c")]
    [InlineData("phclg", "c")]
    [InlineData("plb", "L")]
    [InlineData("phllabrea", "L")]
    public void Every_abbreviation_family_has_its_letter(string name, string letter) =>
        Assert.Equal(letter, Assert.Single(Clean($"& 4_4 LA_4 {name} B_4 C_4 D_4 !t").Measures[0].Directions).Text);

    [Fact]
    public void An_abbreviation_before_a_barline_belongs_to_the_last_note_of_that_bar()
    {
        var t = Clean("& 4_4 LA_4 B_4 C_4 D_4 pt ! E_4 F_4 HG_4 HA_4 !t");

        var d = Assert.Single(t.Measures[0].Directions);
        Assert.Equal((3, "T"), (d.NoteIndex, d.Text));
        Assert.Empty(t.Measures[1].Directions);
    }

    [Fact]
    public void An_abbreviation_after_a_barline_still_belongs_to_the_note_before()
    {
        var t = Clean("& 4_4 LA_4 B_4 C_4 D_4 ! pt E_4 F_4 HG_4 HA_4 !t");

        Assert.Equal((3, "T"), (t.Measures[0].Directions.Single().NoteIndex, t.Measures[0].Directions.Single().Text));
    }

    [Fact]
    public void An_abbreviation_with_no_note_before_is_reported() =>
        Assert.Contains(BwwParser.Parse("& 4_4 pt LA_4 B_4 C_4 D_4 !t").Diagnostics, d => d.Message.Contains("pt", StringComparison.Ordinal));

    [Fact]
    public void Abbreviations_are_drawn_below_their_note()
    {
        var d = XDocument.Parse(MeiWriter.Write(Clean("& 4_4 LA_4 pt E_4 pc E_4 F_4 !t")));

        var dirs = d.Descendants(Mei + "dir").ToList();
        Assert.Equal("#n1:below:T #n2:below:c",
            string.Join(' ', dirs.Select(x => $"{(string?)x.Attribute("startid")}:{(string?)x.Attribute("place")}:{x.Value}")));
        var rend = dirs[0].Element(Mei + "rend")!; // upright and bold, as WebPiper draws them (Verovio's default is italic)
        Assert.Equal(("normal", "bold"), ((string?)rend.Attribute("fontstyle"), (string?)rend.Attribute("fontweight")));
    }

    [Fact]
    public void Abbreviations_do_not_change_playback()
    {
        var with = Clean("& 4_4 LA_4 pt E_4 pc E_4 F_4 !t");
        var without = Clean("& 4_4 LA_4 E_4 E_4 F_4 !t");

        Assert.Equal(JsonSerializer.Serialize(Timeline.Build(without)), JsonSerializer.Serialize(Timeline.Build(with)));
    }
}
