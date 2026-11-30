using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;
using BwwRender.Engraving;

namespace BwwRender.Browser;

/// <summary>
/// What JavaScript can call. Everything runs in the browser: a file the user opens is never uploaded. Results are JSON
/// strings so the JS side needs no marshalling beyond strings and bytes.
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class BwwInterop
{
    /// <summary>
    /// Reads the bytes of a .bww file (UTF-8, else Windows-1252) and returns JSON:
    /// <c>{ ok, note, title, type, composer, meters, bars, notes, diagnostics: [{line, column, message}], barIssues: [..],
    /// mei, timeline, tempo }</c>; <c>tempo</c> is the tune's TuneTempo header (quarter-note beats per minute) or null. <c>mei</c> is ready for Verovio's <c>loadData</c>.
    /// </summary>
    [JSExport]
    public static string Open(byte[] bytes, bool letters, bool encodedBreaks)
    {
        var text = BwwText.Decode(bytes, out var note);
        if (text is null) return Error("This is not a text file, so it can't be a .bww tune.");
        if (BwwLimits.CheckText(text) is { } tooLarge) return Error(tooLarge.Message);

        var parsed = BwwParser.Parse(text);
        var tune = parsed.Tune;
        var diagnostics = parsed.Diagnostics.Concat(BwwLimits.CheckTune(tune)).ToList();
        var result = new OpenResult(
            Ok: true,
            Note: note,
            Title: tune.Title,
            Type: tune.TuneType,
            Composer: tune.Composer,
            Meters: tune.Meters.Select(m => m.ToString()).ToList(),
            Bars: tune.Measures.Count,
            Notes: tune.Notes.Count(),
            Diagnostics: diagnostics.Select(d => new Diagnostic(d.Line, d.Column, d.Message)).ToList(),
            BarIssues: BarCheck.Run(tune).Select(b => b.Message).ToList(),
            Mei: MeiWriter.Write(tune, new MeiOptions { Letters = letters, EncodedBreaks = encodedBreaks, Header = true }),
            Timeline: Timeline.Build(tune),
            Tempo: tune.Tempo);
        return JsonSerializer.Serialize(result, InteropJson.Default.OpenResult);
    }

    /// <summary>The engine's engraver version, so a page can cache engravings per version.</summary>
    [JSExport]
    public static string EngraverVersion() => Engraving.EngraverVersion.Current;

    /// <summary>
    /// The Verovio option sets the sites engrave with, as JSON <c>{ desktop, phone, print }</c> (each an object of
    /// Verovio options): <see cref="MusicLayouts"/>, so JavaScript repeats nothing.
    /// </summary>
    [JSExport]
    public static string Layouts()
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            foreach (var layout in new[] { MusicLayouts.DesktopLayout(), MusicLayouts.PhoneLayout(), MusicLayouts.PrintLayout() })
            {
                json.WriteStartObject(layout.Name);
                foreach (var (key, value) in layout.Options)
                {
                    switch (value)
                    {
                        case string s: json.WriteString(key, s); break;
                        case bool b: json.WriteBoolean(key, b); break;
                        case int i: json.WriteNumber(key, i); break;
                        case double d: json.WriteNumber(key, d); break;
                        default: throw new InvalidOperationException($"Layout option {key} has an unsupported type {value.GetType().Name}.");
                    }
                }
                json.WriteEndObject();
            }
            json.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string Error(string message) =>
        JsonSerializer.Serialize(new OpenResult(false, message, "", "", "", [], 0, 0, [], [], "", null), InteropJson.Default.OpenResult);
}

public sealed record Diagnostic(int Line, int Column, string Message);

public sealed record OpenResult(
    bool Ok,
    string? Note,
    string Title,
    string Type,
    string Composer,
    IReadOnlyList<string> Meters,
    int Bars,
    int Notes,
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyList<string> BarIssues,
    string Mei,
    TimelineResult? Timeline,
    int? Tempo = null);

/// <summary>Source-generated JSON, so trimming keeps what serialisation needs.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(OpenResult))]
internal sealed partial class InteropJson : JsonSerializerContext;
