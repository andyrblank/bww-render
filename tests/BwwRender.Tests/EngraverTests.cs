using System.Text.Json;
using BwwRender.Engraving;
using BwwRender.Verovio;

namespace BwwRender.Tests;

public class EngraverTests
{
    private sealed class FakeRunner(Func<ProcessRequest, ProcessOutput> respond) : IProcessRunner
    {
        public List<ProcessRequest> Requests { get; } = [];

        public Task<ProcessOutput> RunAsync(ProcessRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }

    }

    private sealed class BlockingRunner : IProcessRunner
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ProcessOutput> RunAsync(ProcessRequest request, CancellationToken ct = default)
        {
            Started.TrySetResult();
            await Release.Task.WaitAsync(ct);
            return Ok("""{"ok":true,"pages":{"desktop":["<svg/>"],"phone":["<svg/>"]},"log":""}""");
        }
    }

    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "bww-render-engraver-root"));

    private static readonly NativeWorkerOptions Defaults = new("worker/BwwRender.Verovio.Worker.dll", "verovio/data", "verovio/libverovio.so", BaseDirectory: Root);

    private static NativeWorkerEngraver Make(IProcessRunner runner, NativeWorkerOptions? options = null) => new(runner, options ?? Defaults);

    private static ProcessOutput Ok(string json) => new(0, json, "", false);

    private static readonly EngraveLayout[] Layouts =
    [
        new("desktop", new Dictionary<string, object> { ["scale"] = 46, ["breaks"] = "encoded" }),
        new("phone", new Dictionary<string, object> { ["scale"] = 34 }),
    ];

    [Fact]
    public async Task Sends_one_json_request_with_the_mei_and_every_layout_to_the_worker_through_the_dotnet_host()
    {
        var runner = new FakeRunner(_ => Ok("""{"ok":true,"pages":{"desktop":["<svg/>"],"phone":["<svg/>"]},"log":""}"""));

        await Make(runner).EngraveAsync("<mei>é</mei>", Layouts);

        var request = Assert.Single(runner.Requests);
        Assert.Equal("dotnet", request.FileName);
        Assert.Equal([Path.Combine(Root, "worker", "BwwRender.Verovio.Worker.dll"), "--data", Path.Combine(Root, "verovio", "data"),
            "--library", Path.Combine(Root, "verovio", "libverovio.so")], request.Arguments);
        Assert.Equal(TimeSpan.FromSeconds(30), request.Timeout);
        using var json = JsonDocument.Parse(request.StdIn);
        Assert.Equal("<mei>é</mei>", json.RootElement.GetProperty("mei").GetString());
        var layouts = json.RootElement.GetProperty("layouts");
        Assert.Equal(2, layouts.GetArrayLength());
        Assert.Equal("desktop", layouts[0].GetProperty("name").GetString());
        Assert.Equal(46, layouts[0].GetProperty("options").GetProperty("scale").GetInt32());
        Assert.Equal("encoded", layouts[0].GetProperty("options").GetProperty("breaks").GetString());
        Assert.Equal("phone", layouts[1].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Returns_every_page_of_every_layout_and_the_log()
    {
        var runner = new FakeRunner(_ => Ok("""{"ok":true,"pages":{"desktop":["a","b"],"phone":["c"]},"log":"[desktop] note"}"""));

        var result = await Make(runner).EngraveAsync("<mei/>", Layouts);

        Assert.Equal(["a", "b"], result.Pages["desktop"]);
        Assert.Equal(["c"], result.Pages["phone"]);
        Assert.Equal("[desktop] note", result.Log);
    }

    [Fact]
    public async Task A_timeout_is_reported_as_one()
    {
        var runner = new FakeRunner(_ => new ProcessOutput(-1, "", "", TimedOut: true));

        var ex = await Assert.ThrowsAsync<EngravingException>(() => Make(runner).EngraveAsync("<mei/>", Layouts));

        Assert.Contains("timed out", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("30", ex.Message);
        Assert.True(ex.IsTransient);
    }

    [Fact]
    public async Task A_failing_process_surfaces_its_exit_code_and_stderr()
    {
        var runner = new FakeRunner(_ => new ProcessOutput(2, "", "Unhandled exception: boom", false));

        var ex = await Assert.ThrowsAsync<EngravingException>(() => Make(runner).EngraveAsync("<mei/>", Layouts));

        Assert.Contains("exit code 2", ex.Message);
        Assert.Contains("Unhandled exception: boom", ex.Message);
        Assert.True(ex.IsTransient);
    }

    [Fact]
    public async Task Rejects_requests_when_the_process_queue_is_full()
    {
        var runner = new BlockingRunner();
        var engraver = Make(runner, Defaults with { MaxConcurrentEngravings = 1 });
        var active = engraver.EngraveAsync("<mei/>", Layouts);
        await runner.Started.Task;
        var queued = Enumerable.Range(0, 8).Select(_ => engraver.EngraveAsync("<mei/>", Layouts)).ToArray();

        await Assert.ThrowsAsync<EngravingBusyException>(() => engraver.EngraveAsync("<mei/>", Layouts));

        runner.Release.TrySetResult();
        await Task.WhenAll(queued.Prepend(active));
    }

    [Fact]
    public async Task An_error_response_surfaces_the_error_and_the_verovio_log()
    {
        var runner = new FakeRunner(_ => new ProcessOutput(1, """{"ok":false,"error":"Verovio could not load the music (desktop).","log":"[Error] bad mei"}""", "", false));

        var ex = await Assert.ThrowsAsync<EngravingException>(() => Make(runner).EngraveAsync("<mei/>", Layouts));

        Assert.Contains("Verovio could not load the music (desktop).", ex.Message);
        Assert.Contains("[Error] bad mei", ex.Message);
    }

    [Fact]
    public async Task Output_that_is_not_json_is_an_error_that_includes_the_start_of_the_output()
    {
        var runner = new FakeRunner(_ => new ProcessOutput(0, "hello world", "warn", false));

        var ex = await Assert.ThrowsAsync<EngravingException>(() => Make(runner).EngraveAsync("<mei/>", Layouts));

        Assert.Contains("hello world", ex.Message);
    }

    [Fact]
    public async Task A_layout_missing_from_the_response_is_an_error()
    {
        var runner = new FakeRunner(_ => Ok("""{"ok":true,"pages":{"desktop":["a"]},"log":""}"""));

        var ex = await Assert.ThrowsAsync<EngravingException>(() => Make(runner).EngraveAsync("<mei/>", Layouts));

        Assert.Contains("phone", ex.Message);
    }

    [Fact]
    public async Task The_configured_timeout_is_passed_on()
    {
        var runner = new FakeRunner(_ => Ok("""{"ok":true,"pages":{},"log":""}"""));

        await Make(runner, Defaults with { TimeoutSeconds = 5 }).EngraveAsync("<mei/>", []);

        Assert.Equal(TimeSpan.FromSeconds(5), runner.Requests[0].Timeout);
    }
}
