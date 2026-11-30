namespace BwwRender.Verovio;

/// <summary>A child process to run: no shell, arguments as a list, text on stdin.</summary>
public sealed record ProcessRequest(string FileName, IReadOnlyList<string> Arguments, string StdIn, TimeSpan Timeout);

public sealed record ProcessOutput(int ExitCode, string StdOut, string StdErr, bool TimedOut);

/// <summary>Runs a child process. <see cref="SystemProcessRunner"/> is the real one; tests pass fakes.</summary>
public interface IProcessRunner
{
    Task<ProcessOutput> RunAsync(ProcessRequest request, CancellationToken ct = default);
}
