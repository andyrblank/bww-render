using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BwwRender.Cli;

/// <summary>
/// The JSON documents of <c>check --json</c> and <c>letters --json</c> (described in the README). Property names are
/// camelCase, text is written as it is (not escaped to ASCII), and <c>version</c> changes only when a property is
/// removed or changes meaning; new properties may appear.
/// </summary>
public static class CliJson
{
    public const int Version = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NewLine = "\n", // the same on every platform
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static string Write<T>(T document) => JsonSerializer.Serialize(document, Options) + "\n";

    /// <summary>A parser diagnostic. Line and column are 1-based.</summary>
    public sealed record Diagnostic(int Line, int Column, string Message)
    {
        public static Diagnostic From(BwwDiagnostic d) => new(d.Line, d.Column, d.Message);
    }

    /// <summary>A bar whose length does not match the time signature.</summary>
    public sealed record BarIssueJson(int Bar, double Beats, double Expected, string Message)
    {
        public static BarIssueJson From(BarIssue i) => new(i.Bar, i.Beats, i.Expected, i.Message);
    }

    public sealed record CheckFile(
        string File, string Title, string Type, string Composer, IReadOnlyList<string> Meters, int BarCount, int NoteCount,
        bool Clean, string? Error, IReadOnlyList<Diagnostic> Diagnostics, IReadOnlyList<BarIssueJson> BarIssues, string Sha256);

    public sealed record CheckDocument(int Version, IReadOnlyList<CheckFile> Files);

    public sealed record LettersBar(int Bar, IReadOnlyList<string> Letters, bool RepeatStart, bool RepeatEnd, string? Ending, string? Bracket);

    public sealed record LettersStaff(int Staff, IReadOnlyList<LettersBar> Bars);

    public sealed record LettersDocument(
        int Version, string File, string Title, string Type, string Composer, IReadOnlyList<string> Meters, string? Error,
        IReadOnlyList<Diagnostic> Diagnostics, IReadOnlyList<LettersStaff> Staves);
}
