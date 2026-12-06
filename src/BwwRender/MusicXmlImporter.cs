using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BwwRender;

/// <param name="AllowPiobaireachd">Include piobaireachd-only grace groups when matching ornament sequences.</param>
/// <param name="BarsPerSystem">Bars per system when the input has no explicit breaks. Zero disables automatic breaks.</param>
public sealed record MusicXmlImportOptions(bool AllowPiobaireachd = false, int BarsPerSystem = 4);
public sealed record MusicXmlImportResult(IReadOnlyList<MusicXmlImportedPart> Parts);
public sealed record MusicXmlImportedPart(string Id, string Name, string Bww,
    IReadOnlyList<string> Warnings, IReadOnlyList<BarIssue> BarIssues);

/// <summary>Converts the pipe parts of a MusicXML, MXL or CEPX score to BWW drafts in score order.</summary>
public static partial class MusicXmlImporter
{
    /// <summary>Reads one score, leaves the input stream open and throws <see cref="InvalidDataException"/> for unreadable scores.</summary>
    public static MusicXmlImportResult Convert(Stream input, MusicXmlImportOptions? options = null)
    {
        var settings = CheckOptions(options);
        return ConvertDocument(MusicXmlInput.Read(input), settings);
    }

    /// <summary>Reads every declared score in a MusicXML or CEPX book, in archive order, leaving the input stream open.</summary>
    public static IReadOnlyList<MusicXmlImportResult> ConvertBook(Stream input, MusicXmlImportOptions? options = null)
    {
        var settings = CheckOptions(options);
        return MusicXmlInput.ReadAll(input).Select(document => ConvertDocument(document, settings)).ToArray();
    }

    private static MusicXmlImportOptions CheckOptions(MusicXmlImportOptions? options)
    {
        options ??= new();
        ArgumentOutOfRangeException.ThrowIfNegative(options.BarsPerSystem);
        return options;
    }

    private static MusicXmlImportResult ConvertDocument(XDocument document, MusicXmlImportOptions options)
    {
        var root = document.Root!;
        var metadata = ReadMetadata(root);
        var parts = ReadParts(root, metadata.IsCelticPipes);
        var inputWarnings = document.Annotations<string>().ToArray();
        return new MusicXmlImportResult(parts.Select(part =>
            new PartConverter(part, metadata, options, inputWarnings, parts.Count > 1).Convert()).ToArray());
    }

    private sealed record Part(string Id, string Name, IReadOnlyList<Measure> Measures);
    private sealed record Measure(XElement Body, string Number, bool BreakBefore);
    private sealed record FooterLine(string Text, char Alignment);
    private sealed record Metadata(IReadOnlyList<string> Titles, string Composer, string Style, int? Tempo,
        IReadOnlyList<string> Footer, IReadOnlyList<FooterLine> PositionedFooters, bool IsCelticPipes);

    private static List<Part> ReadParts(XElement root, bool decodeCelticText)
    {
        var groups = new Dictionary<string, List<Measure>>(StringComparer.Ordinal);
        if (root.Name.LocalName == "score-partwise")
        {
            foreach (var part in Children(root, "part"))
            {
                var id = Attribute(part, "id");
                if (id.Length == 0 || !groups.TryAdd(id, []))
                    throw new InvalidDataException("A MusicXML part has a missing or duplicate id.");
                foreach (var measure in Children(part, "measure"))
                    groups[id].Add(new(measure, MeasureNumber(measure, groups[id].Count), SystemBreak(measure)));
            }
        }
        else if (root.Name.LocalName == "score-timewise")
        {
            var index = 0;
            foreach (var measure in Children(root, "measure"))
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var part in Children(measure, "part"))
                {
                    var id = Attribute(part, "id");
                    if (id.Length == 0 || !seen.Add(id))
                        throw new InvalidDataException("A MusicXML measure has a missing or duplicate part id.");
                    if (!groups.TryGetValue(id, out var measures))
                        groups.Add(id, measures = []);
                    measures.Add(new(part, MeasureNumber(measure, index), SystemBreak(part) || SystemBreak(measure)));
                }
                index++;
            }
        }
        else
        {
            throw new InvalidDataException("The XML does not contain a MusicXML score.");
        }

        if (groups.Count is 0 or > 64)
            throw new InvalidDataException("A MusicXML score must contain between 1 and 64 parts.");

        var parts = new List<Part>();
        foreach (var declaration in Children(Element(root, "part-list"), "score-part"))
        {
            var id = Attribute(declaration, "id");
            if (groups.Remove(id, out var measures))
                parts.Add(new(id, MetadataText(Value(declaration, "part-name"), decodeCelticText) is { Length: > 0 } name ? name : id, measures));
        }
        parts.AddRange(groups.Select(pair => new Part(pair.Key, pair.Key, pair.Value)));
        return parts;
    }

    private static bool SystemBreak(XElement measure) => Children(measure, "print")
        .Any(p => Attribute(p, "new-system") == "yes" || Attribute(p, "new-page") == "yes");

    private static string MeasureNumber(XElement measure, int index) =>
        Attribute(measure, "number") is { Length: > 0 } number ? number : Num(index + 1);

    private static Metadata ReadMetadata(XElement root)
    {
        var identification = Element(root, "identification");
        var fields = Children(Element(identification, "miscellaneous"), "miscellaneous-field").ToList();
        var software = Children(Element(identification, "encoding"), "software").Select(x => x.Value.Trim()).ToArray();
        var isCelticPipes4 = software.Any(x => x.StartsWith("CelticPipes 4", StringComparison.OrdinalIgnoreCase));
        var isCelticPipes = fields.Any(x => Attribute(x, "name") == "music-style")
            || software.Any(x => x.StartsWith("CelticPipes", StringComparison.OrdinalIgnoreCase));
        string Text(string? value) => MetadataText(value, isCelticPipes);
        var title = Lines(Text(Value(Element(root, "work"), "work-title") is { Length: > 0 } work
            ? work : Value(root, "movement-title")));
        var composer = Lines(Text(Children(identification, "creator")
            .FirstOrDefault(x => Attribute(x, "type").Equals("composer", StringComparison.OrdinalIgnoreCase))?.Value));
        string Field(string name) => Text(fields.FirstOrDefault(x => Attribute(x, "name") == name)?.Value);
        var style = Lines(Field("music-style")).LastOrDefault() ?? Field("tune-type");
        int? tempo = null;
        var match = StyleTempo().Match(style);
        if (match.Success && match.Index > 0 && style[..match.Index].Any(char.IsLetter)
            && int.TryParse((match.Groups[1].Success ? match.Groups[1] : match.Groups[2]).Value, out var bpm) && bpm is >= 20 and <= 300)
        {
            tempo = bpm;
            style = style[..match.Index].TrimEnd();
        }

        var positioned = new List<FooterLine>();
        if (isCelticPipes)
        {
            foreach (var (field, align) in new[] { ("right", 'R'), ("centre", 'C'), ("left", 'L') })
            {
                var text = string.Join(' ', Lines(Field($"footer-{field}-text")).Where(line => !CelticFooterBoilerplate().IsMatch(line)));
                if (text.Length > 0) positioned.Add(new(text, align));
            }
        }

        // Celtic Pipes 4 catalog exports can pack several BWW title lines into one XML field.
        var titles = isCelticPipes4 ? title : title.Take(1).ToArray();
        var footer = title.Skip(titles.Length).Concat(composer.Skip(1))
            .Concat(Children(identification, "rights").SelectMany(x => Lines(Text(x.Value)))
                .Where(line => !isCelticPipes || !CelticFooterBoilerplate().IsMatch(line))
                .Where(line => positioned.All(item => item.Text != line)));
        return new(titles, composer.FirstOrDefault() ?? "", style, tempo,
            footer.Distinct(StringComparer.Ordinal).ToArray(), positioned, isCelticPipes);
    }

    [GeneratedRegex(@"\s+(\d{2,3})\s*(?:bpm)?$|(?<=\D)(\d{2,3})\s*bpm$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StyleTempo();

    [GeneratedRegex(@"^(?:Page\s+\d+\s+of\s+\d+|Written with CelticPipes(?:\s*\((?:https?://)?(?:www\.)?celticpipes\.(?:net|com)/?\))?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CelticFooterBoilerplate();

    private static string MetadataText(string? value, bool decodeCelticText)
    {
        var text = value?.Trim() ?? "";
        return decodeCelticText && !text.Any(char.IsWhiteSpace) && EncodedText().IsMatch(text) ? WebUtility.UrlDecode(text) : text;
    }

    [GeneratedRegex("%[0-9a-fA-F]{2}|\\w\\+\\w", RegexOptions.CultureInvariant)]
    private static partial Regex EncodedText();

    private static string[] Lines(string text) => text.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static XElement? Element(XElement? element, string name) => element?.Element(element.Name.Namespace + name);
    private static IEnumerable<XElement> Children(XElement? element, string name) =>
        element?.Elements(element.Name.Namespace + name) ?? [];
    private static string Value(XElement? element, string name) => Element(element, name)?.Value.Trim() ?? "";
    private static string Attribute(XElement? element, string name) => (string?)element?.Attribute(name) ?? "";
    private static int Integer(string value, int fallback = 0) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : fallback;
    private static decimal Decimal(string value) =>
        decimal.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            ? number : 0;
    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void Header(StringBuilder bww, string value, char type, char alignment = 'L')
    {
        if (value.Length == 0) return;
        // Quotes delimit a BWW text item. Curly quotes keep the text readable through the BWW parser.
        var clean = string.Join(' ', Lines(value)).Replace('"', '”');
        if (clean.Length > 500)
            clean = clean[..(char.IsHighSurrogate(clean[499]) ? 499 : 500)];
        bww.Append('"').Append(clean).Append("\",(").Append(type).Append(',').Append(alignment).Append(",0,0,Times New Roman,14,400,0,0,0,0,0,0)\n");
    }
}
