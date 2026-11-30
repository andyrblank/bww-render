using System.Text;
using System.Text.Json;
using BwwRender.Engraving;
using BwwRender.Pdf;
using BwwRender.Verovio;

namespace BwwRender.Cli;

/// <summary><c>render</c>: engraves .bww files to SVG, PDF, MEI and playback timelines.</summary>
public static class RenderCommand
{
    public static readonly string[] AllFormats = ["svg", "pdf", "mei", "timeline"];
    public static readonly string[] AllLayouts = ["desktop", "phone", "a4", "letter"];

    public sealed record Options(
        string Input,
        string OutDir,
        IReadOnlySet<string> Formats,
        bool Letters = true,
        string Layout = "desktop",
        string? VerovioData = null,
        string? VerovioLibrary = null,
        int TimeoutSeconds = 60);

    public static Options Parse(string[] args)
    {
        string? input = null, outDir = null, layout = "desktop", verovioData = null, verovioLibrary = null;
        var formats = new HashSet<string>(["svg", "pdf"], StringComparer.Ordinal);
        var letters = true;
        var timeout = 60;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-o" or "--out":
                    outDir = CliApp.Value(args, ref i);
                    break;
                case "-f" or "--format":
                    formats = [.. CliApp.Value(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(f => f.ToLowerInvariant())];
                    var unknown = formats.Except(AllFormats).ToList();
                    if (unknown.Count > 0) throw new UsageException($"Unknown format '{unknown[0]}'. Use {string.Join(", ", AllFormats)}.");
                    if (formats.Count == 0) throw new UsageException("--format needs at least one format.");
                    break;
                case "--letters":
                    letters = true;
                    break;
                case "--no-letters":
                    letters = false;
                    break;
                case "--layout":
                    layout = CliApp.Value(args, ref i).ToLowerInvariant();
                    if (!AllLayouts.Contains(layout)) throw new UsageException($"Unknown layout '{layout}'. Use {string.Join(", ", AllLayouts)}.");
                    break;
                case "--verovio-data":
                    verovioData = CliApp.Value(args, ref i);
                    break;
                case "--verovio-library":
                    verovioLibrary = CliApp.Value(args, ref i);
                    break;
                case "--timeout":
                    if (!int.TryParse(CliApp.Value(args, ref i), out timeout) || timeout <= 0)
                        throw new UsageException("--timeout needs a whole number of seconds.");
                    break;
                default:
                    if (args[i].StartsWith('-')) throw new UsageException($"Unknown option '{args[i]}'.");
                    if (input is not null) throw new UsageException("render takes one file or folder.");
                    input = args[i];
                    break;
            }
        }

        if (input is null) throw new UsageException("render needs a .bww file or a folder.");
        if (outDir is null) throw new UsageException("render needs an output folder: -o <dir>.");
        return new Options(input, outDir, formats, letters, layout, verovioData, verovioLibrary, timeout);
    }

    /// <summary>The MEI options and Verovio layout that a layout name stands for (letters, line breaks and header as an application engraves them for screen and print).</summary>
    public static (MeiOptions Mei, EngraveLayout Layout) LayoutFor(string layout, bool letters) => layout switch
    {
        "phone" => (new MeiOptions { Letters = letters, EncodedBreaks = false, Header = true }, MusicLayouts.PhoneLayout()),
        "a4" => (new MeiOptions { Letters = letters, EncodedBreaks = true, Header = true }, MusicLayouts.PrintLayout()),
        "letter" => (new MeiOptions { Letters = letters, EncodedBreaks = true, Header = true }, MusicLayouts.LetterLayout()),
        _ => (new MeiOptions { Letters = letters, EncodedBreaks = true, Header = true }, MusicLayouts.DesktopLayout()),
    };

    /// <summary>
    /// Renders with the native worker (<see cref="NativeWorkerEngraver"/> running <c>BwwRender.Verovio.Worker.dll</c>).
    /// Verovio is looked up by <see cref="VerovioLocator"/> only when svg or pdf is wanted.
    /// </summary>
    public static Task<int> RunAsync(Options options, TextWriter output, TextWriter error, CancellationToken ct = default)
    {
        if (!options.Formats.Contains("svg") && !options.Formats.Contains("pdf"))
            return RunAsync(options, new NoEngraver(), output, error, ct);

        var engraver = CliApp.CreateEngraver(options.VerovioData, options.VerovioLibrary, options.TimeoutSeconds, error);
        if (engraver is null) return Task.FromResult(CliApp.Failure);
        return RunAsync(options, engraver, output, error, ct);
    }

    /// <summary>For runs that only write MEI and timelines: engraving is never asked for.</summary>
    private sealed class NoEngraver : IEngraver
    {
        public Task<EngraveResult> EngraveAsync(string mei, IReadOnlyList<EngraveLayout> layouts, CancellationToken ct = default) =>
            throw new InvalidOperationException("This run does not engrave.");
    }

    public static async Task<int> RunAsync(Options options, IEngraver engraver, TextWriter output, TextWriter error, CancellationToken ct = default)
    {
        var inputs = CliApp.FindInputs(options.Input);
        if (inputs.Count == 0)
        {
            error.WriteLine($"error: no .bww files in '{options.Input}'.");
            return CliApp.Failure;
        }

        var outDir = Path.GetFullPath(options.OutDir);
        var failed = 0;
        foreach (var (path, relative) in inputs)
        {
            try
            {
                var written = await RenderOneAsync(options, engraver, path, relative, outDir, error, ct);
                if (written is null)
                {
                    failed++;
                    continue;
                }

                output.WriteLine($"{relative}: {string.Join(", ", written.Select(w => Path.GetRelativePath(outDir, w).Replace('\\', '/')))}");
            }
            catch (EngravingException ex)
            {
                failed++;
                error.WriteLine($"{relative}: error: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                failed++;
                error.WriteLine($"{relative}: error: {ex.Message}");
            }
        }

        if (inputs.Count > 1) output.WriteLine($"Rendered {inputs.Count - failed} of {inputs.Count} files.");
        return failed == 0 ? CliApp.Success : CliApp.Failure;
    }

    private static async Task<List<string>?> RenderOneAsync(
        Options options, IEngraver engraver, string path, string relative, string outDir, TextWriter error, CancellationToken ct)
    {
        var text = CliApp.ReadText(path, out var problem);
        if (text is null)
        {
            error.WriteLine($"{relative}: error: {problem}");
            return null;
        }

        if (problem is not null) error.WriteLine($"{relative}: note: {problem}");

        var parsed = BwwParser.Parse(text);
        foreach (var d in parsed.Diagnostics) error.WriteLine($"{relative}({d.Line},{d.Column}): warning: {d.Message}");
        var tooBig = BwwLimits.CheckTune(parsed.Tune).ToList();
        if (tooBig.Count > 0)
        {
            error.WriteLine($"{relative}: error: {tooBig[0].Message}");
            return null;
        }

        var tune = parsed.Tune;
        var stem = Path.Combine(outDir, Path.ChangeExtension(relative, null).Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(stem)!);
        var utf8 = new UTF8Encoding(false);
        var written = new List<string>();

        var (meiOptions, layout) = LayoutFor(options.Layout, options.Letters);
        var mei = MeiWriter.Write(tune, meiOptions);
        if (options.Formats.Contains("mei"))
        {
            await File.WriteAllTextAsync(stem + ".mei", mei, utf8, ct);
            written.Add(stem + ".mei");
        }

        if (options.Formats.Contains("timeline"))
        {
            await File.WriteAllTextAsync(stem + ".timeline.json", JsonSerializer.Serialize(Timeline.Build(tune), JsonSerializerOptions.Web), utf8, ct);
            written.Add(stem + ".timeline.json");
        }

        var wantSvg = options.Formats.Contains("svg");
        var wantPdf = options.Formats.Contains("pdf");
        if (!wantSvg && !wantPdf) return written;

        // PDF pages come from a print layout: the chosen one, or A4 when the SVG layout is a screen layout.
        var svgIsPrint = layout.Name == MusicLayouts.Print;
        var printLayout = svgIsPrint ? layout : MusicLayouts.PrintLayout();
        var layouts = new List<EngraveLayout>();
        if (wantSvg) layouts.Add(layout);
        if (wantPdf && !(wantSvg && svgIsPrint)) layouts.Add(printLayout with { Name = "pdf", Mei = MeiWriter.Write(tune, PrintMei(options.Letters)) });

        var result = await engraver.EngraveAsync(mei, layouts, ct);
        if (wantSvg)
        {
            var pages = result.Pages[layout.Name];
            for (var i = 0; i < pages.Count; i++)
            {
                var file = pages.Count == 1 ? stem + ".svg" : $"{stem}-{i + 1}.svg";
                await File.WriteAllTextAsync(file, pages[i], utf8, ct);
                written.Add(file);
            }
        }

        if (wantPdf)
        {
            var pages = result.Pages[wantSvg && svgIsPrint ? layout.Name : "pdf"];
            var maker = options.Layout == "letter"
                ? new SkiaPdfMaker(SkiaPdfMaker.LetterWidth, SkiaPdfMaker.LetterHeight)
                : new SkiaPdfMaker();
            await File.WriteAllBytesAsync(stem + ".pdf", maker.Make(pages, options.Letters ? Letters.KeyLine : null), ct);
            written.Add(stem + ".pdf");
        }

        return written;
    }

    private static MeiOptions PrintMei(bool letters) => new() { Letters = letters, EncodedBreaks = true, Header = true };
}
