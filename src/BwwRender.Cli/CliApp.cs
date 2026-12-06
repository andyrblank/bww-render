using System.Reflection;
using BwwRender.Engraving;
using BwwRender.Verovio;

namespace BwwRender.Cli;

/// <summary>The <c>bww-render</c> command line. Exit codes: 0 success, 1 a file failed or has problems, 2 usage error.</summary>
public static class CliApp
{
    public const int Success = 0, Failure = 1, Usage = 2;

    public const string HelpText = """
        bww-render: import scores and engrave or check Bagpipe Music Writer (.bww) files.

        Usage:
          bww-render render <file|folder> -o <dir> [options]
              --format <list>     svg, pdf, mei, timeline (comma separated; default svg,pdf)
              --letters           print note names over melody notes (default)
              --no-letters        clean sheet, no note names
              --layout <name>     desktop (default), phone, a4 or letter. PDFs use a4 unless letter is given.
              --verovio-data <dir>      Verovio's data folder (default: $BWW_VEROVIO_DATA, else native/out/data)
              --verovio-library <file>  the Verovio library (default: $BWW_VEROVIO_LIBRARY, else native/out/<rid>/<library>)
              --timeout <sec>     longest time one engraving may take (default 60)
              svg and pdf need native Verovio: build it with native/build-verovio.sh (BWW_VEROVIO_NATIVE can name a native/out folder).
          bww-render check <file|folder> [--tsv <report.tsv>] [--json]
              Parses every .bww and checks that each bar adds up. Exit code 1 when any file has problems.
              --json writes one JSON document (diagnostics with line and column, bar issues) instead of the text report.
          bww-render letters <file> [--json]
              Prints the note names of every bar (G = Low G, A = Low A, HG/HA = High G/A, DT = D throw, DS = D strike).
              --json writes one JSON document (the letters per staff and bar) instead of text.
          bww-render import <score.musicxml|score.mxl|score.cepx> -o <dir> [--allow-piobaireachd] [--all-scores]
              Converts a score into one draft .bww file per part. Writes conversion and bar-check warnings to stderr.
          bww-render tokens [--catalog <dir>] [--out <file>]
              Writes the token tables of the BWW format spec (default docs/bww-tokens.json). --catalog <dir> counts how often
              each embellishment is used in the .bww files under it; without it the counts already in the file are kept.
          bww-render coverage --catalog <dir> [--out <file>] [--workers <n>] [--verovio-data <dir>] [--verovio-library <file>]
                              [--timeout <sec>]
              Engraves every .bww under a folder and reports the tokens that put nothing on the page (default COVERAGE.md).
              Exit code 1 when any token is not drawn. Needs native Verovio, as render does.
          bww-render --version
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken ct = default)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            output.WriteLine(HelpText);
            return args.Length == 0 ? Usage : Success;
        }

        if (args[0] is "--version" or "version")
        {
            output.WriteLine($"bww-render {ToolVersion} (engraver {EngraverVersion.Current}, Verovio {EngraverVersion.Verovio})");
            return Success;
        }

        try
        {
            return args[0] switch
            {
                "render" => await RenderCommand.RunAsync(RenderCommand.Parse(args[1..]), output, error, ct),
                "check" => CheckCommand.Run(CheckCommand.Parse(args[1..]), output),
                "letters" => LettersCommand.Run(LettersCommand.Parse(args[1..]), output),
                "import" => ImportCommand.Run(ImportCommand.Parse(args[1..]), output, error, ct),
                "tokens" => TokensCommand.Run(TokensCommand.Parse(args[1..]), output, error),
                "coverage" => await CoverageCommand.RunAsync(CoverageCommand.Parse(args[1..]), output, error, ct),
                _ => throw new UsageException($"Unknown command '{args[0]}'."),
            };
        }
        catch (UsageException ex)
        {
            error.WriteLine("error: " + ex.Message);
            error.WriteLine("Run 'bww-render --help' for usage.");
            return Usage;
        }
    }

    public static string ToolVersion =>
        typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <summary>
    /// The native worker engraver every command uses: Verovio is found by <see cref="VerovioLocator"/>, the worker is the
    /// <c>BwwRender.Verovio.Worker.dll</c> next to the CLI. Prints the reason and returns null when either is missing.
    /// </summary>
    internal static IEngraver? CreateEngraver(string? verovioData, string? verovioLibrary, int timeoutSeconds, TextWriter error,
        int concurrent = 2, bool includeLog = false)
    {
        VerovioLocation verovio;
        try
        {
            verovio = VerovioLocator.Resolve(verovioData, verovioLibrary, Environment.GetEnvironmentVariable,
                AppContext.BaseDirectory, Directory.GetCurrentDirectory());
        }
        catch (VerovioNotFoundException ex)
        {
            error.WriteLine("error: " + ex.Message);
            return null;
        }

        if (!File.Exists(VerovioLocator.WorkerPath))
        {
            error.WriteLine($"error: the engraving worker '{VerovioLocator.WorkerPath}' is missing; install bww-render again (or build the repository).");
            return null;
        }

        // A tool started through its shim has no 'dotnet' as its process; the worker's .dll needs the host on PATH then.
        var host = Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet" ? Environment.ProcessPath! : "dotnet";
        return new NativeWorkerEngraver(new NativeWorkerOptions(VerovioLocator.WorkerPath, verovio.Data, verovio.Library,
            TimeoutSeconds: timeoutSeconds, MaxConcurrentEngravings: concurrent, MaxQueuedEngravings: Math.Max(8, concurrent),
            IncludeLog: includeLog, Dotnet: host));
    }

    /// <summary>The .bww files a path names: the file itself, or every .bww under a folder, sorted.</summary>
    internal static IReadOnlyList<(string Path, string Relative)> FindInputs(string path)
    {
        var full = Path.GetFullPath(path);
        if (File.Exists(full)) return [(full, Path.GetFileName(full))];
        if (!Directory.Exists(full)) throw new UsageException($"'{path}' is not a file or folder.");
        return Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories)
            .Where(p => string.Equals(Path.GetExtension(p), ".bww", StringComparison.OrdinalIgnoreCase))
            .Select(p => (Path: p, Relative: Path.GetRelativePath(full, p).Replace('\\', '/')))
            .OrderBy(f => f.Relative, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Reads and decodes one .bww, or returns null with the reason.</summary>
    internal static string? ReadText(string path, out string? problem)
    {
        problem = null;
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = "could not read the file: " + ex.Message;
            return null;
        }

        var text = BwwText.Decode(bytes, out var note);
        if (text is null)
        {
            problem = "not a text file";
            return null;
        }

        if (BwwLimits.CheckText(text) is { } tooLarge)
        {
            problem = tooLarge.Message;
            return null;
        }

        if (note is not null) problem = note;
        return text;
    }

    internal static string Value(string[] args, ref int i)
    {
        if (i + 1 >= args.Length) throw new UsageException($"'{args[i]}' needs a value.");
        return args[++i];
    }
}

/// <summary>Bad arguments: reported with exit code 2.</summary>
public sealed class UsageException(string message) : Exception(message);
