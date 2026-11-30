namespace BwwRender;

/// <summary>
/// Size caps that keep an oversize BWW from reaching the engraver. Real tunes are about 2 KB and a few hundred notes;
/// the defaults leave 5 to 10 times that.
/// </summary>
/// <param name="MaxBwwChars">Longest BWW text accepted, in characters.</param>
/// <param name="MaxNotes">Most melody notes in one tune.</param>
/// <param name="MaxBars">Most bars in one tune.</param>
public sealed record BwwLimitOptions(int MaxBwwChars = 128 * 1024, int MaxNotes = 3000, int MaxBars = 400)
{
    public static BwwLimitOptions Default { get; } = new();
}

/// <summary>Checks a tune against <see cref="BwwLimitOptions"/>.</summary>
public static class BwwLimits
{
    /// <summary>A diagnostic when the text is longer than the cap. Cheap: run it before parsing.</summary>
    public static BwwDiagnostic? CheckText(string text, BwwLimitOptions? options = null)
    {
        options ??= BwwLimitOptions.Default;
        return text.Length > options.MaxBwwChars
            ? new BwwDiagnostic(1, 1, $"This tune is too large: {Kb(text.Length)} KB of text, and the limit is {Kb(options.MaxBwwChars)} KB. Check that it is a .bww tune.")
            : null;
    }

    /// <summary>Diagnostics when the parsed tune has more notes or bars than the caps allow.</summary>
    public static IEnumerable<BwwDiagnostic> CheckTune(BwwTune tune, BwwLimitOptions? options = null)
    {
        options ??= BwwLimitOptions.Default;
        var notes = tune.Notes.Count();
        if (notes > options.MaxNotes)
            yield return new BwwDiagnostic(1, 1, $"This tune has too many notes: {notes}, and the limit is {options.MaxNotes} notes.");
        if (tune.Measures.Count > options.MaxBars)
            yield return new BwwDiagnostic(1, 1, $"This tune has too many bars: {tune.Measures.Count}, and the limit is {options.MaxBars} bars.");
    }

    private static int Kb(int chars) => Math.Max(1, (chars + 1023) / 1024);
}
