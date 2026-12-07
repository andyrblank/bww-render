using System.Globalization;
using System.Text;
using System.Xml;

namespace BwwRender;

/// <summary>One part to write into a version 1 BWWM document.</summary>
public sealed record BwwmPartInput(string Id, string Name, string? Description, int Order, string Bww);

/// <summary>Writes version 1 BWWM XML readable by <see cref="BwwmReader"/>.</summary>
public static class BwwmWriter
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>Serialises <paramref name="document"/> as a <c>&lt;bwwm version="1"&gt;</c> XML document.</summary>
    public static string Write(BwwmDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Write(document.Parts.Select(p => new BwwmPartInput(p.Id, p.Name, p.Description, p.Order, p.Bww)).ToList());
    }

    /// <summary>Serialises <paramref name="parts"/> as a <c>&lt;bwwm version="1"&gt;</c> XML document sorted by ascending order.</summary>
    public static string Write(IReadOnlyList<BwwmPartInput> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count == 0)
            throw new ArgumentException("BWWM requires at least one part.", nameof(parts));

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var orders = new HashSet<int>();
        foreach (var part in parts)
        {
            ArgumentNullException.ThrowIfNull(part);
            if (string.IsNullOrWhiteSpace(part.Id))
                throw new ArgumentException("Every BWWM part must have a non-empty 'Id'.", nameof(parts));
            if (!ids.Add(part.Id))
                throw new ArgumentException($"Duplicate BWWM part ID '{part.Id}'.", nameof(parts));
            if (string.IsNullOrWhiteSpace(part.Name))
                throw new ArgumentException($"BWWM part '{part.Id}' must have a non-empty 'Name'.", nameof(parts));
            if (part.Order < 1)
                throw new ArgumentException($"BWWM part '{part.Id}' must have a positive integer order.", nameof(parts));
            if (!orders.Add(part.Order))
                throw new ArgumentException($"Duplicate BWWM part order '{part.Order}'.", nameof(parts));
            if (string.IsNullOrWhiteSpace(part.Bww))
                throw new ArgumentException($"BWWM block '{part.Id}' must contain non-empty BWW text.", nameof(parts));
        }

        var ordered = parts.OrderBy(p => p.Order).ToList();
        using var stream = new MemoryStream();
        var settings = new XmlWriterSettings
        {
            Encoding = Utf8NoBom,
            Indent = true,
            OmitXmlDeclaration = true,
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.None,
        };
        using (var w = XmlWriter.Create(stream, settings))
        {
            w.WriteStartElement("bwwm");
            w.WriteAttributeString("version", "1");

            w.WriteStartElement("header");
            foreach (var part in ordered)
            {
                w.WriteStartElement("part");
                w.WriteAttributeString("id", XmlText.Clean(part.Id));
                w.WriteAttributeString("name", XmlText.Clean(part.Name));
                if (part.Description is not null)
                    w.WriteAttributeString("description", XmlText.Clean(part.Description));
                w.WriteAttributeString("order", part.Order.ToString(CultureInfo.InvariantCulture));
                w.WriteEndElement();
            }
            w.WriteEndElement(); // header

            w.WriteStartElement("blocks");
            foreach (var part in ordered)
            {
                w.WriteStartElement("block");
                w.WriteAttributeString("part", XmlText.Clean(part.Id));
                WriteBlockText(w, XmlText.Clean(part.Bww));
                w.WriteEndElement();
            }
            w.WriteEndElement(); // blocks

            w.WriteEndElement(); // bwwm
        }

        return Utf8NoBom.GetString(stream.ToArray());
    }

    private static void WriteBlockText(XmlWriter w, string text)
    {
        var index = 0;
        while (index < text.Length)
        {
            var cr = text.IndexOf('\r', index);
            if (cr < 0)
            {
                WriteCDataSafe(w, text[index..]);
                break;
            }

            if (cr > index)
                WriteCDataSafe(w, text[index..cr]);
            w.WriteRaw("&#13;");
            index = cr + 1;
        }
    }

    private static void WriteCDataSafe(XmlWriter w, string chunk)
    {
        var start = 0;
        while (start < chunk.Length)
        {
            var close = chunk.IndexOf("]]>", start, StringComparison.Ordinal);
            if (close < 0)
            {
                w.WriteCData(chunk[start..]);
                break;
            }

            // Split around "]]>" so the CDATA section ends after "]]" and the next begins with ">".
            w.WriteCData(chunk[start..(close + 2)]);
            start = close + 2;
        }
    }
}
