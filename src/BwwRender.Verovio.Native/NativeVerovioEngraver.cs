
using System.Runtime.InteropServices;
using System.Text.Json;
using BwwRender.Engraving;
using static BwwRender.Verovio.Native.VerovioNativeMethods;

namespace BwwRender.Verovio.Native;

/// <summary>How <see cref="NativeVerovioEngraver"/> finds Verovio.</summary>
/// <param name="ResourcePath">
/// Verovio's <c>data</c> folder (the SMuFL fonts and text metrics), from the same Verovio release as the library.
/// Required. Relative paths are resolved against <paramref name="BaseDirectory"/>.
/// </param>
/// <param name="LibraryPath">
/// The Verovio shared library file (<c>verovio.dll</c>, <c>libverovio.so</c>, <c>libverovio.dylib</c>). Null or empty
/// means the operating system's usual search for <c>verovio</c>, starting in the application folder. The first engraver
/// created in a process decides the file for the whole process.
/// </param>
/// <param name="MaxQueuedEngravings">How many calls may wait for the engraving slot before <c>EngravingBusyException</c>.</param>
/// <param name="BaseDirectory">What relative paths are resolved against. Null means the current directory.</param>
/// <param name="IncludeLog">
/// Return Verovio's warnings (layout notes such as "Justification is highly compressed") as the result's <c>Log</c>.
/// Off by default. Either way they are kept off this process's stderr.
/// </param>
internal sealed record NativeVerovioOptions(
    string ResourcePath,
    string? LibraryPath = null,
    int MaxQueuedEngravings = 8,
    string? BaseDirectory = null,
    bool IncludeLog = false)
{
    internal string ResolvedResourcePath => Path.GetFullPath(ResourcePath.Trim(), Root);

    internal string? ResolvedLibraryPath =>
        string.IsNullOrWhiteSpace(LibraryPath) ? null : Path.GetFullPath(LibraryPath.Trim(), Root);

    private string Root => string.IsNullOrWhiteSpace(BaseDirectory) ? Directory.GetCurrentDirectory() : BaseDirectory;
}

/// <summary>
/// Engraves MEI by calling Verovio's C API inside this process. It is internal to the engraving worker, which runs it in
/// a process of its own (<c>NativeWorkerEngraver</c>) because of what in-process costs: no isolation, so a
/// crash inside Verovio ends the process, and a call cannot be stopped part way (there is no timeout). One engraving
/// runs at a time in the whole process, because Verovio's log is process-wide.
/// </summary>
internal sealed class NativeVerovioEngraver : IEngraver
{
    private static readonly SemaphoreSlim Gate = new(1);
    private static readonly object LoadLock = new();
    private static string? _loadedLibraryPath;
    private static bool _loaded;

    private readonly NativeVerovioOptions _options;
    private readonly int _admissionLimit;
    private int _admitted;

    public NativeVerovioEngraver(NativeVerovioOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.ResourcePath))
            throw new ArgumentException("Set ResourcePath to Verovio's data folder.", nameof(options));
        _options = options;
        _admissionLimit = 1 + Math.Max(0, options.MaxQueuedEngravings);
    }

    public async Task<EngraveResult> EngraveAsync(string mei, IReadOnlyList<EngraveLayout> layouts, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mei);
        ArgumentNullException.ThrowIfNull(layouts);
        if (Interlocked.Increment(ref _admitted) > _admissionLimit)
        {
            Interlocked.Decrement(ref _admitted);
            throw new EngravingBusyException();
        }

        var acquired = false;
        try
        {
            await Gate.WaitAsync(ct);
            acquired = true;
            EnsureLoaded();
            return await Task.Run(() => Engrave(mei, layouts), ct);
        }
        finally
        {
            if (acquired) Gate.Release();
            Interlocked.Decrement(ref _admitted);
        }
    }

    /// <summary>The Verovio version of the loaded library, for health checks and logs.</summary>
    public string Version()
    {
        EnsureLoaded();
        var toolkit = NewToolkit();
        try { return Text(vrvToolkit_getVersion(toolkit)); }
        finally { vrvToolkit_destructor(toolkit); }
    }

    private EngraveResult Engrave(string mei, IReadOnlyList<EngraveLayout> layouts)
    {
        // One new toolkit per layout, its options, the layout's MEI (or the shared one),
        // every page, and (with IncludeLog) the toolkit's log prefixed with the layout name.
        var pages = new Dictionary<string, IReadOnlyList<string>>();
        var log = new List<string>();
        foreach (var layout in layouts)
        {
            var toolkit = NewToolkit();
            try
            {
                vrvToolkit_setOptions(toolkit, OptionsJson(layout.Options));
                if (!vrvToolkit_loadData(toolkit, layout.Mei ?? mei))
                {
                    throw new EngravingException(Join($"Engraving failed: Verovio could not load the music ({layout.Name}).",
                        Text(vrvToolkit_getLog(toolkit))));
                }

                var count = vrvToolkit_getPageCount(toolkit);
                var list = new List<string>(Math.Max(0, count));
                for (var n = 1; n <= count; n++) list.Add(Text(vrvToolkit_renderToSVG(toolkit, n, false)));
                var text = Text(vrvToolkit_getLog(toolkit)); // also clears Verovio's buffer
                if (_options.IncludeLog && text.Length > 0) log.Add($"[{layout.Name}] {text}");
                if (list.Count == 0)
                    throw new EngravingException(Join($"The engraver returned no pages for the '{layout.Name}' layout.", string.Join("\n", log)));
                pages[layout.Name] = list;
            }
            finally
            {
                vrvToolkit_destructor(toolkit);
            }
        }

        return new EngraveResult(pages, string.Join("\n", log));
    }

    private nint NewToolkit()
    {
        var resources = _options.ResolvedResourcePath;
        if (!Directory.Exists(resources))
            throw new EngravingException($"Verovio's data folder was not found: '{resources}'.", isTransient: true);
        var toolkit = vrvToolkit_constructorResourcePath(resources);
        if (toolkit == 0) throw new EngravingException($"Verovio could not start with the data folder '{resources}'.", isTransient: true);
        return toolkit;
    }

    private void EnsureLoaded()
    {
        lock (LoadLock)
        {
            var wanted = _options.ResolvedLibraryPath;
            if (_loaded)
            {
                if (wanted is not null && !string.Equals(wanted, _loadedLibraryPath, StringComparison.OrdinalIgnoreCase))
                    throw new EngravingException($"Verovio is already loaded from '{_loadedLibraryPath ?? "the default search"}' in this process; '{wanted}' cannot be loaded as well.");
                return;
            }

            if (wanted is not null)
            {
                if (!File.Exists(wanted)) throw new EngravingException($"The Verovio library was not found: '{wanted}'.", isTransient: true);
                NativeLibrary.SetDllImportResolver(typeof(NativeVerovioEngraver).Assembly, (name, _, _) =>
                    name == LibraryName ? NativeLibrary.Load(wanted) : 0);
            }

            try
            {
                // Keep Verovio's warnings in its buffer (returned as the result's Log) instead of on this process's stderr.
                enableLogToBuffer(true);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                throw new EngravingException(
                    $"Could not load the Verovio library ({wanted ?? LibraryName}): {ex.Message}. Build it as described in bww-render's native/README.md.",
                    ex, isTransient: true);
            }

            _loadedLibraryPath = wanted;
            _loaded = true;
        }
    }

    /// <summary>
    /// Verovio's options as a JSON object, written without reflection so the native worker can be compiled ahead of
    /// time. Values are the JSON scalars Verovio takes (strings, numbers, booleans) or already-parsed JSON.
    /// </summary>
    internal static string OptionsJson(IReadOnlyDictionary<string, object> options)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            foreach (var (name, value) in options)
            {
                json.WritePropertyName(name);
                switch (value)
                {
                    case JsonElement element: element.WriteTo(json); break;
                    case string s: json.WriteStringValue(s); break;
                    case bool b: json.WriteBooleanValue(b); break;
                    case int i: json.WriteNumberValue(i); break;
                    case long l: json.WriteNumberValue(l); break;
                    case double d: json.WriteNumberValue(d); break;
                    case float f: json.WriteNumberValue(f); break;
                    case decimal m: json.WriteNumberValue(m); break;
                    case null: json.WriteNullValue(); break;
                    default: throw new ArgumentException($"Verovio option '{name}' has a {value.GetType().Name} value; use a string, number or boolean.", nameof(options));
                }
            }

            json.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string Join(params string[] parts) =>
        string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));
}
