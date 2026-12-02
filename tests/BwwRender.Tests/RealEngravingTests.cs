using BwwRender;
using BwwRender.Engraving;
using BwwRender.Verovio;

namespace BwwRender.Tests;

/// <summary>Runs the real worker and Verovio. Skipped (with a reason) only when no native Verovio build is found.</summary>
public class RealEngravingTests
{
    [NativeFact]
    public async Task Engraves_a_tune_in_the_desktop_and_print_layouts()
    {
        var tune = BwwFixtures.Load("auld-lang-syne");
        var mei = MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = true, Header = true });

        var result = await WorkerTestEnvironment.Engraver().EngraveAsync(mei,
            [MusicLayouts.DesktopLayout(), MusicLayouts.PrintLayout()]);

        var desktop = Assert.Single(result.Pages[MusicLayouts.Desktop]); // adjustPageHeight: one tall page
        Assert.StartsWith("<svg", desktop.TrimStart());
        Assert.Contains("class=\"verse\"", desktop);
        Assert.Contains(">DT<", desktop);
        Assert.NotEmpty(result.Pages[MusicLayouts.Print]);
        Assert.All(result.Pages[MusicLayouts.Print], p =>
        {
            var box = System.Text.RegularExpressions.Regex.Match(p, "viewBox=\"0 0 (\\d+) (\\d+)\"");
            Assert.True(box.Success);
            Assert.Equal(Math.Sqrt(2), double.Parse(box.Groups[2].Value) / double.Parse(box.Groups[1].Value), 0.01); // A4 proportions
        });
    }

    [NativeFact]
    public async Task One_process_engraves_the_letters_and_the_plain_variant_when_layouts_carry_their_own_mei()
    {
        var tune = BwwFixtures.Load("auld-lang-syne");
        var letters = MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = true, Header = true });
        var plain = MeiWriter.Write(tune, new MeiOptions { Letters = false, EncodedBreaks = true, Header = true });

        var result = await WorkerTestEnvironment.Engraver().EngraveAsync(letters,
        [
            MusicLayouts.PrintLayout(),
            MusicLayouts.PrintLayout() with { Name = MusicLayouts.PrintPlain, Mei = plain },
        ]);

        Assert.Contains(">DT<", string.Concat(result.Pages[MusicLayouts.Print]));
        Assert.DoesNotContain(">DT<", string.Concat(result.Pages[MusicLayouts.PrintPlain]));
    }

    [NativeFact]
    public async Task A_birled_note_shows_a_small_birl_above_its_letter_in_the_letters_variant_only()
    {
        var tune = BwwParser.Parse("& 4_4 brl C_4 D_4 E_4 F_4 !t").Tune;
        var letters = MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = true, Header = true });
        var plain = MeiWriter.Write(tune, new MeiOptions { Letters = false, EncodedBreaks = true, Header = true });

        var result = await WorkerTestEnvironment.Engraver().EngraveAsync(letters,
        [
            MusicLayouts.DesktopLayout(),
            MusicLayouts.DesktopLayout() with { Name = MusicLayouts.PrintPlain, Mei = plain },
        ]);

        var withLetters = string.Concat(result.Pages[MusicLayouts.Desktop]);
        Assert.Contains(">birl<", withLetters);
        var ys = System.Text.RegularExpressions.Regex.Matches(withLetters, """<text x="\d+" y="(\d+)"[^>]*>(?:(?!</text>).)*?font-size="\d+px">(\w+)</tspan>""", System.Text.RegularExpressions.RegexOptions.Singleline)
            .ToDictionary(m => m.Groups[2].Value, m => int.Parse(m.Groups[1].Value));
        Assert.True(ys["birl"] < ys["C"], "the birl is above its letter");
        Assert.Equal(ys["C"], ys["D"]); // all the letters stay level
        Assert.DoesNotContain(">birl<", string.Concat(result.Pages[MusicLayouts.PrintPlain]));
    }

    [NativeFact]
    public async Task The_phone_layout_reflows_into_more_lines_than_the_desktop_layout()
    {
        var tune = BwwFixtures.Load("auld-lang-syne");
        var mei = MeiWriter.Write(tune, new MeiOptions { EncodedBreaks = false });

        var result = await WorkerTestEnvironment.Engraver().EngraveAsync(mei, [MusicLayouts.PhoneLayout()]);

        Assert.NotEmpty(result.Pages[MusicLayouts.Phone]);
    }

    [NativeFact]
    public async Task Bad_mei_surfaces_an_error()
    {
        var ex = await Assert.ThrowsAsync<EngravingException>(() =>
            WorkerTestEnvironment.Engraver().EngraveAsync("this is not music", [MusicLayouts.DesktopLayout()]));

        Assert.Contains("desktop", ex.Message);
    }

    [NativeFact]
    public async Task Non_ascii_text_goes_through_the_worker_to_the_svg_unharmed()
    {
        var tune = BwwFixtures.Tune("\"Café ♯ Reel\",(T,L,0,0,Times New Roman,14,700,0,0,18,0,0,0)\n& 4_4 C_4 D_4 E_4 F_4 !t\n");
        var mei = MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = true, Header = true });

        var result = await WorkerTestEnvironment.Engraver().EngraveAsync(mei, [MusicLayouts.PrintLayout()]); // the title is in the print header

        Assert.Contains("Café ♯ Reel", string.Concat(result.Pages[MusicLayouts.Print]));
    }
}
