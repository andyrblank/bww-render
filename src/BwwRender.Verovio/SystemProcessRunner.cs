using System.Diagnostics;
using System.Text;

namespace BwwRender.Verovio;

/// <summary>Runs a program directly (no shell), feeds it stdin, and kills the whole process tree at the timeout.</summary>
public sealed class SystemProcessRunner : IProcessRunner
{
    public async Task<ProcessOutput> RunAsync(ProcessRequest request, CancellationToken ct = default)
    {
        var utf8 = new UTF8Encoding(false);
        var info = new ProcessStartInfo(request.FileName)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in request.Arguments) info.ArgumentList.Add(argument);
        info.Environment.Clear();
        foreach (var name in new[] { "PATH", "SYSTEMROOT", "WINDIR", "TEMP", "TMP", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "HOME" })
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(value))
                info.Environment[name] = value;
        }
        info.Environment["HOME"] = Path.GetTempPath();

        using var process = new Process { StartInfo = info };
        process.Start();

        using var timeout = new CancellationTokenSource(request.Timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        var stdout = process.StandardOutput.ReadToEndAsync(linked.Token);
        var stderr = process.StandardError.ReadToEndAsync(linked.Token);
        try
        {
            try
            {
                await process.StandardInput.WriteAsync(request.StdIn.AsMemory(), linked.Token);
                await process.StandardInput.FlushAsync(linked.Token);
            }
            catch (IOException)
            {
                // The process exited before reading everything; its exit code and stderr say why.
            }
            finally
            {
                try { process.StandardInput.Close(); }
                catch (IOException) { /* already closed by the process */ }
            }

            await process.WaitForExitAsync(linked.Token);
            return new ProcessOutput(process.ExitCode, await stdout, await stderr, TimedOut: false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            Kill(process);
            return new ProcessOutput(-1, "", "", TimedOut: true);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            throw;
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // It exited between the check and the kill.
        }
    }
}
