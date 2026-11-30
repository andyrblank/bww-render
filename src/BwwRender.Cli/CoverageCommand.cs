using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BwwRender.Engraving;

namespace BwwRender.Cli;

/// <summary>
/// <c>coverage</c>: does every token the parser reads put ink on the page? For every .bww under a folder (for example a
/// copy of the intertechnics catalog, which is not in this repository): parse, write MEI (letters on, page header on),
/// engrave every page with the native worker using the A4 print layout (footer on, so the BMW footer line is checked
/// too), and compare what the tune holds with what the SVG draws, per token class. Writes a markdown report.
/// </summary>
public static partial class CoverageCommand
{
    public const string DefaultOut = "COVERAGE.md";

    public sealed record Options(string Catalog, string Out, int Workers, string? VerovioData = null, string? VerovioLibrary = null, int TimeoutSeconds = 60);

    /// <summary>Token classes and how a count is compared: exact (drawn == expected) or "at least" (a mark that spans a line break may be drawn in two pieces).</summary>
    private static readonly (string Label, bool AtLeast)[] Classes =
    [
        ("melody note", false), ("gracenote", false), ("letter", false), ("rest", false),
        ("accidental", false), ("fermata", false), ("text mark", false), ("time signature", false),
        ("common/cut symbol", false), ("tie", true), ("slur", true), ("tuplet", true), ("ending", true),
        ("title", false), ("tune type", false), ("composer", false), ("footer", false),
    ];

    private sealed record FileResult(string Relative, Dictionary<string, int>? Expected, Dictionary<string, int> Drawn, IReadOnlyList<string> Warnings, string Log, string? SkipReason);

    [GeneratedRegex(@"<g [^>]*id=""(n\d+(?:g\d+)?)""")]
    private static partial Regex NoteIds();

    [GeneratedRegex(@"xlink:href=""#E08[AB]")]
    private static partial Regex CommonCutSymbols();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    public static Options Parse(string[] args)
    {
        string? catalog = null, outFile = null, data = null, library = null;
        var workers = Math.Clamp(Environment.ProcessorCount, 1, 8);
        var timeout = 60;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--catalog":
                    catalog = CliApp.Value(args, ref i);
                    break;
                case "--out" or "-o":
                    outFile = CliApp.Value(args, ref i);
                    break;
                case "--workers":
                    if (!int.TryParse(CliApp.Value(args, ref i), out workers) || workers <= 0) throw new UsageException("--workers needs a whole number.");
                    break;
                case "--verovio-data":
                    data = CliApp.Value(args, ref i);
                    break;
                case "--verovio-library":
                    library = CliApp.Value(args, ref i);
                    break;
                case "--timeout":
                    if (!int.TryParse(CliApp.Value(args, ref i), out timeout) || timeout <= 0) throw new UsageException("--timeout needs a whole number of seconds.");
                    break;
                default:
                    throw new UsageException(args[i].StartsWith('-') ? $"Unknown option '{args[i]}'." : "coverage takes no file; use --catalog <folder>.");
            }
        }

        if (catalog is null) throw new UsageException("coverage needs a folder of .bww files: --catalog <dir>.");
        if (!Directory.Exists(catalog)) throw new UsageException($"--catalog '{catalog}' is not a folder.");
        return new Options(catalog, outFile ?? DefaultOut, workers, data, library, timeout);
    }

    public static async Task<int> RunAsync(Options options, TextWriter output, TextWriter error, CancellationToken ct = default)
    {
        var engraver = CliApp.CreateEngraver(options.VerovioData, options.VerovioLibrary, options.TimeoutSeconds, error,
            concurrent: options.Workers, includeLog: true);
        return engraver is null ? CliApp.Failure : await RunAsync(options, engraver, output, error, ct);
    }

    public static async Task<int> RunAsync(Options options, IEngraver engraver, TextWriter output, TextWriter error, CancellationToken ct = default)
    {
        var root = Path.GetFullPath(options.Catalog);
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(p => string.Equals(Path.GetExtension(p), ".bww", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).ToList();
        var clock = Stopwatch.StartNew();
        var results = new FileResult[files.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, files.Count),
            new ParallelOptions { MaxDegreeOfParallelism = options.Workers, CancellationToken = ct },
            async (i, token) => results[i] = await CheckFileAsync(files[i], Path.GetRelativePath(root, files[i]).Replace('\\', '/'), engraver, token));

        var report = BuildReport(files.Count, results, clock.Elapsed.TotalSeconds, out var missing, out var tableLines);
        var outPath = Path.GetFullPath(options.Out);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        await File.WriteAllTextAsync(outPath, report, new UTF8Encoding(false), ct);
        foreach (var line in tableLines) output.WriteLine(line);
        output.WriteLine($"Wrote {options.Out}.");
        return missing ? CliApp.Failure : CliApp.Success;
    }

    private static async Task<FileResult> CheckFileAsync(string path, string relative, IEngraver engraver, CancellationToken ct)
    {
        try
        {
            var raw = await File.ReadAllBytesAsync(path, ct);
            if (Array.IndexOf(raw, (byte)0) >= 0) return Skipped(relative, "binary");
            var text = BwwText.Decode(raw, out _);
            if (text is null) return Skipped(relative, "binary");
            var parsed = BwwParser.Parse(text);
            var warnings = parsed.Diagnostics.Select(d => d.Message).ToList();
            if (parsed.Tune.Measures.Count == 0) return Skipped(relative, warnings.Count > 0 ? warnings[0] : "no music");

            var expected = Expected(parsed.Tune);
            var (mei, layout) = RenderCommand.LayoutFor("a4", letters: true);
            var options = new Dictionary<string, object>(layout.Options) { ["footer"] = "auto" };
            string svg;
            var log = "";
            try
            {
                var result = await engraver.EngraveAsync(MeiWriter.Write(parsed.Tune, mei), [layout with { Options = options }], ct);
                svg = string.Concat(result.Pages[layout.Name]);
                log = result.Log.Trim();
            }
            catch (EngravingException ex)
            {
                return new FileResult(relative, expected, [], warnings, "Verovio could not load the MEI: " + ex.Message.Split('\n')[0], null);
            }

            return new FileResult(relative, expected, Drawn(parsed.Tune, svg), warnings, log, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) // one bad file must not stop the survey
        {
            return Skipped(relative, "crash: " + ex.Message);
        }
    }

    private static FileResult Skipped(string relative, string reason) => new(relative, null, [], [], "", reason);

    /// <summary>What the tune holds, per class.</summary>
    private static Dictionary<string, int> Expected(BwwTune t)
    {
        var notes = t.Notes.ToList();
        var exp = new Dictionary<string, int>
        {
            ["melody note"] = notes.Count,
            ["gracenote"] = notes.Sum(n => n.Graces.Count),
            ["letter"] = notes.Count,
            ["rest"] = notes.Sum(n => n.RestsBefore.Count) + t.Measures.Sum(m => m.TrailingRests.Count),
            ["accidental"] = notes.Count(n => n.Accidental is not null),
            ["fermata"] = notes.Count(n => n.Fermata),
            ["text mark"] = t.Measures.Sum(m => m.Directions.Count),
        };

        var meters = 1;
        var symbols = 0;
        var first = t.Measures.FirstOrDefault(m => m.Meter is not null);
        var current = (Meter: (BwwMeter?)t.Meter, Symbol: first is not null && first.Meter == t.Meter ? first.MeterSymbol : null);
        if (current.Symbol is not null) symbols++;
        foreach (var m in t.Measures)
        {
            if (m.Meter is null || (m.Meter, m.MeterSymbol) == current) continue;
            current = (m.Meter, m.MeterSymbol);
            meters++;
            if (m.MeterSymbol is not null) symbols++;
        }

        exp["time signature"] = meters;
        exp["common/cut symbol"] = symbols;

        var closed = notes.Select((n, i) => n.TieStart && i + 1 < notes.Count && notes[i + 1].TieEnd).ToList();
        exp["tie"] = closed.Count(c => c);
        exp["unclosed tie"] = notes.Where((n, i) => n.TieStart && !closed[i]).Count();
        exp["slur"] = notes.Count(n => n.SlurTo is not null);
        exp["tuplet"] = notes.Count(n => n.TupletStart);

        // Endings and singling/doubling/bis/intro brackets are both drawn as <ending> (the ending wins where they overlap).
        var endings = 0;
        string? previous = null;
        foreach (var m in t.Measures)
        {
            var key = m.Ending is not null ? $"{m.Ending}|{m.EndingLabel}" : m.Bracket;
            if (key is not null && key != previous) endings++;
            previous = key;
        }

        exp["ending"] = endings;
        exp["title"] = Present(t.Title);
        exp["tune type"] = Present(t.TuneType);
        exp["composer"] = Present(t.Composer);
        exp["footer"] = Present(t.Footer);
        return exp;
    }

    private static int Present(string value) => value.Trim().Length > 0 ? 1 : 0;

    /// <summary>What the engraved SVG draws, per class.</summary>
    private static Dictionary<string, int> Drawn(BwwTune t, string svg)
    {
        var notes = t.Notes.ToList();
        var ids = NoteIds().Matches(svg).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        // Text wrapped over several lines in the source comes out with CR LF on Windows and Verovio may change the spacing at a line break,
        // so a text also counts as drawn when it matches with every run of white space read as one space.
        var flat = Spaces().Replace(svg, " ");
        return new Dictionary<string, int>
        {
            ["melody note"] = notes.Count(n => ids.Contains(n.Id)),
            ["gracenote"] = notes.Sum(n => Enumerable.Range(0, n.Graces.Count).Count(i => ids.Contains($"{n.Id}g{i}"))),
            ["letter"] = Count(svg, "class=\"syl\""),
            ["rest"] = Count(svg, "class=\"rest\""),
            ["accidental"] = Count(svg, "class=\"accid\">"), // an empty <g class="accid"/> is a gestural one
            ["fermata"] = Count(svg, "class=\"fermata\""),
            ["text mark"] = Count(svg, "class=\"dir\"") + Count(svg, "class=\"repeatMark\""),
            ["time signature"] = Count(svg, "class=\"meterSig\""),
            ["common/cut symbol"] = CommonCutSymbols().Count(svg),
            ["tie"] = Count(svg, "class=\"tie\""),
            ["slur"] = Count(svg, "class=\"slur\""),
            ["tuplet"] = Count(svg, "class=\"tuplet\""),
            ["ending"] = Count(svg, "class=\"ending systemMilestone\""),
            ["title"] = TextIn(svg, flat, t.Title),
            ["tune type"] = TextIn(svg, flat, t.TuneType),
            ["composer"] = TextIn(svg, flat, t.Composer),
            ["footer"] = TextIn(svg, flat, t.Footer),
        };
    }

    private static int Count(string svg, string needle)
    {
        var count = 0;
        for (var at = svg.IndexOf(needle, StringComparison.Ordinal); at >= 0; at = svg.IndexOf(needle, at + needle.Length, StringComparison.Ordinal)) count++;
        return count;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private static int TextIn(string svg, string flat, string text)
    {
        var trimmed = text.Trim();
        var escaped = trimmed.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);
        return trimmed.Length > 0 && (svg.Contains(escaped, StringComparison.Ordinal) || flat.Contains(Spaces().Replace(escaped, " "), StringComparison.Ordinal)) ? 1 : 0;
    }

    private static string BuildReport(int fileCount, FileResult[] results, double seconds, out bool anyMissing, out List<string> tableLines)
    {
        var tokens = new Dictionary<string, int>();
        var filesWith = new Dictionary<string, int>();
        var missing = new Dictionary<string, int>();
        var missFiles = new Dictionary<string, int>();
        var extra = new Dictionary<string, int>();
        var examples = Classes.ToDictionary(c => c.Label, _ => new List<string>());
        var skipped = new List<string>();
        var warned = 0;
        var verovioLogs = new Dictionary<string, int>();

        static void Add(Dictionary<string, int> d, string key, int n) => d[key] = d.GetValueOrDefault(key) + n;

        foreach (var r in results)
        {
            if (r.Expected is null)
            {
                skipped.Add($"{r.Relative} ({r.SkipReason})");
                continue;
            }

            if (r.Warnings.Count > 0) warned++;
            foreach (var line in r.Log.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var key = Digits().Replace(line, "#");
                Add(verovioLogs, key.Length > 120 ? key[..120] : key, 1);
            }

            Add(tokens, "unclosed tie", r.Expected.GetValueOrDefault("unclosed tie"));
            if (r.Expected.GetValueOrDefault("unclosed tie") > 0) Add(filesWith, "unclosed tie", 1);
            foreach (var (cls, atLeast) in Classes)
            {
                int e = r.Expected.GetValueOrDefault(cls), d = r.Drawn.GetValueOrDefault(cls);
                Add(tokens, cls, e);
                if (e > 0) Add(filesWith, cls, 1);
                var notDrawn = atLeast && d >= e ? 0 : e - d;
                if (notDrawn > 0)
                {
                    Add(missing, cls, notDrawn);
                    Add(missFiles, cls, 1);
                    if (examples[cls].Count < 3) examples[cls].Add($"{r.Relative} ({d} of {e})");
                }
                else if (!atLeast && d > e)
                {
                    Add(extra, cls, d - e);
                }
            }
        }

        var inv = CultureInfo.InvariantCulture;
        var lines = new List<string>
        {
            "# Engraver coverage",
            "",
            "Generated by `bww-render coverage`. Each file is parsed with the library's parser, written as MEI with letters and the "
            + "page header, and engraved with Verovio (the native worker) using the A4 print options with the footer on. "
            + "**Not drawn** counts the tokens of each class that put no element in the SVG.",
            "",
            string.Create(inv, $"Files: {fileCount}; engraved: {fileCount - skipped.Count}; with parser warnings (engraved anyway): {warned}; skipped: {skipped.Count}. Took {seconds:F0} s."),
            "",
        };
        var table = new List<string>
        {
            "| Class | Tokens | Files | Not drawn | Files with misses | Drawn more than expected | Examples |",
            "|---|---|---|---|---|---|---|",
        };
        foreach (var (cls, atLeast) in Classes)
        {
            var more = extra.GetValueOrDefault(cls);
            table.Add(string.Create(inv, $"| {cls}{(atLeast ? " (at least)" : "")} | {tokens.GetValueOrDefault(cls)} | {filesWith.GetValueOrDefault(cls)} | " +
                $"{missing.GetValueOrDefault(cls)} | {missFiles.GetValueOrDefault(cls)} | {(more > 0 ? more.ToString(inv) : "")} | {string.Join("; ", examples[cls])} |"));
        }

        lines.AddRange(table);
        lines.Add("");
        lines.Add(string.Create(inv, $"**Tie marks never closed:** {tokens.GetValueOrDefault("unclosed tie")} in {filesWith.GetValueOrDefault("unclosed tie")} files ")
            + "(a `^ts` with no `^te`, or a tie on the tune's last note). These are mistakes in the source; Verovio " +
            "draws nothing for them, and they are left out of the tie row.");
        lines.Add("");
        lines.Add("**Not drawn on purpose:** `space` and `bis_'` (layout only), `X` text (placed at page coordinates), and " +
            "the names in `notExpanded` of `docs/bww-tokens.json` (the parser reports them; no reference gives their gracenotes).");
        lines.Add("");
        if (verovioLogs.Count > 0)
        {
            lines.Add("## Verovio messages (files)");
            lines.Add("");
            lines.AddRange(verovioLogs.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(15)
                .Select(kv => string.Create(inv, $"- {kv.Value} × `{kv.Key}`")));
            lines.Add("");
        }

        if (skipped.Count > 0)
        {
            lines.Add("## Skipped files");
            lines.Add("");
            lines.AddRange(skipped.Take(30).Select(s => $"- {s}"));
            lines.Add("");
        }

        anyMissing = missing.Values.Any(v => v > 0);
        tableLines = [lines[4], .. table];
        return string.Join("\n", lines) + "\n";
    }
}
