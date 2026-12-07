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
    private const long MaxBwwmBytes = 4 * 1024 * 1024;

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

    /// <summary>
    /// Reads a version 1 .bwwm file and parses each part with compatibility checks against the first part.
    /// </summary>
    [JSExport]
    public static string OpenBwwm(byte[] bytes, bool letters, bool encodedBreaks)
    {
        if (bytes.LongLength > MaxBwwmBytes)
            return BwwmError($"This .bwwm file is too large ({bytes.LongLength} bytes; maximum is {MaxBwwmBytes}).");

        var text = BwwText.Decode(bytes, out var note);
        if (text is null) return BwwmError("This is not a text file, so it can't be a .bwwm arrangement.");

        BwwmDocument document;
        try
        {
            document = BwwmReader.Read(text);
        }
        catch (InvalidDataException ex)
        {
            return BwwmError(ex.Message);
        }

        var parts = new List<OpenBwwmPartResult>(document.Parts.Count);
        BwwmPart? reference = null;
        foreach (var part in document.Parts)
        {
            if (BwwLimits.CheckText(part.Bww) is { } tooLarge)
                return BwwmError($"Part '{part.Name}': {tooLarge.Message}");

            var tune = part.Parsed.Tune;
            var diagnostics = part.Parsed.Diagnostics.Concat(BwwLimits.CheckTune(tune)).ToList();
            var compat = reference is null
                ? new PartCompatibilityResult(true, true, null)
                : PartCompatibility.Check(reference.Name, reference.Parsed.Tune, part.Name, tune);
            reference ??= part;

            parts.Add(new OpenBwwmPartResult(
                Id: part.Id,
                Name: part.Name,
                Description: part.Description,
                Order: part.Order,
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
                Tempo: tune.Tempo,
                Bww: part.Bww,
                PlaysTogether: compat.PlaysTogether,
                Stacks: compat.Stacks,
                CompatibilityReason: compat.Reason));
        }

        var title = parts.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.Title))?.Title ?? "";
        var result = new OpenBwwmResult(true, note, title, parts);
        return JsonSerializer.Serialize(result, InteropJson.Default.OpenBwwmResult);
    }

    /// <summary>Combines aligned stackable parts into one multi-staff MEI score for Verovio.</summary>
    [JSExport]
    public static string CombineToScore(string requestJson)
    {
        ScoreRequest? request;
        try
        {
            request = JsonSerializer.Deserialize(requestJson, InteropJson.Default.ScoreRequest);
        }
        catch (JsonException ex)
        {
            return ScoreError($"Invalid score request: {ex.Message}");
        }

        if (request is null || request.Parts.Count < 2)
            return ScoreError("A stacked score requires at least two parts.");

        var scoreParts = new List<MeiScorePart>(request.Parts.Count);
        foreach (var input in request.Parts.OrderBy(p => p.Order))
        {
            if (BwwLimits.CheckText(input.Bww) is { } tooLarge)
                return ScoreError($"Part '{input.Name}': {tooLarge.Message}");

            var parsed = BwwParser.Parse(input.Bww);
            if (parsed.Diagnostics.FirstOrDefault() is { } problem)
                return ScoreError($"Part '{input.Name}', line {problem.Line}: {problem.Message}");

            var bwwmPart = new BwwmPart(input.Id, input.Name, input.Description, input.Order, input.Bww, parsed);
            scoreParts.Add(new MeiScorePart(input.SourceId, bwwmPart));
        }

        var reference = scoreParts[0].Part;
        foreach (var other in scoreParts.Skip(1))
        {
            var compat = PartCompatibility.Check(reference.Name, reference.Parsed.Tune, other.Part.Name, other.Part.Parsed.Tune);
            if (!compat.Stacks)
                return ScoreError(compat.Reason ?? $"Part '{other.Part.Name}' cannot be stacked with '{reference.Name}'.");
        }

        try
        {
            var mei = MeiWriter.WriteScore(scoreParts, new MeiOptions
            {
                Letters = request.Letters,
                EncodedBreaks = request.EncodedBreaks,
                Header = true,
            });
            return JsonSerializer.Serialize(new ScoreResult(true, null, mei), InteropJson.Default.ScoreResult);
        }
        catch (ArgumentException ex)
        {
            return ScoreError(ex.Message);
        }
    }

    /// <summary>Builds a version 1 BWWM XML document from individual BWW part texts.</summary>
    [JSExport]
    public static string BuildBwwm(string requestJson)
    {
        BuildBwwmRequest? request;
        try
        {
            request = JsonSerializer.Deserialize(requestJson, InteropJson.Default.BuildBwwmRequest);
        }
        catch (JsonException ex)
        {
            return BuildBwwmError($"Invalid BWWM request: {ex.Message}");
        }

        if (request is null || request.Parts.Count == 0)
            return BuildBwwmError("At least one part is required to build a .bwwm file.");

        try
        {
            var xml = BwwmWriter.Write(request.Parts);
            return JsonSerializer.Serialize(new BuildBwwmResult(true, null, xml), InteropJson.Default.BuildBwwmResult);
        }
        catch (ArgumentException ex)
        {
            return BuildBwwmError(ex.Message);
        }
    }

    /// <summary>The engine's engraver version, so a page can cache engravings per version.</summary>
    [JSExport]
    public static string EngraverVersion() => Engraving.EngraverVersion.Current;

    /// <summary>
    /// The Verovio option sets the sites engrave with, as JSON <c>{ desktop, phone, print, scoreDesktop, scorePhone, scorePrint }</c>:
    /// <see cref="MusicLayouts"/>, so JavaScript repeats nothing.
    /// </summary>
    [JSExport]
    public static string Layouts()
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            var layouts = new (string Key, EngraveLayout Layout)[]
            {
                ("desktop", MusicLayouts.DesktopLayout()),
                ("phone", MusicLayouts.PhoneLayout()),
                ("print", MusicLayouts.PrintLayout()),
                ("scoreDesktop", MusicLayouts.ScoreDesktopLayout()),
                ("scorePhone", MusicLayouts.ScorePhoneLayout()),
                ("scorePrint", MusicLayouts.ScorePrintLayout()),
            };
            foreach (var (keyName, layout) in layouts)
            {
                json.WriteStartObject(keyName);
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

    private static string BwwmError(string message) =>
        JsonSerializer.Serialize(new OpenBwwmResult(false, message, "", []), InteropJson.Default.OpenBwwmResult);

    private static string ScoreError(string message) =>
        JsonSerializer.Serialize(new ScoreResult(false, message, ""), InteropJson.Default.ScoreResult);

    private static string BuildBwwmError(string message) =>
        JsonSerializer.Serialize(new BuildBwwmResult(false, message, ""), InteropJson.Default.BuildBwwmResult);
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

public sealed record OpenBwwmPartResult(
    string Id,
    string Name,
    string? Description,
    int Order,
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
    int? Tempo,
    string Bww,
    bool PlaysTogether,
    bool Stacks,
    string? CompatibilityReason);

public sealed record OpenBwwmResult(
    bool Ok,
    string? Note,
    string Title,
    IReadOnlyList<OpenBwwmPartResult> Parts);

public sealed record ScorePartInput(long SourceId, string Id, string Name, string? Description, int Order, string Bww);

public sealed record ScoreRequest(IReadOnlyList<ScorePartInput> Parts, bool Letters, bool EncodedBreaks);

public sealed record ScoreResult(bool Ok, string? Note, string Mei);

public sealed record BuildBwwmRequest(IReadOnlyList<BwwmPartInput> Parts);

public sealed record BuildBwwmResult(bool Ok, string? Note, string Xml);

/// <summary>Source-generated JSON, so trimming keeps what serialisation needs.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(OpenResult))]
[JsonSerializable(typeof(OpenBwwmResult))]
[JsonSerializable(typeof(ScoreRequest))]
[JsonSerializable(typeof(ScoreResult))]
[JsonSerializable(typeof(BuildBwwmRequest))]
[JsonSerializable(typeof(BuildBwwmResult))]
internal sealed partial class InteropJson : JsonSerializerContext;
