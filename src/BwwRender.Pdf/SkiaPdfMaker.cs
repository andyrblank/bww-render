using System.Text.RegularExpressions;
using BwwRender.Engraving;
using SkiaSharp;
using Svg.Skia;
using Svg.Skia.TypefaceProviders;

namespace BwwRender.Pdf;

/// <summary>
/// Draws Verovio's SVG pages onto PDF pages (A4 unless told otherwise) with Svg.Skia and SkiaSharp. Each SVG is scaled
/// to the page width. All text is drawn with a bundled font (Bitstream Vera Sans) so a machine without fonts, such as a
/// Docker container, matches a desktop.
/// </summary>
public sealed partial class SkiaPdfMaker : IPdfMaker
{
    /// <summary>A4 in PDF points.</summary>
    public const float A4Width = 595.28f, A4Height = 841.89f;

    /// <summary>US Letter in PDF points.</summary>
    public const float LetterWidth = 612f, LetterHeight = 792f;

    private const float KeyFontSize = 9f, KeyBottomMargin = 26f;

    /// <summary>A maker for A4 pages.</summary>
    public SkiaPdfMaker() : this(A4Width, A4Height)
    {
    }

    /// <summary>A maker for pages of the given size in PDF points (1/72 inch).</summary>
    public SkiaPdfMaker(float pageWidth, float pageHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageHeight);
        PageWidth = pageWidth;
        PageHeight = pageHeight;
    }

    public float PageWidth { get; }

    public float PageHeight { get; }

    private float KeyMaxWidth => PageWidth - 60f;

    private static readonly Lazy<byte[]> FontBytes = new(() => LoadFontBytes("Vera.ttf"));
    private static readonly Lazy<byte[]> BoldFontBytes = new(() => LoadFontBytes("VeraBd.ttf"));
    private static readonly Lazy<SKTypeface> Font = new(() => SKTypeface.FromData(SKData.CreateCopy(FontBytes.Value)) ?? SKTypeface.Default);

    [GeneratedRegex("font-family=\"[^\"]*\"")]
    private static partial Regex FontFamilyAttribute();

    public byte[] Make(IReadOnlyList<string> svgPages, string? keyLine)
    {
        using var output = new MemoryStream();
        using (var document = SKDocument.CreatePdf(output))
        {
            foreach (var page in svgPages)
            {
                using var svg = new SKSvg();
                // Verovio asks for "Times, serif", which Docker does not have. Use the bundled font for all text.
                var providers = svg.Settings.TypefaceProviders ??= [];
                providers.Insert(0, new CustomTypefaceProvider(new MemoryStream(FontBytes.Value)));
                providers.Insert(0, new CustomTypefaceProvider(new MemoryStream(BoldFontBytes.Value)));
                var picture = LoadPicture(svg, FontFamilyAttribute().Replace(page, $"font-family=\"{Font.Value.FamilyName}\""));
                var bounds = picture.CullRect;
                var canvas = document.BeginPage(PageWidth, PageHeight);
                canvas.Save();
                canvas.Scale(PageWidth / bounds.Width);
                canvas.DrawPicture(picture);
                canvas.Restore();
                if (!string.IsNullOrEmpty(keyLine)) DrawKeyLine(canvas, keyLine);
                document.EndPage();
            }

            document.Close();
        }

        return output.ToArray();
    }

    private static SKPicture LoadPicture(SKSvg svg, string text)
    {
        SKPicture? picture;
        try
        {
            picture = svg.FromSvg(text);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidOperationException("The SVG page could not be read: " + ex.Message, ex);
        }

        if (picture is null || picture.CullRect.Width <= 0)
        {
            throw new InvalidOperationException("The SVG page could not be read: it has no drawable size.");
        }

        return picture;
    }

    private void DrawKeyLine(SKCanvas canvas, string text)
    {
        using var font = new SKFont(Font.Value, KeyFontSize);
        var width = font.MeasureText(text);
        if (width > KeyMaxWidth) font.Size = KeyFontSize * KeyMaxWidth / width;
        using var paint = new SKPaint { Color = new SKColor(0x33, 0x33, 0x33), IsAntialias = true };
        canvas.DrawText(text, PageWidth / 2, PageHeight - KeyBottomMargin, SKTextAlign.Center, font, paint);
    }

    private static byte[] LoadFontBytes(string name)
    {
        using var stream = typeof(SkiaPdfMaker).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The bundled PDF font ({name}) is missing from the assembly.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
