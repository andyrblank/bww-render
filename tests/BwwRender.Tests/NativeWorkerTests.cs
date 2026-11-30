using BwwRender.Engraving;
using BwwRender.Verovio;

namespace BwwRender.Tests;

/// <summary>
/// The worker for <see cref="NativeWorkerEngraver"/>: the file <c>BWW_RENDER_WORKER</c> names (for example a Native AOT
/// build), else the one built next to these tests (same configuration).
/// </summary>
internal static class WorkerTestEnvironment
{
    public static string WorkerDll
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable("BWW_RENDER_WORKER");
            if (!string.IsNullOrWhiteSpace(configured)) return configured;
            var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name; // .../bin/<Configuration>/net10.0/
            return Path.Combine(TestPaths.RepoRoot, "src", "BwwRender.Verovio.Worker", "bin", configuration, "net10.0", "BwwRender.Verovio.Worker.dll");
        }
    }

    public static NativeWorkerOptions Options(int timeoutSeconds = 60) => new(
        WorkerDll, NativeTestEnvironment.Options!.ResourcePath, NativeTestEnvironment.Options.LibraryPath, TimeoutSeconds: timeoutSeconds);

    /// <summary>The engraver the library offers: a worker process per call. Only call when native Verovio is available.</summary>
    public static NativeWorkerEngraver Engraver(int timeoutSeconds = 60) => new(Options(timeoutSeconds));
}

public class NativeWorkerTests
{
    private static (string Letters, IReadOnlyList<EngraveLayout> Layouts) Request(string file)
    {
        var tune = BwwParser.Parse(File.ReadAllText(file)).Tune;
        var letters = MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = true, Header = true });
        var reflowed = MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = false, Header = true });
        var plain = MeiWriter.Write(tune, new MeiOptions { Letters = false, EncodedBreaks = true, Header = true });
        return (letters,
        [
            MusicLayouts.DesktopLayout(),
            MusicLayouts.PrintLayout(),
            MusicLayouts.PhoneLayout() with { Mei = reflowed },
            MusicLayouts.PrintLayout() with { Name = MusicLayouts.PrintPlain, Mei = plain },
        ]);
    }

    [NativeFact]
    public async Task The_worker_draws_the_same_pages_as_native_in_process_for_every_fixture_tune()
    {
        var worker = new NativeWorkerEngraver(WorkerTestEnvironment.Options());
        var inProcess = NativeTestEnvironment.Engraver();
        foreach (var file in TestPaths.FixtureFiles("spec").Concat(TestPaths.FixtureFiles("bww")))
        {
            var (mei, layouts) = Request(file);
            var a = await worker.EngraveAsync(mei, layouts);
            var b = await inProcess.EngraveAsync(mei, layouts);

            Assert.Equal(b.Log, a.Log);
            Assert.Equal(b.Pages.Keys.Order(), a.Pages.Keys.Order());
            foreach (var (layout, pages) in b.Pages)
            {
                Assert.Equal(pages.Count, a.Pages[layout].Count);
                for (var i = 0; i < pages.Count; i++)
                    Assert.True(SvgIds.Normalise(pages[i]) == SvgIds.Normalise(a.Pages[layout][i]),
                        $"{Path.GetFileName(file)}, {layout} page {i + 1}: worker and in-process SVG differ.");
            }
        }
    }

    [NativeFact]
    public async Task Bad_mei_is_the_same_error_as_in_process_without_a_doubled_prefix()
    {
        var ex = await Assert.ThrowsAsync<EngravingException>(() =>
            new NativeWorkerEngraver(WorkerTestEnvironment.Options()).EngraveAsync("this is not music", [MusicLayouts.DesktopLayout()]));

        Assert.StartsWith("Engraving failed: Verovio could not load the music (desktop).", ex.Message);
        Assert.False(ex.IsTransient);
    }

    [NativeFact]
    public async Task A_missing_data_folder_comes_back_as_a_transient_error()
    {
        var options = WorkerTestEnvironment.Options() with { VerovioData = Path.Combine(Path.GetTempPath(), "no-verovio-data-here") };

        var ex = await Assert.ThrowsAsync<EngravingException>(() =>
            new NativeWorkerEngraver(options).EngraveAsync("<mei/>", [MusicLayouts.DesktopLayout()]));

        Assert.Contains("no-verovio-data-here", ex.Message);
        Assert.True(ex.IsTransient);
    }

    [NativeFact]
    public async Task A_crashed_worker_is_a_transient_error_and_the_next_engraving_still_works()
    {
        // 0xC0000005 / SIGSEGV: what a crash inside Verovio looks like from outside the worker, with no reply on stdout.
        var crashing = new ScriptedRunner(new ProcessOutput(unchecked((int)0xC0000005), "", "Segmentation fault", TimedOut: false));
        var (mei, layouts) = Request(TestPaths.FixtureFiles("spec")[0]);
        var engraver = new NativeWorkerEngraver(crashing.Then(new SystemProcessRunner()), WorkerTestEnvironment.Options());

        var ex = await Assert.ThrowsAsync<EngravingException>(() => engraver.EngraveAsync(mei, layouts));
        Assert.True(ex.IsTransient);
        Assert.Contains("exit code", ex.Message);

        var next = await engraver.EngraveAsync(mei, layouts); // the same engraver: its slot was given back
        Assert.NotEmpty(next.Pages[MusicLayouts.Desktop]);
    }

    [Fact]
    public async Task A_worker_past_its_timeout_is_a_transient_timeout_error()
    {
        var engraver = new NativeWorkerEngraver(new ScriptedRunner(new ProcessOutput(-1, "", "", TimedOut: true)),
            new NativeWorkerOptions("worker.dll", "data", TimeoutSeconds: 7));

        var ex = await Assert.ThrowsAsync<EngravingException>(() => engraver.EngraveAsync("<mei/>", [MusicLayouts.DesktopLayout()]));

        Assert.True(ex.IsTransient);
        Assert.Contains("timed out after 7 seconds", ex.Message);
    }

    [Fact]
    public void A_dll_worker_runs_through_the_dotnet_host_with_full_paths()
    {
        var root = Path.GetTempPath();
        var (file, arguments) = new NativeWorkerOptions("w/BwwRender.Verovio.Worker.dll", "v/data", "v/libverovio.so", BaseDirectory: root).Command();

        Assert.Equal("dotnet", file);
        Assert.Equal([Path.GetFullPath("w/BwwRender.Verovio.Worker.dll", root), "--data", Path.GetFullPath("v/data", root),
            "--library", Path.GetFullPath("v/libverovio.so", root)], arguments);
    }

    [Fact]
    public void An_executable_worker_runs_directly_and_passes_include_log()
    {
        var (file, arguments) = new NativeWorkerOptions("/opt/worker/BwwRender.Verovio.Worker", "/opt/verovio/data", IncludeLog: true).Command();

        Assert.Equal(Path.GetFullPath("/opt/worker/BwwRender.Verovio.Worker"), file);
        Assert.Equal(["--data", Path.GetFullPath("/opt/verovio/data"), "--include-log"], arguments);
    }

    /// <summary>Returns the scripted outputs in order, then hands later calls to the next runner.</summary>
    private sealed class ScriptedRunner(params ProcessOutput[] outputs) : IProcessRunner
    {
        private readonly Queue<ProcessOutput> _outputs = new(outputs);
        private IProcessRunner? _next;

        public ScriptedRunner Then(IProcessRunner next)
        {
            _next = next;
            return this;
        }

        public Task<ProcessOutput> RunAsync(ProcessRequest request, CancellationToken ct = default) =>
            _outputs.TryDequeue(out var output) ? Task.FromResult(output)
            : _next?.RunAsync(request, ct) ?? throw new InvalidOperationException("No more scripted outputs.");
    }
}
