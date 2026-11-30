using System.Text.Json;
using System.Xml.Linq;
using BwwRender;
using BwwRender.Engraving;
using BwwRender.Verovio;

namespace BwwRender.Tests;

/// <summary>Control characters in text, and the engraving gate.</summary>
public class TextAndGateTests
{
    private static readonly XNamespace Mei = "http://www.music-encoding.org/ns/mei";

    [Fact]
    public void A_control_character_in_a_header_line_is_a_diagnostic_with_its_line_number()
    {
        var result = BwwParser.Parse("\"ctl\u0001char\",(T,L,0,0,Times New Roman,16,700,0,0,18,0,0,0)\n& 4_4 C_4 !t");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(1, diagnostic.Line);
        Assert.Contains("character", diagnostic.Message);
    }

    [Fact]
    public void Ordinary_unicode_and_tabs_in_a_header_line_are_fine()
    {
        var result = BwwParser.Parse("\"Café\tMüller \U0001F3B5\",(T,L,0,0,Times New Roman,16,700,0,0,18,0,0,0)\n& 4_4 C_4 !t");

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void The_mei_writer_drops_characters_xml_cannot_hold_instead_of_throwing()
    {
        var tune = BwwFixtures.Tune("& 4_4 C_4 !t");
        tune.Title = "ctl\u0001char￾\u0008 ok";
        tune.Composer = "A\u0000 Piper";

        var doc = XDocument.Parse(MeiWriter.Write(tune));

        Assert.Equal("ctlchar ok", doc.Descendants(Mei + "title").Single().Value);
        Assert.Equal("A Piper", doc.Descendants(Mei + "persName").Single().Value);
    }

    // ---- engraving gate ----

    private sealed class BlockingRunner : IProcessRunner
    {
        private readonly List<TaskCompletionSource> _gates = [];
        private int _started;
        public int Started => Volatile.Read(ref _started);

        public async Task<ProcessOutput> RunAsync(ProcessRequest request, CancellationToken ct = default)
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gates) _gates.Add(gate);
            Interlocked.Increment(ref _started);
            await gate.Task.WaitAsync(ct);
            return new ProcessOutput(0, """{"ok":true,"pages":{},"log":""}""", "", false);
        }

        public void ReleaseAll()
        {
            lock (_gates) foreach (var g in _gates) g.TrySetResult();
        }
    }

    private static NativeWorkerEngraver Engraver(IProcessRunner runner, int maxConcurrent) =>
        new(runner, new NativeWorkerOptions("w.dll", "data", MaxConcurrentEngravings: maxConcurrent, BaseDirectory: Path.GetTempPath()));

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
    }

    [Fact]
    public async Task No_more_engraver_processes_run_at_once_than_the_configured_limit()
    {
        var runner = new BlockingRunner();
        var engraver = Engraver(runner, maxConcurrent: 2);

        var calls = Enumerable.Range(0, 5).Select(_ => engraver.EngraveAsync("<mei/>", [])).ToList();
        await WaitUntil(() => runner.Started >= 2);
        await Task.Delay(100);

        Assert.Equal(2, runner.Started);
        var all = Task.WhenAll(calls);
        for (var i = 0; i < 300 && !all.IsCompleted; i++)
        {
            runner.ReleaseAll(); // lets the running ones finish, which lets the next waiting ones start
            await Task.Delay(10);
        }

        await all;
        Assert.Equal(5, runner.Started);
    }

    [Fact]
    public async Task A_caller_waiting_for_the_gate_can_be_cancelled_and_does_not_start_a_process()
    {
        var runner = new BlockingRunner();
        var engraver = Engraver(runner, maxConcurrent: 1);
        var running = engraver.EngraveAsync("<mei/>", []);
        await WaitUntil(() => runner.Started == 1);
        using var cts = new CancellationTokenSource();
        var waiting = engraver.EngraveAsync("<mei/>", [], cts.Token);

        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        runner.ReleaseAll();
        await running;
        Assert.Equal(1, runner.Started);
        // The slot is free again.
        var next = engraver.EngraveAsync("<mei/>", []);
        await WaitUntil(() => runner.Started == 2);
        runner.ReleaseAll();
        await next;
    }

    [Fact]
    public async Task A_failed_engraving_gives_its_slot_back()
    {
        var failing = new FailingRunner();
        var engraver = Engraver(failing, maxConcurrent: 1);

        await Assert.ThrowsAsync<EngravingException>(() => engraver.EngraveAsync("<mei/>", []));
        await Assert.ThrowsAsync<EngravingException>(() => engraver.EngraveAsync("<mei/>", []));
    }

    private sealed class FailingRunner : IProcessRunner
    {
        public Task<ProcessOutput> RunAsync(ProcessRequest request, CancellationToken ct = default) =>
            Task.FromResult(new ProcessOutput(2, "", "boom", false));
    }

    [Fact]
    public async Task A_layout_can_carry_its_own_mei_so_one_process_engraves_every_variant()
    {
        ProcessRequest? seen = null;
        var runner = new CapturingRunner(r => seen = r);
        var engraver = Engraver(runner, 2);
        EngraveLayout[] layouts = [new("a", new Dictionary<string, object>()), new("b", new Dictionary<string, object>(), "<mei>b</mei>")];

        await engraver.EngraveAsync("<mei>a</mei>", layouts);

        using var json = JsonDocument.Parse(seen!.StdIn);
        var sent = json.RootElement.GetProperty("layouts");
        Assert.False(sent[0].TryGetProperty("mei", out _));
        Assert.Equal("<mei>b</mei>", sent[1].GetProperty("mei").GetString());
    }

    private sealed class CapturingRunner(Action<ProcessRequest> capture) : IProcessRunner
    {
        public Task<ProcessOutput> RunAsync(ProcessRequest request, CancellationToken ct = default)
        {
            capture(request);
            return Task.FromResult(new ProcessOutput(0, """{"ok":true,"pages":{"a":["x"],"b":["y"]},"log":""}""", "", false));
        }
    }
}
