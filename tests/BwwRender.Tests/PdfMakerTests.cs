using BwwRender;
using BwwRender.Engraving;
using BwwRender.Pdf;
using System.Runtime.Versioning;
using UglyToad.PdfPig;

namespace BwwRender.Tests;

[SupportedOSPlatform("windows")]
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("macos")]
public class PdfMakerTests
{
    private static string Page(string extra = "") =>
        $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 2100 2970"><rect x="100" y="100" width="1900" height="300" fill="black"/>{extra}</svg>""";

    /// <summary>How many filled vector paths the page draws (the SVG's shapes come out as paths, not as text).</summary>
    private static int FilledPaths(byte[] pdf, int pageIndex)
    {
        using var doc = PdfDocument.Open(pdf);
        return doc.GetPage(pageIndex + 1).Paths.Count(p => p.IsFilled);
    }

    [Fact]
    public void Makes_one_a4_page_per_svg()
    {
        var bytes = new SkiaPdfMaker().Make([Page(), Page(), Page()], null);

        using var pdf = PdfDocument.Open(bytes);
        Assert.Equal(3, pdf.NumberOfPages);
        var page = pdf.GetPage(1);
        Assert.Equal(595.28, page.Width, 0.5);
        Assert.Equal(841.89, page.Height, 0.5);
    }

    [Fact]
    public void Draws_the_svg_content()
    {
        var bytes = new SkiaPdfMaker().Make([Page()], null);

        Assert.True(FilledPaths(bytes, 0) > 0, "the black bar from the SVG should be drawn");
    }

    [Fact]
    public void The_key_line_is_real_text_on_every_page_when_given()
    {
        var bytes = new SkiaPdfMaker().Make([Page(), Page()], Letters.KeyLine);

        using var pdf = PdfDocument.Open(bytes);
        foreach (var page in pdf.GetPages())
        {
            var text = string.Join(" ", page.GetWords().Select(w => w.Text));
            Assert.Contains("HG = High G HA = High A G = Low G A = Low A DT = D throw DS = D strike", text);
            var bottom = page.GetWords().Min(w => w.BoundingBox.Bottom); // PDF origin is the bottom-left corner
            Assert.True(bottom < 80, "the key line sits near the bottom edge");
        }
    }

    [Fact]
    public void No_key_line_means_no_text()
    {
        var bytes = new SkiaPdfMaker().Make([Page()], null);

        using var pdf = PdfDocument.Open(bytes);
        Assert.Empty(pdf.GetPage(1).GetWords());
    }

    [Fact]
    public void Uses_the_use_elements_that_verovio_emits_for_glyphs()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" viewBox="0 0 2100 2970">
              <defs><symbol id="g1" overflow="inherit" viewBox="0 0 100 100"><path d="M0 0 H100 V100 H0 Z"/></symbol></defs>
              <g class="page-margin"><use xlink:href="#g1" x="200" y="200" width="800" height="800"/></g>
            </svg>
            """;

        var bytes = new SkiaPdfMaker().Make([svg], null);

        Assert.True(FilledPaths(bytes, 0) > 0, "the symbol used by the SVG should be drawn");
    }

    [Fact]
    public void Svg_text_is_drawn_with_the_bundled_font_not_whatever_the_system_has()
    {
        // Verovio asks for "Times, serif". Docker has no system fonts, so the PDF must carry its own.
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 2100 2970" font-family="Times, serif">
              <text x="200" y="300" font-size="120" fill="#1d4ed8">DT</text>
            </svg>
            """;

        var bytes = new SkiaPdfMaker().Make([svg], null);

        using var pdf = PdfDocument.Open(bytes);
        var letters = pdf.GetPage(1).Letters;
        Assert.Equal("DT", string.Concat(letters.Select(l => l.Value)));
        Assert.All(letters, l => Assert.Contains("Vera", l.FontName));
    }

    [Fact]
    public void Bold_svg_text_such_as_the_red_DT_and_DS_letters_uses_the_bundled_bold_font()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 2100 2970" font-family="Times, serif">
              <text x="200" y="300" font-size="120" fill="#c81e1e" font-weight="bold">DT</text>
            </svg>
            """;

        var bytes = new SkiaPdfMaker().Make([svg], null);

        using var pdf = PdfDocument.Open(bytes);
        var letters = pdf.GetPage(1).Letters;
        Assert.Equal("DT", string.Concat(letters.Select(l => l.Value)));
        Assert.All(letters, l => Assert.Contains("Vera", l.FontName));
    }

    [Fact]
    public void Rejects_an_svg_that_cannot_be_read()
    {
        Assert.Throws<InvalidOperationException>(() => new SkiaPdfMaker().Make(["not svg"], null));
    }

    [NativeFact]
    public async Task Prints_real_verovio_pages_with_notes_and_letters()
    {
        var tune = BwwFixtures.Load("auld-lang-syne");
        var mei = MeiWriter.Write(tune, new MeiOptions { Letters = true });
        var engraved = await WorkerTestEnvironment.Engraver().EngraveAsync(mei, [MusicLayouts.PrintLayout()]);
        var pages = engraved.Pages[MusicLayouts.Print];

        var bytes = new SkiaPdfMaker().Make(pages, Letters.KeyLine);

        using var pdf = PdfDocument.Open(bytes);
        Assert.Equal(pages.Count, pdf.NumberOfPages);
        Assert.True(FilledPaths(bytes, 0) > 20, "staves, notes and letters should be drawn");
        var text = string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text));
        Assert.Contains("Auld", text);
        Assert.Contains("DT", text);
    }
}
