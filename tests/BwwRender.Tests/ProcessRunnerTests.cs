using BwwRender.Verovio;

namespace BwwRender.Tests;

/// <summary>The process runner that starts the engraving worker: timeouts, exit codes and output.</summary>
public class ProcessRunnerTests
{
    /// <summary>A program that does nothing for a minute, on any platform.</summary>
    private static ProcessRequest Sleeper(TimeSpan timeout) => OperatingSystem.IsWindows()
        ? new ProcessRequest("ping", ["-n", "60", "127.0.0.1"], "", timeout)
        : new ProcessRequest("sleep", ["60"], "", timeout);

    [Fact]
    public async Task A_hung_program_is_killed_at_the_timeout()
    {
        var started = DateTime.UtcNow;

        var output = await new SystemProcessRunner().RunAsync(Sleeper(TimeSpan.FromSeconds(1)));

        Assert.True(output.TimedOut);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task A_program_that_cannot_start_is_an_error_the_caller_can_see()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => new SystemProcessRunner()
            .RunAsync(new ProcessRequest("definitely-not-a-program", [], "", TimeSpan.FromSeconds(5))));
    }

    [Fact]
    public async Task The_exit_code_and_stderr_come_back_when_the_host_cannot_run_a_dll()
    {
        var missing = Path.Combine(Path.GetTempPath(), "no-such-worker.dll");

        var output = await new SystemProcessRunner().RunAsync(new ProcessRequest("dotnet", [missing], "", TimeSpan.FromSeconds(60)));

        Assert.False(output.TimedOut);
        Assert.NotEqual(0, output.ExitCode);
        Assert.Contains("no-such-worker.dll", output.StdOut + output.StdErr);
    }

    [NativeFact]
    public async Task The_worker_answers_on_stdout_and_uses_exit_code_2_for_bad_arguments()
    {
        var output = await new SystemProcessRunner().RunAsync(new ProcessRequest("dotnet",
            [WorkerTestEnvironment.WorkerDll, "--bogus"], "", TimeSpan.FromSeconds(60)));

        Assert.Equal(2, output.ExitCode);
        Assert.Contains("\"ok\":false", output.StdOut);
        Assert.Contains("Unknown argument", output.StdOut);
        Assert.Contains("--bogus", output.StdOut);
    }
}
