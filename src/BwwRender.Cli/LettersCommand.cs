namespace BwwRender.Cli;

/// <summary><c>letters</c>: the note names of every bar, as plain text or (<c>--json</c>) one JSON document. Melody notes only; gracenotes are never named.</summary>
public static class LettersCommand
{
    public sealed record Options(string Input, bool Json = false);

    public static Options Parse(string[] args)
    {
        string? input = null;
        var json = false;
        foreach (var arg in args)
        {
            if (arg == "--json") json = true;
            else if (arg.StartsWith('-') || input is not null) throw new UsageException("letters takes one .bww file.");
            else input = arg;
        }

        return new Options(input ?? throw new UsageException("letters takes one .bww file."), json);
    }

    public static int Run(Options options, TextWriter output)
    {
        if (!File.Exists(options.Input)) throw new UsageException($"'{options.Input}' is not a file.");
        var text = CliApp.ReadText(options.Input, out var problem);
        if (text is null)
        {
            if (options.Json) output.Write(CliJson.Write(Unreadable(options.Input, problem!)));
            else output.WriteLine($"error: {problem}");
            return CliApp.Failure;
        }

        var parsed = BwwParser.Parse(text);
        if (options.Json) output.Write(CliJson.Write(ToJson(Path.GetFileName(options.Input), parsed)));
        else output.Write(Format(parsed.Tune));
        return CliApp.Success;
    }

    private static CliJson.LettersDocument Unreadable(string path, string problem) =>
        new(CliJson.Version, Path.GetFileName(path), "", "", "", [], problem, [], []);

    /// <summary>The letters per staff (a printed line of music) and bar, with the parser's diagnostics.</summary>
    public static CliJson.LettersDocument ToJson(string file, BwwParseResult parsed)
    {
        var tune = parsed.Tune;
        var staves = new List<CliJson.LettersStaff>();
        List<CliJson.LettersBar>? bars = null;
        foreach (var m in tune.Measures)
        {
            if (bars is null)
            {
                bars = [];
                staves.Add(new CliJson.LettersStaff(staves.Count + 1, bars));
            }

            bars.Add(new CliJson.LettersBar(m.Number, m.Notes.Select(n => Letters.For(n).Label).ToList(),
                m.LeftBar == LeftBar.RepeatStart, m.RightBar == RightBar.RepeatEnd, m.EndingLabel, m.Bracket));
            if (m.SystemBreakAfter) bars = null;
        }

        return new CliJson.LettersDocument(CliJson.Version, file, tune.Title, tune.TuneType, tune.Composer,
            tune.Meters.Select(m => m.ToString()).ToList(), null, parsed.Diagnostics.Select(CliJson.Diagnostic.From).ToList(), staves);
    }

    /// <summary>A heading line, then one line per bar: <c>Bar 3: A B C DT</c>. Repeats and endings are marked.</summary>
    public static string Format(BwwTune tune)
    {
        var sb = new System.Text.StringBuilder();
        var heading = string.Join(", ", new[] { tune.Title, tune.TuneType, string.Join(" ", tune.Meters) }.Where(s => s.Length > 0));
        sb.Append(heading.Length > 0 ? heading : "(untitled)").Append('\n');
        var width = tune.Measures.Count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        foreach (var m in tune.Measures)
        {
            var notes = string.Join(" ", m.Notes.Select(n => Letters.For(n).Label));
            var marks = new List<string>();
            if (m.LeftBar == LeftBar.RepeatStart) marks.Add("repeat from here");
            if (m.EndingLabel is not null) marks.Add($"ending {m.EndingLabel}");
            if (m.RightBar == RightBar.RepeatEnd) marks.Add("repeat back");
            var bar = m.Number.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(width);
            sb.Append($"Bar {bar}: {(notes.Length > 0 ? notes : "-")}");
            if (marks.Count > 0) sb.Append("   (").Append(string.Join("; ", marks)).Append(')');
            sb.Append('\n');
        }

        return sb.ToString();
    }
}
