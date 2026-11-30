using System.Text.Json;
using BwwRender.Engraving;

namespace BwwRender.Verovio;

/// <summary>
/// The JSON protocol the engraving worker (BwwRender.Verovio.Worker) speaks: one request object on
/// stdin, <c>{"mei": "...", "layouts": [{"name", "options", "mei"?}]}</c>, and one response object on stdout,
/// <c>{"ok": true, "pages": {"layout": ["&lt;svg&gt;", ...]}, "log": "..."}</c> or
/// <c>{"ok": false, "error": "...", "log": "...", "transient": false}</c>.
/// </summary>
internal static class HelperProtocol
{
    private static readonly JsonSerializerOptions OmitNulls = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static string Request(string mei, IReadOnlyList<EngraveLayout> layouts) => JsonSerializer.Serialize(new
    {
        mei,
        layouts = layouts.Select(l => new { name = l.Name, options = l.Options, mei = l.Mei }),
    }, OmitNulls);

    /// <summary>
    /// Turns the worker's output into pages, or throws <see cref="EngravingException"/>. The worker's errors are whole
    /// sentences ("Engraving failed: Verovio could not load the music (desktop).") and are passed on as they are.
    /// </summary>
    public static EngraveResult Read(ProcessOutput output, IReadOnlyList<EngraveLayout> layouts, int timeoutSeconds)
    {
        if (output.TimedOut)
        {
            throw new EngravingException($"Engraving timed out after {timeoutSeconds} seconds.", isTransient: true);
        }

        JsonDocument? json = null;
        try
        {
            try { json = JsonDocument.Parse(output.StdOut); }
            catch (JsonException) { /* handled below */ }

            if (json is not null && json.RootElement.ValueKind == JsonValueKind.Object)
            {
                var root = json.RootElement;
                var ok = root.TryGetProperty("ok", out var okValue) && okValue.ValueKind == JsonValueKind.True;
                var log = root.TryGetProperty("log", out var logValue) && logValue.ValueKind == JsonValueKind.String ? logValue.GetString() ?? "" : "";
                if (!ok)
                {
                    var error = root.TryGetProperty("error", out var errorValue) ? errorValue.GetString() : "unknown error";
                    var transient = root.TryGetProperty("transient", out var t) && t.ValueKind == JsonValueKind.True;
                    throw new EngravingException(Join(error ?? "unknown error", log, output.StdErr), isTransient: transient);
                }

                return ReadPages(root, layouts, log);
            }

            if (output.ExitCode != 0)
            {
                throw new EngravingException(Join($"The engraving worker failed with exit code {output.ExitCode}.", output.StdOut, output.StdErr), isTransient: true);
            }

            throw new EngravingException(Join("The engraving worker returned output that is not JSON.", Snippet(output.StdOut), output.StdErr));
        }
        finally
        {
            json?.Dispose();
        }
    }

    private static EngraveResult ReadPages(JsonElement root, IReadOnlyList<EngraveLayout> layouts, string log)
    {
        var pages = new Dictionary<string, IReadOnlyList<string>>();
        if (root.TryGetProperty("pages", out var pagesElement) && pagesElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in pagesElement.EnumerateObject())
            {
                pages[property.Name] = property.Value.EnumerateArray().Select(e => e.GetString() ?? "").ToList();
            }
        }

        foreach (var layout in layouts)
        {
            if (!pages.TryGetValue(layout.Name, out var list) || list.Count == 0)
            {
                throw new EngravingException(Join($"The engraver returned no pages for the '{layout.Name}' layout.", log));
            }
        }

        return new EngraveResult(pages, log);
    }

    private static string Snippet(string text) => text.Length <= 200 ? text : text[..200] + "...";

    public static string Join(params string[] parts) => string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));
}

/// <summary>Caps the worker processes one engraver runs at once, and refuses calls beyond the queue.</summary>
internal sealed class HelperGate(int maxConcurrent, int maxQueued)
{
    private readonly int _admissionLimit = Math.Max(1, maxConcurrent) + Math.Max(0, maxQueued);
    private readonly SemaphoreSlim _gate = new(Math.Max(1, maxConcurrent));
    private int _admitted;

    public async Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        if (Interlocked.Increment(ref _admitted) > _admissionLimit)
        {
            Interlocked.Decrement(ref _admitted);
            throw new EngravingBusyException();
        }

        var acquired = false;
        try
        {
            await _gate.WaitAsync(ct);
            acquired = true;
            return await work();
        }
        finally
        {
            if (acquired) _gate.Release();
            Interlocked.Decrement(ref _admitted);
        }
    }
}
