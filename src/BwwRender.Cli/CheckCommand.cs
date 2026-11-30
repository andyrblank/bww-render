using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BwwRender.Cli;

/// <summary><c>check</c>: parses every .bww and checks the bars. A report per file, a summary, and an optional TSV.</summary>
public static partial class CheckCommand
{
    public const string TsvHeader = "file\ttitle\ttype\tcomposer\tmeters\tbars\tnotes\tdiags\tbarIssues\tfirstDiag\tsha";

    public sealed record Options(string Input, string? Tsv = null, bool Json = false);

    public sealed record Row(string File, string Title, string Type, string Composer, string Meters, int Bars, int Notes,
        IReadOnlyList<BwwDiagnostic> Diagnostics, IReadOnlyList<BarIssue> BarIssues, string Sha, string FullSha, string? Unreadable)
    {
        public bool Clean => Unreadable is null && Notes > 0 && Diagnostics.Count == 0 && BarIssues.Count == 0;
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    public static Options Parse(string[] args)
    {
        string? input = null, tsv = null;
        var json = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--tsv") tsv = CliApp.Value(args, ref i);
            else if (args[i] == "--json") json = true;
            else if (args[i].StartsWith('-')) throw new UsageException($"Unknown option '{args[i]}'.");
            else if (input is not null) throw new UsageException("check takes one file or folder.");
            else input = args[i];
        }

        return new Options(input ?? throw new UsageException("check needs a .bww file or a folder."), tsv, json);
    }

    public static int Run(Options options, TextWriter output)
    {
        var files = CliApp.FindInputs(options.Input);
        var rows = new Row[files.Count];
        Parallel.For(0, files.Count, i => rows[i] = Check(files[i].Path, files[i].Relative));
        var success = rows.Length > 0 && rows.All(r => r.Clean) ? CliApp.Success : CliApp.Failure;

        if (options.Json)
        {
            if (options.Tsv is not null) WriteTsv(options.Tsv, rows);
            output.Write(CliJson.Write(new CliJson.CheckDocument(CliJson.Version, rows.Select(ToJson).ToList())));
            return success;
        }

        foreach (var r in rows)
        {
            if (r.Unreadable is not null)
            {
                output.WriteLine($"FAIL {r.File}: {r.Unreadable}");
                continue;
            }

            var shape = $"{r.Bars} bars, {r.Notes} notes{(r.Meters.Length > 0 ? ", " + r.Meters : "")}";
            output.WriteLine($"{(r.Clean ? "ok  " : "FAIL")} {r.File}: {shape}" + (r.Notes == 0 ? ", no notes" : ""));
            foreach (var d in r.Diagnostics) output.WriteLine($"       line {d.Line}, column {d.Column}: {d.Message}");
            foreach (var b in r.BarIssues) output.WriteLine($"       {b.Message}");
        }

        if (options.Tsv is not null) WriteTsv(options.Tsv, rows);
        if (rows.Length > 1) WriteSummary(output, rows);
        if (rows.Length == 0) output.WriteLine($"No .bww files in '{options.Input}'.");
        return success;
    }

    private static CliJson.CheckFile ToJson(Row r) => new(
        r.File, r.Title, r.Type, r.Composer, r.Meters.Length > 0 ? r.Meters.Split(',') : [], r.Bars, r.Notes, r.Clean, r.Unreadable,
        r.Diagnostics.Select(CliJson.Diagnostic.From).ToList(), r.BarIssues.Select(CliJson.BarIssueJson.From).ToList(), r.FullSha);

    public static Row Check(string path, string relative)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Row(relative, "", "", "", "", 0, 0, [], [], "", "", "could not read the file: " + ex.Message);
        }

        var full = Convert.ToHexString(SHA256.HashData(bytes));
        var text = BwwText.Decode(bytes, out _);
        if (text is null) return new Row(relative, "", "", "", "", 0, 0, [], [], full[..16], full, "not a text file");
        if (BwwLimits.CheckText(text) is { } tooLarge) return new Row(relative, "", "", "", "", 0, 0, [], [], full[..16], full, tooLarge.Message);

        var parsed = BwwParser.Parse(text);
        var t = parsed.Tune;
        var diagnostics = parsed.Diagnostics.Concat(BwwLimits.CheckTune(t)).ToList();
        return new Row(relative, Clean(t.Title), Clean(t.TuneType), Clean(t.Composer), string.Join(",", t.Meters), t.Measures.Count,
            t.Notes.Count(), diagnostics, BarCheck.Run(t), full[..16], full, null);
    }

    private static void WriteTsv(string path, IReadOnlyList<Row> rows)
    {
        var sb = new StringBuilder(TsvHeader).Append('\n');
        foreach (var r in rows)
        {
            var first = r.Unreadable ?? (r.Diagnostics.Count > 0 ? Clean(r.Diagnostics[0].Message) : "");
            sb.Append(string.Join('\t', r.File, r.Title, r.Type, r.Composer, r.Meters, r.Bars, r.Notes, r.Diagnostics.Count,
                r.BarIssues.Count, first, r.Sha)).Append('\n');
        }

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    private static void WriteSummary(TextWriter output, IReadOnlyList<Row> rows)
    {
        var readable = rows.Where(r => r.Unreadable is null).ToList();
        var withNotes = readable.Where(r => r.Notes > 0).ToList();
        var diagnostics = withNotes.Count(r => r.Diagnostics.Count > 0);
        var barOnly = withNotes.Count(r => r.Diagnostics.Count == 0 && r.BarIssues.Count > 0);
        output.WriteLine();
        output.WriteLine($"Files: {rows.Count}");
        output.WriteLine($"Clean: {withNotes.Count - diagnostics - barOnly}");
        output.WriteLine($"Bar issues only: {barOnly}");
        output.WriteLine($"Diagnostics: {diagnostics}");
        output.WriteLine($"No notes: {readable.Count - withNotes.Count}");
        output.WriteLine($"Unreadable: {rows.Count - readable.Count}");
        output.WriteLine($"Byte-identical duplicates: {readable.Count - readable.Select(r => r.FullSha).Distinct().Count()}");
        var types = rows.SelectMany(r => r.Diagnostics.Select(d => Digits().Replace(d.Message, "#")).Distinct())
            .GroupBy(t => t).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(30).ToList();
        if (types.Count == 0) return;
        output.WriteLine("Top diagnostic types (files):");
        foreach (var g in types) output.WriteLine($"  {g.Count(),5}  {g.Key}");
    }

    private static string Clean(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
