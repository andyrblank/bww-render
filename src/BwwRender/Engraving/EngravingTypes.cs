namespace BwwRender.Engraving;

/// <summary>
/// One set of Verovio options and the name its pages come back under. <paramref name="Mei"/> replaces the request's MEI
/// for this layout, so one engraver call can engrave several variants of the same tune.
/// </summary>
public sealed record EngraveLayout(string Name, IReadOnlyDictionary<string, object> Options, string? Mei = null);

/// <summary>The engraved SVG pages per layout name, and Verovio's log text.</summary>
public sealed record EngraveResult(IReadOnlyDictionary<string, IReadOnlyList<string>> Pages, string Log);

/// <summary>The engraver could not produce pages. The message includes the backend's error and log text.</summary>
public class EngravingException(string message, Exception? inner = null, bool isTransient = false) : Exception(message, inner)
{
    /// <summary>True when trying again later may work (a timeout, a full queue, a helper that could not start).</summary>
    public bool IsTransient { get; } = isTransient;
}

/// <summary>Too many engravings are waiting already.</summary>
public sealed class EngravingBusyException() : EngravingException("The engraving queue is full. Try again shortly.", isTransient: true);

/// <summary>Turns MEI into SVG pages. BwwRender.Verovio has the backends.</summary>
public interface IEngraver
{
    /// <summary>Engraves MEI into SVG pages, once for every layout.</summary>
    Task<EngraveResult> EngraveAsync(string mei, IReadOnlyList<EngraveLayout> layouts, CancellationToken ct = default);
}

/// <summary>Turns SVG pages into one PDF. BwwRender.Pdf has the Svg.Skia implementation.</summary>
public interface IPdfMaker
{
    /// <param name="svgPages">One SVG per PDF page, in order.</param>
    /// <param name="keyLine">Text drawn centred near the bottom of every page, or null for none.</param>
    byte[] Make(IReadOnlyList<string> svgPages, string? keyLine);
}
