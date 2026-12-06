namespace BwwRender.Engraving;

/// <summary>
/// What one engraver call needs for a tune's sheets: <paramref name="Mei"/> is the main MEI (letters, the tune's own
/// line breaks, header) that the engraver is given; <paramref name="Layouts"/> are the four layouts in the order
/// desktop, print, phone, print-plain. A layout with a <see cref="EngraveLayout.Mei"/> engraves that MEI instead of the main one.
/// </summary>
public sealed record SheetLayouts(string Mei, IReadOnlyList<EngraveLayout> Layouts);

/// <summary>A tune engraved for the web and for print.</summary>
/// <param name="DesktopSvg">The single page of the desktop layout.</param>
/// <param name="PhoneSvg">The single page of the phone layout (reflowed to the narrow width).</param>
/// <param name="PrintLetters">The print pages with note letters.</param>
/// <param name="PrintPlain">The print pages without letters.</param>
/// <param name="Timeline">The tune's notes in playing order, for the player.</param>
/// <param name="Log">Verovio's log text.</param>
public sealed record EngravedTune(
    string DesktopSvg, string PhoneSvg, IReadOnlyList<string> PrintLetters, IReadOnlyList<string> PrintPlain,
    TimelineResult Timeline, string Log);

/// <summary>Score pages and the engraver's log.</summary>
public sealed record EngravedScore(
    string DesktopSvg, string PhoneSvg, IReadOnlyList<string> PrintLetters, IReadOnlyList<string> PrintPlain, string Log);

/// <summary>The sheet recipe: which MEI and layouts make a tune's web and print sheets.</summary>
public static class TuneSheets
{
    /// <summary>The score's lettered, reflowed and plain layouts in one engraver request.</summary>
    public static SheetLayouts ScoreLayouts(IReadOnlyList<MeiScorePart> parts)
    {
        var withBreaks = MeiWriter.WriteScore(parts, new MeiOptions { Letters = true, EncodedBreaks = true, Header = true });
        var reflowed = MeiWriter.WriteScore(parts, new MeiOptions { Letters = true, EncodedBreaks = false, Header = true });
        var plain = MeiWriter.WriteScore(parts, new MeiOptions { Letters = false, EncodedBreaks = true, Header = true });
        return new SheetLayouts(withBreaks,
        [
            MusicLayouts.ScoreDesktopLayout(),
            MusicLayouts.ScorePrintLayout(),
            MusicLayouts.ScorePhoneLayout() with { Mei = reflowed },
            MusicLayouts.ScorePrintLayout() with { Name = MusicLayouts.PrintPlain, Mei = plain },
        ]);
    }

    /// <summary>Engraves score pages in one call. Screen layouts must each fit one page.</summary>
    public static async Task<EngravedScore> EngraveScoreAsync(IReadOnlyList<MeiScorePart> parts, IEngraver engraver, CancellationToken ct = default)
    {
        var sheets = ScoreLayouts(parts);
        var result = await engraver.EngraveAsync(sheets.Mei, sheets.Layouts, ct).ConfigureAwait(false);
        return new EngravedScore(OnePage(result, MusicLayouts.Desktop), OnePage(result, MusicLayouts.Phone),
            result.Pages[MusicLayouts.Print], result.Pages[MusicLayouts.PrintPlain], result.Log);
    }

    /// <summary>
    /// The four layouts for a tune, in the order desktop, print, phone, print-plain. Desktop and print engrave the main
    /// MEI (letters, encoded breaks, header); phone carries MEI with letters reflowed (no encoded breaks); print-plain
    /// carries MEI without letters. The plain layout is the print layout under the name <see cref="MusicLayouts.PrintPlain"/>.
    /// </summary>
    public static SheetLayouts Layouts(BwwTune tune)
    {
        var withBreaks = MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = true, Header = true });
        var reflowed = MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = false, Header = true });
        var plain = MeiWriter.Write(tune, new MeiOptions { Letters = false, EncodedBreaks = true, Header = true });
        return new SheetLayouts(withBreaks,
        [
            MusicLayouts.DesktopLayout(),
            MusicLayouts.PrintLayout(),
            MusicLayouts.PhoneLayout() with { Mei = reflowed },
            MusicLayouts.PrintLayout() with { Name = MusicLayouts.PrintPlain, Mei = plain },
        ]);
    }

    /// <summary>
    /// Engraves a tune's sheets with one call to <paramref name="engraver"/> (all four layouts one after another).
    /// </summary>
    /// <exception cref="EngravingException">The desktop or the phone layout made more than one page, so the tune is too long for one screen page. The engraver's own failures pass through.</exception>
    public static async Task<EngravedTune> EngraveAsync(BwwTune tune, IEngraver engraver, CancellationToken ct = default)
    {
        var sheets = Layouts(tune);
        var result = await engraver.EngraveAsync(sheets.Mei, sheets.Layouts, ct).ConfigureAwait(false);
        return new EngravedTune(
            OnePage(result, MusicLayouts.Desktop), OnePage(result, MusicLayouts.Phone),
            result.Pages[MusicLayouts.Print], result.Pages[MusicLayouts.PrintPlain],
            Timeline.Build(tune), result.Log);
    }

    private static string OnePage(EngraveResult result, string layout)
    {
        var pages = result.Pages[layout];
        if (pages.Count != 1)
            throw new EngravingException($"The tune is too long for one screen page: the {layout} layout made {pages.Count} pages.");
        return pages[0];
    }
}
