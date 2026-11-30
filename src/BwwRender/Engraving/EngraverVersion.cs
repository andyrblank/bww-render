namespace BwwRender.Engraving;

/// <summary>
/// The version of everything that shapes the engraved files: <c>MeiWriter</c>, <c>Timeline</c>, <c>MusicLayouts</c>,
/// <see cref="Letters.KeyLine"/> and the pinned Verovio release (<see cref="Verovio"/>). An application that
/// caches engraved files can store this with them and engrave again when it changes. <c>EngraverVersionTests</c> fails
/// when the output changes and this does not.
/// </summary>
public static class EngraverVersion
{
    public const string Current = "2026-11-25.3";

    /// <summary>The Verovio release the engraver is built against (<c>native/build-verovio.sh</c> builds this version).</summary>
    public const string Verovio = "6.4.1";
}
