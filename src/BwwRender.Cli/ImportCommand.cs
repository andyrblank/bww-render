using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BwwRender.Cli;

/// <summary><c>import</c>: convert a MusicXML score into one draft .bww file per part.</summary>
internal static class ImportCommand
{
    internal sealed record Options(string Input, string Output, bool AllowPiobaireachd, bool AllScores);

    internal static Options Parse(string[] args)
    {
        string? input = null;
        string? output = null;
        var allowPiobaireachd = false;
        var allScores = false;
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "-o" when output is null:
                    output = CliApp.Value(args, ref i);
                    if (string.IsNullOrWhiteSpace(output) || output.StartsWith('-'))
                        throw new UsageException("'-o' needs an output directory.");
                    break;
                case "--all-scores":
                    allScores = true;
                    break;
                case "--allow-piobaireachd":
                    allowPiobaireachd = true;
                    break;
                default:
                    if (arg.StartsWith('-') || input is not null)
                        throw new UsageException("import takes one score file and an output directory.");
                    input = arg;
                    break;
            }
        }

        if (input is null || output is null)
            throw new UsageException("import needs one score file and '-o <dir>'.");
        return new Options(input, output, allowPiobaireachd, allScores);
    }

    internal static int Run(Options options, TextWriter output, TextWriter error, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var importOptions = new MusicXmlImportOptions(AllowPiobaireachd: options.AllowPiobaireachd);
            using var input = File.OpenRead(options.Input);
            IReadOnlyList<MusicXmlImportResult> scores = options.AllScores
                ? MusicXmlImporter.ConvertBook(input, importOptions) : [MusicXmlImporter.Convert(input, importOptions)];

            var stem = SafeStem(options.Input);
            var files = scores.SelectMany((score, scoreIndex) => score.Parts.Select((part, partIndex) =>
            {
                var prefix = scores.Count == 1 ? stem : $"{stem}-score-{Number(scoreIndex)}";
                var path = Path.Combine(options.Output, $"{prefix}-part-{Number(partIndex)}.bww");
                return (Path: path, Part: part);
            })).ToArray();
            var paths = files.Select(file => file.Path).ToArray();
            WriteParts(paths, files.Select(file => file.Part).ToArray(), error, ct);

            for (var i = 0; i < paths.Length; i++)
            {
                var part = files[i].Part;
                output.WriteLine($"{paths[i]} ({part.Name})");
                var label = $"{Path.GetFileName(paths[i])} ({part.Name})";
                foreach (var warning in part.Warnings)
                    error.WriteLine($"warning: {label}: {warning}");
                foreach (var issue in part.BarIssues)
                    error.WriteLine($"warning: {label}: {issue.Message}");
            }

            return CliApp.Success;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"error: {options.Input}: {ex.Message}");
            return CliApp.Failure;
        }
    }

    private static void WriteParts(string[] paths, IReadOnlyList<MusicXmlImportedPart> parts, TextWriter error, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (paths.FirstOrDefault(path => Path.Exists(path)) is { } occupied)
            throw new IOException($"'{occupied}' already exists.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(paths[0]))!);

        // CreateNew also checks for collisions introduced after preflight.
        var created = new List<string>();
        try
        {
            for (var i = 0; i < paths.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                using var stream = File.Open(paths[i], FileMode.CreateNew, FileAccess.Write, FileShare.None);
                created.Add(paths[i]);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.Write(parts[i].Bww);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            foreach (var path in created)
            {
                try { File.Delete(path); }
                catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
                {
                    error.WriteLine($"warning: could not remove incomplete output '{path}': {cleanupError.Message}");
                }
            }
            throw;
        }
    }

    private static string Number(int index) => (index + 1).ToString("00", CultureInfo.InvariantCulture);

    private static string SafeStem(string input)
    {
        var stem = Regex.Replace(Path.GetFileNameWithoutExtension(input), "[^A-Za-z0-9_-]+", "-").Trim('-', '_');
        if (stem.Length > 80) stem = stem[..80].TrimEnd('-', '_');
        return stem.Length > 0 ? stem : "score";
    }
}
