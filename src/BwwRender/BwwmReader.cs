using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace BwwRender;

/// <summary>A BWWM part, including its original BWW text and the existing parser's result.</summary>
public sealed record BwwmPart(string Id, string Name, string? Description, int Order, string Bww, BwwParseResult Parsed);

/// <summary>A validated BWWM document. Parts are in the display order declared in the header.</summary>
public sealed class BwwmDocument
{
    internal BwwmDocument(IReadOnlyList<BwwmPart> parts) => Parts = parts;

    public int Version => 1;
    public IReadOnlyList<BwwmPart> Parts { get; }

    /// <summary>Returns the selected part's ordinary BWW text; the ID is case-sensitive.</summary>
    public string ExportPart(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return Parts.FirstOrDefault(part => part.Id == id)?.Bww
            ?? throw new KeyNotFoundException($"BWWM part '{id}' was not found.");
    }
}

/// <summary>Reads version 1 BWWM XML. Structural errors throw <see cref="InvalidDataException"/>.</summary>
public static class BwwmReader
{
    public static BwwmDocument Read(string xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        XDocument document;
        try
        {
            using var input = new StringReader(xml);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
            });
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException($"Invalid BWWM XML at line {ex.LineNumber}, column {ex.LinePosition}: {ex.Message}", ex);
        }

        var root = document.Root;
        if (root?.Name != "bwwm") throw new InvalidDataException("BWWM XML must have a <bwwm> root.");
        if ((string?)root.Attribute("version") != "1")
            throw new InvalidDataException("Unsupported or missing BWWM version; expected version '1'.");

        var header = RequiredSection(root, "header");
        var blocks = RequiredSection(root, "blocks");
        if (root.Elements().Any(e => e.Name != "header" && e.Name != "blocks"))
            throw new InvalidDataException("BWWM may only contain <header> and <blocks> sections.");
        if (header.Elements().Any(e => e.Name != "part"))
            throw new InvalidDataException("The BWWM header may only contain part definitions.");
        if (blocks.Elements().Any(e => e.Name != "block"))
            throw new InvalidDataException("The BWWM blocks section may only contain blocks.");

        var definitions = new List<(string Id, string Name, string? Description, int Order)>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var orders = new HashSet<int>();
        foreach (var part in header.Elements("part"))
        {
            var id = RequiredAttribute(part, "id", "part definition");
            if (!ids.Add(id)) throw new InvalidDataException($"Duplicate BWWM part definition ID '{id}'.");
            var name = RequiredAttribute(part, "name", $"part definition '{id}'");
            var orderText = (string?)part.Attribute("order");
            if (!int.TryParse(orderText, NumberStyles.None, CultureInfo.InvariantCulture, out var order) || order < 1)
                throw new InvalidDataException($"BWWM part '{id}' must have a positive integer order.");
            if (!orders.Add(order)) throw new InvalidDataException($"Duplicate BWWM part order '{order}'.");
            if (part.HasElements) throw new InvalidDataException($"BWWM part definition '{id}' must not contain elements.");
            definitions.Add((id, name, (string?)part.Attribute("description"), order));
        }
        if (definitions.Count == 0) throw new InvalidDataException("The BWWM header must contain at least one part definition.");

        var textById = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var block in blocks.Elements("block"))
        {
            var id = RequiredAttribute(block, "part", "block");
            if (!ids.Contains(id)) throw new InvalidDataException($"BWWM block references undefined part '{id}'.");
            if (block.HasElements) throw new InvalidDataException($"BWWM block '{id}' must contain only BWW text.");
            var text = block.Value;
            if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException($"BWWM block '{id}' is empty.");
            if (!textById.TryAdd(id, text)) throw new InvalidDataException($"Duplicate BWWM block for part '{id}'.");
        }

        var parts = new List<BwwmPart>();
        foreach (var definition in definitions.OrderBy(p => p.Order))
        {
            if (!textById.TryGetValue(definition.Id, out var text))
                throw new InvalidDataException($"BWWM block is missing for part '{definition.Id}'.");
            parts.Add(new BwwmPart(definition.Id, definition.Name, definition.Description, definition.Order, text, BwwParser.Parse(text)));
        }
        return new BwwmDocument(parts.AsReadOnly());
    }

    private static XElement RequiredSection(XElement root, string name)
    {
        var sections = root.Elements(name).ToList();
        return sections.Count == 1
            ? sections[0]
            : throw new InvalidDataException($"BWWM must contain exactly one <{name}> section.");
    }

    private static string RequiredAttribute(XElement element, string name, string context)
    {
        var value = (string?)element.Attribute(name);
        return !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidDataException($"BWWM {context} must have a non-empty '{name}' attribute.");
    }
}
