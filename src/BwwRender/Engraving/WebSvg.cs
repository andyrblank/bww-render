using System.Text.RegularExpressions;

namespace BwwRender.Engraving;

/// <summary>
/// Prepares Verovio's SVG for inlining in a web page. Verovio's own ids are made unique per source and layout
/// (a set has several tunes, and the desktop and phone SVGs are both in the page), and anything that is not plain
/// engraved SVG is refused: Verovio never writes scripts or event handlers, so seeing one means something was injected.
/// </summary>
public static partial class WebSvg
{
    [GeneratedRegex(@"(?<=\s)id=""([^""]*)""")]
    private static partial Regex IdAttribute();

    [GeneratedRegex(@"<desc\b[^>]*>.*?</desc>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Description();

    [GeneratedRegex(@"<style\b.*?</style>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex StyleBlock();

    [GeneratedRegex(@"#([A-Za-z_][\w-]*)")]
    private static partial Regex StyleIdSelector();

    [GeneratedRegex(@"href=""#([^""]*)""")]
    private static partial Regex HrefReference();

    [GeneratedRegex(@"url\(#([^)""']*)\)")]
    private static partial Regex UrlReference();

    [GeneratedRegex(@"<[^>]*\son[a-z]+\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex EventHandler();

    [GeneratedRegex(@"<\s*(script|foreignObject|iframe|object|embed)\b|javascript:", RegexOptions.IgnoreCase)]
    private static partial Regex Dangerous();

    /// <param name="svg">One page of Verovio's SVG.</param>
    /// <param name="idPrefix">Put in front of every id and every reference to one, for example <c>m7-</c> or <c>m7p-</c>.</param>
    /// <param name="sourceId">The music source's id, written to the <c>data-music-source</c> attribute.</param>
    /// <param name="layout">"desktop" or "phone": becomes a CSS class and a data attribute so the stylesheet shows one of them.</param>
    /// <param name="label">The accessible name (for example "Scotland the Brave, sheet music with letters"). Null adds no role or name.</param>
    /// <returns>The SVG ready to inline, or null when the text is not plain engraved SVG.</returns>
    public static string? Prepare(string svg, string idPrefix, int sourceId, string layout, string? label = null)
    {
        var text = svg.TrimStart('﻿').Trim();
        if (!text.StartsWith("<svg", StringComparison.Ordinal) || text.Length < 5 || !(char.IsWhiteSpace(text[4]) || text[4] == '>')
            || Dangerous().IsMatch(text) || EventHandler().IsMatch(text))
        {
            return null;
        }

        var ids = IdAttribute().Matches(text).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        text = StyleBlock().Replace(text, block => StyleIdSelector().Replace(block.Value,
            m => ids.Contains(m.Groups[1].Value) ? $"#{idPrefix}{m.Groups[1].Value}" : m.Value));
        text = IdAttribute().Replace(text, m => $"id=\"{idPrefix}{m.Groups[1].Value}\"");
        text = HrefReference().Replace(text, m => $"href=\"#{idPrefix}{m.Groups[1].Value}\"");
        text = UrlReference().Replace(text, m => $"url(#{idPrefix}{m.Groups[1].Value})");
        // Verovio's <desc> reads "Engraved by Verovio 6.4.1[undefined]", which a screen reader would announce.
        text = Description().Replace(text, "");
        var name = label is null ? "" : $" role=\"img\" aria-label=\"{System.Net.WebUtility.HtmlEncode(label)}\"";
        return string.Concat(
            $"<svg class=\"kt-music kt-music--{layout}\" data-music-source=\"{sourceId}\" data-music-layout=\"{layout}\"{name}",
            text.AsSpan("<svg".Length));
    }
}
