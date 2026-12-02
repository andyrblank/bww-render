using BwwRender;

namespace BwwRender.Tests;

public class EmbellishmentsTests
{
    [Fact]
    public void Table_has_the_221_light_music_entries_and_the_142_bmw_piobaireachd_ones() => Assert.Equal(221 + 142, Embellishments.Count);

    [Theory]
    [InlineData("ag", "LA")]
    [InlineData("gg", "HG")]
    [InlineData("tg", "HA")]
    [InlineData("strlg", "LG")]
    [InlineData("glg", "HG LG")]
    [InlineData("gstd", "HG D LG")]
    [InlineData("lgstd", "HG D C")]
    [InlineData("thrd", "LG D C")]
    [InlineData("hvthrd", "LG D LG C")]
    [InlineData("grp", "LG D LG")]
    [InlineData("dbe", "HG E F")]
    [InlineData("brl", "LG LA LG")]
    [InlineData("pella", "HG LA E LA LG")]
    [InlineData("gst3f", "HG F E F E F E")]
    [InlineData("tgrphg", "HA HG LG F LG")]
    [InlineData("bubly", "LG D LG C LG")]
    public void Known_names_give_their_gracenote_sequence(string name, string expected)
    {
        Assert.True(Embellishments.TryGet(name, out var graces));
        Assert.Equal(expected.Split(' '), graces);
    }

    [Fact]
    public void Unknown_name_is_not_found() => Assert.False(Embellishments.TryGet("nonsense", out _));

    [Fact]
    public void Every_gracenote_is_a_valid_pitch()
    {
        string[] valid = ["LG", "LA", "B", "C", "D", "E", "F", "HG", "HA"];
        foreach (var name in Embellishments.Names)
        {
            Embellishments.TryGet(name, out var g);
            Assert.All(g, p => Assert.Contains(p, valid));
            Assert.NotEmpty(g);
        }
    }
}

public class LettersTests
{
    private static string Label(string body, int index = 0) => Letters.For(BwwFixtures.Note(body, index)).Label;

    [Theory]
    [InlineData("LG_4", "G")]
    [InlineData("LA_4", "A")]
    [InlineData("B_4", "B")]
    [InlineData("C_4", "C")]
    [InlineData("D_4", "D")]
    [InlineData("E_4", "E")]
    [InlineData("F_4", "F")]
    [InlineData("HG_4", "HG")]
    [InlineData("HA_4", "HA")]
    public void Plain_notes_get_their_names(string note, string expected)
    {
        var l = Letters.For(BwwFixtures.Note(note));
        Assert.Equal(expected, l.Label);
        Assert.False(l.IsDEmbellishment);
    }

    [Fact]
    public void Gracenotes_are_never_labelled_so_a_decorated_non_D_keeps_its_own_name() =>
        Assert.Equal("E", Label("gg strlg E_4"));

    [Theory]
    [InlineData("dbd D_4", "D")]       // HG-D-E: double on D plays HG D E gracenotes, plain D
    [InlineData("lgstd D_4", "D")]     // HG-D-C
    [InlineData("grp D_4", "D")]       // grip LG-D-LG
    [InlineData("hgrp D_4", "D")]      // D-LG
    [InlineData("gg D_4", "D")]        // HG only
    [InlineData("hthrd D_4", "D")]     // D-C without low G stays plain
    [InlineData("tstd D_4", "D")]      // HA-D-LG is not a strike
    [InlineData("D_4", "D")]
    public void Other_D_embellishments_stay_plain_D(string body, string expected) =>
        Assert.Equal(expected, Label(body));

    [Theory]
    [InlineData("thrd D_4")]
    [InlineData("hvthrd D_4")]
    public void Throw_and_heavy_throw_are_DT(string body)
    {
        var l = Letters.For(BwwFixtures.Note(body));
        Assert.Equal("DT", l.Label);
        Assert.True(l.IsDEmbellishment);
    }

    [Theory]
    [InlineData("gstd D_4")]
    [InlineData("glg D_4")]
    [InlineData("gg strlg D_4")]
    public void Strikes_are_DS(string body)
    {
        var l = Letters.For(BwwFixtures.Note(body));
        Assert.Equal("DS", l.Label);
        Assert.True(l.IsDEmbellishment);
    }

    [Fact]
    public void Accumulated_sequence_is_judged_from_its_first_and_last_gracenote() =>
        Assert.Equal("D", Label("dlg thrd D_4")); // D LG LG D C starts on D, so not a throw

    [Fact]
    public void Accumulated_sequence_starting_on_LG_and_ending_on_C_is_DT() =>
        Assert.Equal("DT", Label("strlg dc D_4")); // LG then D C

    [Fact]
    public void Tied_second_note_is_lettered_again()
    {
        var notes = BwwFixtures.Tune("& 4_4 ^ts F_2 F_4 ^te !t").Notes.ToList();
        Assert.Equal("F", Letters.For(notes[0]).Label);
        Assert.Equal("F", Letters.For(notes[1]).Label);
    }

    [Theory]
    [InlineData("brl")]
    [InlineData("abr")]
    [InlineData("gbr")]
    [InlineData("tbr")]
    public void A_note_after_each_birl_is_marked_birled_and_the_next_one_is_not(string birl)
    {
        var notes = BwwFixtures.Tune($"& 4_4 {birl} C_4 D_4 !t").Notes.ToList();
        Assert.True(Letters.For(notes[0]).Birled);
        Assert.Equal("C", Letters.For(notes[0]).Label);
        Assert.False(Letters.For(notes[1]).Birled);
    }

    [Fact]
    public void A_note_with_no_birl_is_not_marked() =>
        Assert.False(Letters.For(BwwFixtures.Note("gg thrd D_4")).Birled);

    [Fact]
    public void Birl_does_not_change_the_DT_and_DS_rules()
    {
        var dt = Letters.For(BwwFixtures.Note("brl thrd D_4")); // LG LA LG LG D C: starts on LG, ends on C
        Assert.Equal("DT", dt.Label);
        Assert.True(dt.IsDEmbellishment);
        Assert.True(dt.Birled);

        var plain = Letters.For(BwwFixtures.Note("brl D_4")); // LG LA LG: no throw or strike
        Assert.Equal("D", plain.Label);
        Assert.False(plain.IsDEmbellishment);
        Assert.True(plain.Birled);

        var ds = Letters.For(BwwFixtures.Note("gbr gstd D_4")); // HG LA LG LA LG HG D LG: HG ... LG
        Assert.Equal("DS", ds.Label);
        Assert.True(ds.Birled);
    }
}
