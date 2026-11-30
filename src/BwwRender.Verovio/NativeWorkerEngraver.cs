using BwwRender.Engraving;

namespace BwwRender.Verovio;

/// <summary>How <see cref="NativeWorkerEngraver"/> runs BwwRender.Verovio.Worker.</summary>
/// <param name="Worker">
/// The worker: <c>BwwRender.Verovio.Worker.dll</c> (run with <paramref name="Dotnet"/>) or its executable. Relative paths
/// are resolved against <paramref name="BaseDirectory"/>.
/// </param>
/// <param name="VerovioData">Verovio's <c>data</c> folder, from the same release as the library (required).</param>
/// <param name="VerovioLibrary">The Verovio shared library file; null or empty means the usual search for <c>verovio</c>.</param>
/// <param name="TimeoutSeconds">How long one worker process may run before it is killed.</param>
/// <param name="MaxConcurrentEngravings">How many worker processes one engraver runs at once.</param>
/// <param name="MaxQueuedEngravings">How many more calls may wait for a slot before <c>EngravingBusyException</c>.</param>
/// <param name="IncludeLog">Return Verovio's warnings as the result's <c>Log</c> (off by default).</param>
/// <param name="Dotnet">The <c>dotnet</c> host used for a <c>.dll</c> worker.</param>
/// <param name="BaseDirectory">What relative paths are resolved against. Null means the current directory.</param>
public sealed record NativeWorkerOptions(
    string Worker,
    string VerovioData,
    string? VerovioLibrary = null,
    int TimeoutSeconds = 30,
    int MaxConcurrentEngravings = 2,
    int MaxQueuedEngravings = 8,
    bool IncludeLog = false,
    string Dotnet = "dotnet",
    string? BaseDirectory = null)
{
    /// <summary>The program and arguments that start one worker.</summary>
    public (string FileName, IReadOnlyList<string> Arguments) Command()
    {
        var worker = Full(Worker);
        var arguments = new List<string> { "--data", Full(VerovioData) };
        if (!string.IsNullOrWhiteSpace(VerovioLibrary)) arguments.AddRange(["--library", Full(VerovioLibrary)]);
        if (IncludeLog) arguments.Add("--include-log");
        return worker.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? (Dotnet, [worker, .. arguments])
            : (worker, arguments);
    }

    private string Full(string path) =>
        Path.GetFullPath(path.Trim(), string.IsNullOrWhiteSpace(BaseDirectory) ? Directory.GetCurrentDirectory() : BaseDirectory);
}

/// <summary>
/// Engraves with native Verovio in a separate process: BwwRender.Verovio.Worker loads Verovio's library, engraves one
/// request and exits. A Verovio crash ends only that process (reported as a transient <see cref="EngravingException"/>),
/// and a worker that runs past <see cref="NativeWorkerOptions.TimeoutSeconds"/> is killed. The speed is close to
/// in-process native (see native/README.md).
/// </summary>
public sealed class NativeWorkerEngraver(IProcessRunner runner, NativeWorkerOptions options) : IEngraver
{
    private readonly HelperGate _gate = new(options.MaxConcurrentEngravings, options.MaxQueuedEngravings);

    /// <summary>An engraver that runs real processes.</summary>
    public NativeWorkerEngraver(NativeWorkerOptions options) : this(new SystemProcessRunner(), options)
    {
    }

    public Task<EngraveResult> EngraveAsync(string mei, IReadOnlyList<EngraveLayout> layouts, CancellationToken ct = default) =>
        _gate.RunAsync(() => EngraveCoreAsync(mei, layouts, ct), ct);

    private async Task<EngraveResult> EngraveCoreAsync(string mei, IReadOnlyList<EngraveLayout> layouts, CancellationToken ct)
    {
        var (fileName, arguments) = options.Command();
        ProcessOutput output;
        try
        {
            output = await runner.RunAsync(new ProcessRequest(fileName, arguments, HelperProtocol.Request(mei, layouts),
                TimeSpan.FromSeconds(options.TimeoutSeconds)), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not EngravingException)
        {
            throw new EngravingException($"Could not run the native engraving worker '{fileName}': {ex.Message}.", ex, isTransient: true);
        }

        return HelperProtocol.Read(output, layouts, options.TimeoutSeconds);
    }
}
