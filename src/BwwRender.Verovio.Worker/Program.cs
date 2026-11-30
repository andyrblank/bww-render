// BwwRender.Verovio.Worker: engraves one request with native Verovio and exits.
//
//   BwwRender.Verovio.Worker --data <Verovio data folder> [--library <verovio library file>] [--include-log]
//
// stdin: {"mei": "...", "layouts": [{"name": "desktop", "options": {...}, "mei": "<optional MEI for this layout>"}]}
// stdout: {"ok": true, "pages": {"desktop": ["<svg>", ...]}, "log": "..."}
//      or {"ok": false, "error": "...", "log": "", "transient": false} with exit code 1.
// The worker starts, engraves, and exits: NativeWorkerEngraver runs one per call, so a crash or a hang ends only this
// process (the Verovio library is loaded here and nowhere else).
using System.Text.Json;
using BwwRender.Engraving;
using BwwRender.Verovio.Native;

string? data = null, library = null;
var includeLog = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--data" when i + 1 < args.Length: data = args[++i]; break;
        case "--library" when i + 1 < args.Length: library = args[++i]; break;
        case "--include-log": includeLog = true; break;
        default: return Fail($"Unknown argument '{args[i]}'.", transient: false, exitCode: 2);
    }
}

if (string.IsNullOrWhiteSpace(data))
    return Fail("The worker needs --data <Verovio data folder>.", transient: true, exitCode: 2);

string mei;
List<EngraveLayout> layouts;
try
{
    using var request = await JsonDocument.ParseAsync(Console.OpenStandardInput());
    var root = request.RootElement;
    mei = root.GetProperty("mei").GetString() ?? "";
    layouts = [];
    foreach (var layout in root.GetProperty("layouts").EnumerateArray())
    {
        var options = new Dictionary<string, object>();
        if (layout.TryGetProperty("options", out var o) && o.ValueKind == JsonValueKind.Object)
            foreach (var p in o.EnumerateObject()) options[p.Name] = p.Value.Clone();
        var own = layout.TryGetProperty("mei", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        layouts.Add(new EngraveLayout(layout.GetProperty("name").GetString() ?? "", options, own));
    }
}
catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
{
    return Fail($"Bad request: {ex.Message}", transient: false, exitCode: 1);
}

try
{
    var engraver = new NativeVerovioEngraver(new NativeVerovioOptions(data, library, MaxQueuedEngravings: 0, IncludeLog: includeLog));
    var result = await engraver.EngraveAsync(mei, layouts);
    return Write(json =>
    {
        json.WriteBoolean("ok", true);
        json.WriteStartObject("pages");
        foreach (var (name, pages) in result.Pages)
        {
            json.WriteStartArray(name);
            foreach (var page in pages) json.WriteStringValue(page);
            json.WriteEndArray();
        }
        json.WriteEndObject();
        json.WriteString("log", result.Log);
    }, 0);
}
catch (EngravingException ex)
{
    return Fail(ex.Message, ex.IsTransient, exitCode: 1);
}

static int Fail(string error, bool transient, int exitCode) => Write(json =>
{
    json.WriteBoolean("ok", false);
    json.WriteString("error", error);
    json.WriteString("log", "");
    json.WriteBoolean("transient", transient);
}, exitCode);

// One JSON object on stdout, written without reflection so the worker can be compiled ahead of time (Native AOT).
static int Write(Action<Utf8JsonWriter> body, int exitCode)
{
    using var stdout = Console.OpenStandardOutput();
    using (var json = new Utf8JsonWriter(stdout))
    {
        json.WriteStartObject();
        body(json);
        json.WriteEndObject();
    }

    stdout.Flush();
    return exitCode;
}
