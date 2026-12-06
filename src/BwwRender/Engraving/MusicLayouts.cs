namespace BwwRender.Engraving;

/// <summary>The Verovio option sets used for screen and print.</summary>
public static class MusicLayouts
{
    public const string Desktop = "desktop", Phone = "phone", Print = "print";

    /// <summary>The print layout of the MEI without letters (a layout name must be unique within one engrave call).</summary>
    public const string PrintPlain = "print-plain";

    public static EngraveLayout DesktopLayout() => new(Desktop, Screen(pageWidth: 2100, scale: 46, breaks: "encoded"));

    public static EngraveLayout PhoneLayout() => new(Phone, Screen(pageWidth: 1150, scale: 34, breaks: "auto"));

    /// <summary>A4 pages with the title header. 2100 x 2970 is A4 at one tenth of a millimetre per unit.</summary>
    public static EngraveLayout PrintLayout() => Paper(2100, 2970);

    /// <summary>US Letter pages with the title header (2159 x 2794 tenths of a millimetre); otherwise as <see cref="PrintLayout"/>.</summary>
    public static EngraveLayout LetterLayout() => Paper(2159, 2794);

    /// <summary>Screen and print layouts with space for letters between score staves.</summary>
    public static EngraveLayout ScoreDesktopLayout() => Score(DesktopLayout());
    public static EngraveLayout ScorePhoneLayout() => Score(PhoneLayout());
    public static EngraveLayout ScorePrintLayout() => Score(PrintLayout());

    private static EngraveLayout Score(EngraveLayout layout)
    {
        var options = new Dictionary<string, object>(layout.Options)
        {
            ["spacingStaff"] = 16,
            ["spacingSystem"] = 18,
        };
        return layout with { Options = options };
    }

    private static EngraveLayout Paper(int pageWidth, int pageHeight) => new(Print, new Dictionary<string, object>
    {
        ["pageWidth"] = pageWidth,
        ["pageHeight"] = pageHeight,
        ["scale"] = 50,
        ["breaks"] = "encoded",
        ["header"] = "auto",
        ["footer"] = "none",
        ["adjustPageHeight"] = false,
        ["pageMarginTop"] = 80,
        ["pageMarginBottom"] = 120,
        ["pageMarginLeft"] = 80,
        ["pageMarginRight"] = 80,
        ["graceFactor"] = 0.6,
        ["graceRhythmAlign"] = false,
        ["lyricSize"] = 3.2,
        ["lyricTopMinMargin"] = 1.0,
        ["svgViewBox"] = true,
    });

    private static Dictionary<string, object> Screen(int pageWidth, int scale, string breaks) => new()
    {
        ["pageWidth"] = pageWidth,
        ["pageHeight"] = 60000,
        ["scale"] = scale,
        ["breaks"] = breaks,
        ["header"] = "none",
        ["footer"] = "none",
        ["adjustPageHeight"] = true,
        ["pageMarginTop"] = 20,
        ["pageMarginBottom"] = 20,
        ["pageMarginLeft"] = 80,
        ["pageMarginRight"] = 80,
        ["graceFactor"] = 0.6,
        ["graceRhythmAlign"] = false,
        ["lyricSize"] = 3.2,
        ["lyricTopMinMargin"] = 1.0,
        ["svgViewBox"] = true,
    };
}
