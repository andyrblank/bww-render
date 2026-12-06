using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace BwwRender;

internal static partial class MusicXmlInput
{
    private const int MaxInputBytes = 32 * 1024 * 1024;
    private const int MaxEntryBytes = 32 * 1024 * 1024;
    private const int MaxExpandedBytes = 64 * 1024 * 1024;
    private const int MaxNestedArchives = 2;
    private const string ContainerPath = "META-INF/container.xml";

    private sealed record RootFile(string Path, string MediaType);

    /// <summary>
    /// Reads the score from plain XML or a compressed MusicXML or Celtic Pipes package. The caller owns the input stream.
    /// Limit input and individual expanded entries to 32 MiB, all expanded reads to 64 MiB and archive nesting to two levels
    /// inside the outer archive. DTDs are ignored, so normal MusicXML declarations can be read without network access.
    /// </summary>
    public static XDocument Read(Stream input) => ReadInput(input, allScores: false)[0];

    /// <summary>
    /// Reads scores in container order, or by extension priority and filename if no declarations can be read.
    /// All scores share the input and expansion limits. The caller owns the input stream.
    /// </summary>
    internal static IReadOnlyList<XDocument> ReadAll(Stream input) => ReadInput(input, allScores: true);

    private static IReadOnlyList<XDocument> ReadInput(Stream input, bool allScores)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var data = ReadBounded(input, MaxInputBytes, "The MusicXML input exceeds 32 MiB.");
        if (data.Length == 0) throw new InvalidDataException("The MusicXML input is empty.");
        var remaining = MaxExpandedBytes;
        return IsZip(data) ? ReadArchive(data, 0, ref remaining, allScores) : [ReadScore(data)];
    }

    private static IReadOnlyList<XDocument> ReadArchive(MemoryStream data, int depth, ref int remaining, bool allScores)
    {
        using var archive = new ZipArchive(data, ZipArchiveMode.Read, leaveOpen: true);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        var entriesIgnoringCase = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            if (entry.Name.Length == 0) continue;
            var path = entry.FullName.Replace('\\', '/');
            entries.TryAdd(path, entry);
            entriesIgnoringCase.TryAdd(path, entry);
        }

        ZipArchiveEntry? FindEntry(string path)
        {
            var normalized = path.Replace('\\', '/');
            return entries.GetValueOrDefault(normalized) ?? entriesIgnoringCase.GetValueOrDefault(normalized);
        }

        List<ZipArchiveEntry> declared = [];
        var missingRoots = new List<string>();
        if (FindEntry(ContainerPath) is { } container)
        {
            using var manifest = ReadEntry(container, ref remaining);
            foreach (var root in ReadRoots(manifest).Distinct())
            {
                if (root.MediaType.Length > 0 && !root.MediaType.Contains("musicxml", StringComparison.OrdinalIgnoreCase)
                    && ScoreExtensionOrder(root.Path) == int.MaxValue)
                    continue;
                if (FindEntry(root.Path) is { } entry)
                    declared.Add(entry);
                else
                    missingRoots.Add(root.Path);
            }
        }

        var fallback = entries
            .Where(entry => !entry.Key.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase))
            .Select(entry => (entry.Value, Order: ScoreExtensionOrder(entry.Key)))
            .Where(candidate => candidate.Order < int.MaxValue)
            .OrderBy(candidate => candidate.Order)
            .ThenBy(candidate => candidate.Value.FullName, StringComparer.Ordinal)
            .Select(candidate => candidate.Value);

        var declarations = declared.ToHashSet();
        var scores = new List<XDocument>();
        var unreadableRoots = new List<string>();
        var foundDeclaredScore = false;
        InvalidDataException? firstProblem = null;
        foreach (var entry in declared.Concat(fallback).Distinct())
        {
            var isDeclared = declarations.Contains(entry);
            if (!isDeclared && foundDeclaredScore) break;

            using var candidate = ReadEntry(entry, ref remaining);
            try
            {
                IReadOnlyList<XDocument> imported;
                if (IsZip(candidate))
                {
                    if (depth == MaxNestedArchives)
                        throw new InvalidDataException("The MusicXML archive contains too many nested archives.");
                    imported = ReadArchive(candidate, depth + 1, ref remaining, allScores);
                }
                else
                {
                    imported = [ReadScore(candidate)];
                }

                if (!allScores)
                {
                    if (declarations.Count > 1)
                        imported[0].AddAnnotation($"Multiple score documents are declared in the archive. Imported '{entry.FullName}' only.");
                    return imported;
                }

                scores.AddRange(imported);
                foundDeclaredScore |= isDeclared;
            }
            catch (InvalidDataException ex)
            {
                firstProblem ??= ex;
                if (isDeclared) unreadableRoots.Add(entry.FullName);
            }
        }

        if (scores.Count > 0)
        {
            var unavailable = missingRoots.Concat(unreadableRoots).ToArray();
            if (unavailable.Length > 0)
            {
                var names = string.Join(", ", unavailable.Take(3).Select(name => $"'{name}'"));
                var warning = $"Could not read {unavailable.Length} declared score document(s): {names}.";
                foreach (var score in scores) score.AddAnnotation(warning);
            }
            return scores;
        }

        var message = firstProblem is null
            ? "The archive does not contain a MusicXML score."
            : $"The archive does not contain a readable MusicXML score. {firstProblem.Message}";
        throw new InvalidDataException(message, firstProblem);
    }

    private static List<RootFile> ReadRoots(MemoryStream manifest)
    {
        try
        {
            return ReadXml(manifest).Descendants()
                .Where(element => element.Name.LocalName == "rootfile")
                .Select(element => new RootFile((string?)element.Attribute("full-path") ?? "", (string?)element.Attribute("media-type") ?? ""))
                .Where(root => root.Path.Length > 0)
                .ToList();
        }
        catch (XmlException)
        {
            // Older Celtic Pipes packages omit the closing question mark and misuse closing tags.
            // Their quoted rootfile attributes are intact. Read only those attributes from the malformed manifest.
            manifest.Position = 0;
            using var reader = new StreamReader(manifest, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            List<RootFile> roots = [];
            foreach (Match tag in RootFileTag().Matches(reader.ReadToEnd()))
            {
                var path = "";
                var mediaType = "";
                foreach (Match attr in RootFileAttribute().Matches(tag.Groups["attributes"].Value))
                {
                    var name = attr.Groups["name"].Value;
                    var value = WebUtility.HtmlDecode(attr.Groups["value"].Value);
                    if (name.Equals("full-path", StringComparison.OrdinalIgnoreCase)) path = value;
                    else if (name.Equals("media-type", StringComparison.OrdinalIgnoreCase)) mediaType = value;
                }

                if (path.Length > 0) roots.Add(new RootFile(path, mediaType));
            }

            return roots;
        }
    }

    [GeneratedRegex("""<rootfile\b(?<attributes>(?:[^'"<>]|"[^"]*"|'[^']*')*)>""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex RootFileTag();

    [GeneratedRegex("""(?<name>[\w:-]+)\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)')""",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex RootFileAttribute();

    private static XDocument ReadScore(MemoryStream data)
    {
        using (var reader = new StreamReader(data, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true))
        {
            Span<char> buffer = stackalloc char[1024];
            var head = buffer[..reader.ReadBlock(buffer)].TrimStart();
            if (head.StartsWith("<html", StringComparison.OrdinalIgnoreCase)
                || head.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase)
                || head.StartsWith("<head", StringComparison.OrdinalIgnoreCase)
                || head.StartsWith("<body", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The input is a saved HTML page, not a MusicXML score.");
        }

        XDocument document;
        try { document = ReadXml(data); }
        catch (XmlException ex) { throw new InvalidDataException($"The input is not valid MusicXML. {ex.Message}", ex); }

        var root = document.Root?.Name.LocalName;
        if (string.Equals(root, "html", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The input is a saved HTML page, not a MusicXML score.");
        if (root is not ("score-partwise" or "score-timewise"))
            throw new InvalidDataException("The XML does not contain a MusicXML score.");
        return document;
    }

    private static XDocument ReadXml(MemoryStream data)
    {
        data.Position = 0;
        using var reader = XmlReader.Create(data, new XmlReaderSettings
        {
            XmlResolver = null,
            DtdProcessing = DtdProcessing.Ignore,
            MaxCharactersInDocument = MaxEntryBytes,
        });
        return XDocument.Load(reader);
    }

    private static bool IsZip(MemoryStream data)
    {
        var bytes = data.GetBuffer().AsSpan(0, (int)data.Length);
        return bytes.StartsWith("PK\x03\x04"u8) || bytes.StartsWith("PK\x05\x06"u8);
    }

    private static int ScoreExtensionOrder(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".musicxml" => 0,
        ".xml" => 1,
        ".mxl" or ".cepx" => 2,
        _ => int.MaxValue,
    };

    private static MemoryStream ReadEntry(ZipArchiveEntry entry, ref int remaining)
    {
        var limit = Math.Min(remaining, MaxEntryBytes);
        var message = limit == MaxEntryBytes
            ? $"The archive entry '{entry.FullName}' exceeds 32 MiB when expanded."
            : "The MusicXML archive exceeds the total expanded size limit of 64 MiB.";
        if (entry.Length > limit) throw new InvalidDataException(message);
        using var source = entry.Open();
        var data = ReadBounded(source, limit, message);
        remaining -= (int)data.Length;
        return data;
    }

    private static MemoryStream ReadBounded(Stream source, int limit, string error)
    {
        var target = new MemoryStream();
        try
        {
            Span<byte> buffer = stackalloc byte[8192];
            int read;
            while ((read = source.Read(buffer)) > 0)
            {
                if (target.Length + read > limit) throw new InvalidDataException(error);
                target.Write(buffer[..read]);
            }

            target.Position = 0;
            return target;
        }
        catch
        {
            target.Dispose();
            throw;
        }
    }
}
