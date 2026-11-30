using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BwwRender.Cli;

/// <summary>
/// <c>tokens</c>: writes <c>docs/bww-tokens.json</c>, the machine-readable token tables of the BWW format spec
/// (bww-format-spec SPEC.md), which that repository publishes too.
/// </summary>
/// <remarks>
/// Everything that can be computed is computed from the library: the embellishment table, the letter each embellishment
/// gives a D, the canonical name for each gracenote sequence, and whether the engraver draws each listed token (the MEI
/// changes when the token is removed). The catalog (a folder of .bww files, for example the intertechnics catalog, which
/// is not in this repository) is read only to count how often each embellishment is used; without it the counts already
/// in the output file are kept. <c>BwwTokensJsonTests</c> checks the file against the parser, <see cref="Letters"/> and
/// <see cref="MeiWriter"/>, so run this again after changing any of them.
/// </remarks>
public static partial class TokensCommand
{
    public const string DefaultOut = "docs/bww-tokens.json";

    public sealed record Options(string? Catalog, string Out);

    private sealed record Pattern(string Id, string Regex, string Meaning, string Context, string[] Examples);

    private sealed record Token(string Name, string Meaning, string Example);

    private sealed record Group(string Id, string Title, Token[] Tokens);

    [GeneratedRegex(@"""[^""\r\n]{0,600}""(?:[ \t]*,[ \t]*\(?[^)""\r\n]{0,300}\))?|^[ \t]*(?:MIDINoteMappings|FrequencyMappings|InstrumentMappings|GracenoteDurations|FontSizes|TuneFormat),\s*\([^)]{0,300}\)|^[ \t]*(?:New[ \t]+)?Roman,[0-9,]+\)", RegexOptions.Multiline)]
    private static partial Regex QuotedText(); // the parser's own pattern for quoted text and the header's mapping lines

    private static readonly (string Token, string Lower, string Name, string Letter)[] Pitches =
    [
        ("LG", "lg", "Low G", "G"), ("LA", "la", "Low A", "A"), ("B", "b", "B", "B"), ("C", "c", "C", "C"),
        ("D", "d", "D", "D"), ("E", "e", "E", "E"), ("F", "f", "F", "F"), ("HG", "hg", "High G", "HG"),
        ("HA", "ha", "High A", "HA"),
    ];

    // One family per line of the embellishment table (Embellishments.Families), in order.
    private static readonly string[] FamilyNames =
    [
        "Single gracenotes", "Doublings", "Thumb doublings", "Half doublings", "Strikes (single gracenote)",
        "G-gracenote strikes", "Thumb strikes", "Half strikes", "Grips", "G-gracenote grips", "Thumb grips", "Half grips",
        "Taorluaths and bubblys", "Birls", "D throws", "Peles", "Thumb peles", "Half peles", "Double strikes",
        "G-gracenote double strikes", "Thumb double strikes", "Half double strikes", "Triple strikes",
        "G-gracenote triple strikes", "Thumb triple strikes", "Half triple strikes",
        "Two gracenotes (D, E or F first)", "Two gracenotes (High G or High A first)",
        "Piobaireachd movements", "Cadences", "Echo beats", "Piobaireachd movements over or under the next note",
    ];

    private static readonly Pattern[] Patterns =
    [
        new("note", @"^(LG|LA|[B-F]|HG|HA)([lr]?)_(1|2|4|8|16|32)$",
            "Melody note: pitch, optional beam mark (r starts or continues a beam, l ends it), then the written value (1 whole … 32 thirty-second).",
            "& 4_4 {token} !t", ["LG_4", "Dr_8", "El_16", "HA_1", "Cr_32"]),
        new("timeSignature", @"^(\d{1,2})_(1|2|4|8|16|32)$",
            "Time signature, count_unit (2_4, 6_8 …). Usually right after the key signature on the first staff.",
            "& {token} D_4 !t", ["2_4", "3_4", "4_4", "6_8", "9_8", "12_8", "2_2", "5_4"]),
        new("dot", @"^('{1,2})(lg|la|b|c|d|e|f|hg|ha)$",
            "Dot (') or double dot ('') on the note before it. The pitch is where the dot is drawn, which is often not the note's pitch; it is ignored.",
            "& 4_4 Dr_8 {token} El_16 F_4 HG_4 HA_4 !t", ["'d", "''d", "'e", "'hg", "'lg"]),
        new("rest", @"^REST_(1|2|4|8|16|32)$", "Rest of the written value.",
            "& 4_4 D_4 {token} !t", ["REST_4", "REST_2", "REST_8", "REST_1"]),
        new("accidental", @"^(?:flat|natural|sharp)(?:lg|la|[b-f]|hg|ha)$",
            "Accidental on the next note. sharpf and sharpc at the start of a staff are the key signature instead. Letters ignore accidentals.",
            "& 4_4 {token} C_4 D_4 E_4 F_4 !t", ["naturalc", "naturalf", "flatc", "flatb", "sharpd", "sharphg"]),
        new("fermata", @"^fermat(lg|la|b|c|d|e|f|hg|ha)$", "Fermata (pause) over the note before it.",
            "& 4_4 D_4 E_4 F_4 HG_4 {token} !t", ["fermathg", "fermatd", "fermatla"]),
        new("ending", @"^'([1-9]\d{0,2})$",
            "Start of a first or second time ending. '1 first time, '2 second time, '22…'28 second of n (labelled 2 of 3), '224 second and fourth (2 of 2 & 4). Closed by _'.",
            "& 4_4 D_4 E_4 F_4 HG_4 ! {token} D_4 E_4 F_4 HG_4 _' !t", ["'1", "'2", "'22", "'24", "'224"]),
        new("tupletStart", @"^\^([1-9])([1-9])?([se])$",
            "Tuplet bracket: ^3s … ^3e is a triplet (3 in the time of 2), ^2s … ^2e a duplet (2 in the time of 3), ^53s … ^53e five in the time of three.",
            "& 4_4 {token} Dr_8 E_8 Fl_8 ^3e HG_4 !t", ["^3s", "^2s", "^53s"]),
        new("oldTriplet", @"^\^3(lg|la|b|c|d|e|f|hg|ha)$",
            "Old style triplet: closes a triplet of the three notes before it (the pitch is where the 3 is drawn).",
            "& 4_4 Dr_8 E_8 Fl_8 {token} HG_4 !t", ["^3f", "^3hg", "^3d"]),
        new("oldTie", @"^\^t(lg|la|b|c|d|e|f|hg|ha)$",
            "Old style tie, written after the first of the two tied notes (the pitch is where the tie is drawn).",
            "& 4_4 HG_4 D_4 {token} D_4 F_4 !t", ["^td", "^tla", "^thg", "^tc"]),
    ];

    private const string E = "& 4_4 D_4 E_4 F_4 HG_4"; // one full bar

    private static readonly Group[] Groups =
    [
        new("staff", "Staves and key",
        [
            new("&", "Starts a staff (one printed line of music). Each music line of the file begins with it.", $"{E} ! & D_4 E_4 F_4 HG_4 !t"),
            new("sharpf", "Key signature sharp on F; written after & on every staff. Pipe tunes always have sharpf sharpc.", "& sharpf sharpc 4_4 D_4 E_4 F_4 HG_4 !t"),
            new("sharpc", "Key signature sharp on C.", "& sharpf sharpc 4_4 D_4 E_4 F_4 HG_4 !t"),
        ]),
        new("meter", "Time signatures",
        [
            new("C", "Common time, read as 4/4.", "& C D_4 E_4 F_4 HG_4 !t"),
            new("C_", "Cut time, read as 2/2.", "& C_ D_2 E_2 !t"),
            new("3_4", "A second time signature later in the tune (a meter change).", "& 2_4 D_4 E_4 ! 3_4 D_4 E_4 F_4 !t"),
        ]),
        new("bars", "Barlines and repeats",
        [
            new("!", "Barline.", $"{E} ! D_4 E_4 F_4 HG_4 !t"),
            new("!t", "Barline that ends a staff line.", $"{E} !t & D_4 E_4 F_4 HG_4 !t"),
            new("!!", "Double barline.", $"{E} !! D_4 E_4 F_4 HG_4 !t"),
            new("!!t", "Double barline that ends a staff line.", $"{E} !!t & D_4 E_4 F_4 HG_4 !t"),
            new("I!''", "Repeat start (barline with dots on the right).", "& 4_4 I!'' D_4 E_4 F_4 HG_4 ''!I"),
            new("I!", "Repeat start without the dots in the token (same meaning as I!'').", "& 4_4 I! D_4 E_4 F_4 HG_4 ''!I"),
            new("''!I", "Repeat end.", $"{E} ! D_4 E_4 F_4 HG_4 ''!I & D_4 E_4 F_4 HG_4 !t"),
            new("''!It", "Repeat end that ends a staff line.", $"{E} ''!It & D_4 E_4 F_4 HG_4 !t"),
            new("!I", "End of a part or the tune (thin-thick barline).", $"{E} !I & D_4 E_4 F_4 HG_4 !t"),
            new("!It", "End barline that ends a staff line.", $"{E} !It & D_4 E_4 F_4 HG_4 !t"),
        ]),
        new("endings", "Endings and brackets",
        [
            new("'1", "First time ending starts.", "& 4_4 I!'' D_4 E_4 F_4 HG_4 ! '1 D_4 E_4 F_4 HG_4 _' ''!I '2 D_4 E_4 F_4 HG_4 _' !I"),
            new("'2", "Second time ending starts.", "& 4_4 I!'' D_4 E_4 F_4 HG_4 ! '1 D_4 E_4 F_4 HG_4 _' ''!I '2 D_4 E_4 F_4 HG_4 _' !I"),
            new("_'", "Closes the open ending, or else the open singling, doubling, bis or introduction bracket, at the end of its bar.", "& 4_4 D_4 E_4 F_4 HG_4 ! '2 D_4 E_4 F_4 HG_4 _' ! D_4 E_4 F_4 HG_4 !I"),
            new("'si", "Singling bracket: drawn like an ending over the bars up to _'. Playback ignores it.", "& 4_4 'si D_4 E_4 F_4 HG_4 ! D_4 E_4 F_4 HG_4 _' ! D_4 E_4 F_4 HG_4 !t"),
            new("'do", "Doubling bracket, as 'si.", "& 4_4 'do D_4 E_4 F_4 HG_4 ! D_4 E_4 F_4 HG_4 _' ! D_4 E_4 F_4 HG_4 !t"),
            new("'intro", "Introduction bracket, as 'si.", "& 4_4 'intro D_4 E_4 F_4 HG_4 ! D_4 E_4 F_4 HG_4 _' ! D_4 E_4 F_4 HG_4 !t"),
            new("'bis", "Bis (play twice) bracket, closed by bis_' (sometimes _').", "& 4_4 'bis D_4 E_4 F_4 HG_4 ! D_4 E_4 F_4 HG_4 bis_' ! D_4 E_4 F_4 HG_4 !t"),
            new("bis_'", "Ends a bis bracket. Some files also write it inside endings, where it changes nothing.", "& 4_4 'bis D_4 E_4 F_4 HG_4 bis_' ! D_4 E_4 F_4 HG_4 !t"),
        ]),
        new("ties", "Ties and tuplets",
        [
            new("^ts", "Tie start, before the first tied note.", "& 4_4 HG_4 ^ts E_4 E_4 ^te F_4 !t"),
            new("^te", "Tie end, after the second tied note.", "& 4_4 HG_4 ^ts E_4 E_4 ^te F_4 !t"),
            new("^3s", "Triplet starts.", "& 2_4 ^3s Dr_8 E_8 Fl_8 ^3e HG_4 !t"),
            new("^3e", "Triplet ends.", "& 2_4 ^3s Dr_8 E_8 Fl_8 ^3e HG_4 !t"),
            new("^2s", "Duplet starts (2 in the time of 3).", "& 6_8 ^2s Dr_8 El_8 ^2e HG_4 'hg !t"),
        ]),
        new("rests", "Rest aliases",
        [
            new("wrst", "Whole rest (an alias of REST_1 seen in real files).", $"{E} ! wrst !t"),
            new("hrst", "Half rest (an alias of REST_2 seen in real files).", "& 4_4 D_4 E_4 hrst !t"),
        ]),
        new("marks", "Accidentals and fermatas",
        [
            new("naturalc", "Natural on the next C.", "& 4_4 naturalc C_4 D_4 E_4 F_4 !t"),
            new("naturalf", "Natural on the next F.", "& 4_4 naturalf F_4 D_4 E_4 C_4 !t"),
            new("cnat", "An alias of naturalc seen in real files.", "& 4_4 cnat C_4 D_4 E_4 F_4 !t"),
            new("flatc", "Flat on the next C.", "& 4_4 flatc C_4 D_4 E_4 F_4 !t"),
            new("fermatd", "Fermata on the D before it.", "& 4_4 HG_4 E_4 F_4 D_4 fermatd !t"),
        ]),
        new("text", "Text marks",
        [
            new("fine", "Fine (end here after the da capo).", $"{E} !t & D_4 E_4 F_4 HG_4 fine !I"),
            new("dacapoalfine", "D.C. al Fine.", $"{E} !t & D_4 E_4 F_4 HG_4 dacapoalfine !I"),
            new("dalsegno", "D.S. (back to the segno).", $"{E} !t & D_4 E_4 F_4 HG_4 dalsegno !I"),
            new("dacapoalcoda", "D.C. al Coda.", $"{E} !t & D_4 E_4 F_4 HG_4 dacapoalcoda !I"),
            new("segno", "Segno sign.", "& 4_4 segno D_4 E_4 F_4 HG_4 !t"),
            new("coda", "Coda sign.", "& 4_4 coda D_4 E_4 F_4 HG_4 !t"),
            new("codasection", "Coda sign where the coda section starts (drawn as coda).", "& 4_4 codasection D_4 E_4 F_4 HG_4 !t"),
        ]),
        new("abbreviations", "Piobaireachd abbreviations",
        [
            new("pt", "Taorluath abbreviation: a T under the note before. ptb, phtla, ptlg, ptbrea and the other pt…/pht… names draw the same.", "& 4_4 LA_4 pt E_4 C_4 LA_4 !t"),
            new("pc", "Crunluath abbreviation: a c under the note before. pcb, phcla, pclg and the other pc…/phc… names draw the same.", "& 4_4 LA_4 pc E_4 C_4 LA_4 !t"),
            new("pl", "Lemluath abbreviation: an L under the note before. plb, phlla and the other pl…/phl… names draw the same.", "& 4_4 LA_4 pl E_4 C_4 LA_4 !t"),
        ]),
        new("layout", "Layout and quirks",
        [
            new("space", "Extra horizontal space (Bagpipe Music Writer layout only).", "& 4_4 D_4 space E_4 F_4 HG_4 !t"),
            new("!gg", "A barline typed with no space before the next note's gracenote; read as ! then gg.", $"{E} !gg D_4 E_4 F_4 HG_4 !t"),
        ]),
    ];

    // Names the parser reports instead of expanding: only this catalog uses them, and no reference (BMW's symbol map,
    // limepipes, bww2tex, WebPiper) defines them. Everything else BMW defines is read since G6.
    private static readonly string[] NotExpanded = ["flick", "hflick", "sp2"];

    // Text lines ("text",(tag,...)). Set by hand from MeiWriter (page header and footer when Header is on, I text as a
    // direction); checked on the whole catalog by the coverage command, not by the unit tests.
    private static readonly (string Tag, string Meaning, bool Drawn)[] TextTags =
    [
        ("T", "Title", true),
        ("Y", "Tune type, e.g. March, Strathspey", true),
        ("M", "Composer or arranger", true),
        ("F", "Footer, e.g. a band name or copyright (drawn when the layout has a footer)", true),
        ("I", "Inline text above a staff, e.g. part or variation names", true),
        ("X", "Free text placed at page coordinates", false),
    ];

    private static readonly string[] HeaderLines =
    [
        "Bagpipe Reader:1.0 (or Bagpipe Music Writer Gold:1.0, Bagpipe Musicworks Gold:1.0)", "MIDINoteMappings,(…)",
        "FrequencyMappings,(…)", "InstrumentMappings,(…)", "GracenoteDurations,(…)", "FontSizes,(…)",
        "TuneFormat,(…)", "TuneTempo,<beats per minute>",
    ];

    public static Options Parse(string[] args)
    {
        string? catalog = null, outFile = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--catalog") catalog = CliApp.Value(args, ref i);
            else if (args[i] is "--out" or "-o") outFile = CliApp.Value(args, ref i);
            else if (args[i].StartsWith('-')) throw new UsageException($"Unknown option '{args[i]}'.");
            else throw new UsageException("tokens takes no file; use --catalog <folder> and --out <file>.");
        }

        if (catalog is not null && !Directory.Exists(catalog)) throw new UsageException($"--catalog '{catalog}' is not a folder.");
        return new Options(catalog, outFile ?? DefaultOut);
    }

    public static int Run(Options options, TextWriter output, TextWriter error)
    {
        var counts = options.Catalog is not null ? CatalogCounts(options.Catalog) : ExistingCounts(options.Out);
        var problems = new List<string>();
        var data = Build(counts, problems);
        if (problems.Count > 0)
        {
            error.WriteLine("error: the token tables were not written:");
            foreach (var p in problems) error.WriteLine("  " + p);
            return CliApp.Failure;
        }

        var full = Path.GetFullPath(options.Out);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, PrettyJson.Write(data.Json) + "\n", new UTF8Encoding(false));
        output.WriteLine($"wrote {options.Out}: {data.Embellishments} embellishments, {data.Tokens} tokens, {Patterns.Length} patterns");
        return CliApp.Success;
    }

    /// <summary>How often each embellishment is written outside quoted text in the .bww files under a folder.</summary>
    private static Dictionary<string, int> CatalogCounts(string catalog)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(catalog, "*", SearchOption.AllDirectories))
        {
            if (!string.Equals(Path.GetExtension(path), ".bww", StringComparison.OrdinalIgnoreCase)) continue;
            var raw = File.ReadAllBytes(path);
            if (Array.IndexOf(raw, (byte)0) >= 0) continue;
            var text = QuotedText().Replace(Encoding.UTF8.GetString(raw), " ");
            foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (Embellishments.TryGet(word, out _)) counts[word] = counts.GetValueOrDefault(word) + 1;
            }
        }

        return counts;
    }

    /// <summary>The corpusUses (or the older catalogUses) already recorded in a tokens file, by embellishment name.</summary>
    private static Dictionary<string, int> ExistingCounts(string path)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!File.Exists(path)) return counts;
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        if (!doc.RootElement.TryGetProperty("embellishments", out var list)) return counts;
        foreach (var e in list.EnumerateArray())
        {
            var uses = e.TryGetProperty("corpusUses", out var c) ? c : e.TryGetProperty("catalogUses", out var o) ? o : default;
            counts[e.GetProperty("name").GetString()!] = uses.ValueKind == JsonValueKind.Number ? uses.GetInt32() : 0;
        }

        return counts;
    }

    private static string MeiOf(string text) =>
        MeiWriter.Write(BwwParser.Parse(text).Tune, new MeiOptions { Letters = false, EncodedBreaks = true, Header = true });

    private static string? WithoutLast(string text, string token)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var at = words.LastIndexOf(token);
        if (at < 0) return null;
        words.RemoveAt(at);
        return string.Join(' ', words);
    }

    /// <summary>Whether the engraver draws the token: the MEI changes when it is removed. Null when removing it breaks the example.</summary>
    private static bool? Drawn(string token, string example)
    {
        var rest = WithoutLast(example, token);
        if (rest is null || BwwParser.Parse(rest).Diagnostics.Count > 0) return null;
        return MeiOf(example) != MeiOf(rest);
    }

    private static string LetterOnD(IReadOnlyList<string> graces) =>
        Letters.For(new BwwNote { Id = "n1", Pitch = "D", Duration = 4, Graces = graces }).Label;

    private static (JsonObject Json, int Embellishments, int Tokens) Build(IReadOnlyDictionary<string, int> counts, List<string> problems)
    {
        foreach (var p in Patterns)
        {
            var rx = new Regex(p.Regex);
            foreach (var ex in p.Examples)
            {
                if (!rx.IsMatch(ex)) problems.Add($"pattern {p.Id}: {ex} does not match");
                var diagnostics = BwwParser.Parse(p.Context.Replace("{token}", ex, StringComparison.Ordinal)).Diagnostics;
                if (diagnostics.Count > 0) problems.Add($"pattern {p.Id}: {ex}: {string.Join("; ", diagnostics.Select(d => d.Message))}");
            }
        }

        var groups = new List<object?>();
        var tokenCount = 0;
        foreach (var g in Groups)
        {
            var tokens = new List<object?>();
            foreach (var t in g.Tokens)
            {
                var diagnostics = BwwParser.Parse(t.Example).Diagnostics;
                if (diagnostics.Count > 0) problems.Add($"token {t.Name}: {string.Join("; ", diagnostics.Select(d => d.Message))}");
                tokens.Add(new JsonObject { { "token", t.Name }, { "meaning", t.Meaning }, { "example", t.Example }, { "drawn", Drawn(t.Name, t.Example) ?? true } });
                tokenCount++;
            }

            groups.Add(new JsonObject { { "id", g.Id }, { "title", g.Title }, { "tokens", tokens } });
        }

        var families = Embellishments.Families;
        if (families.Count != FamilyNames.Length) problems.Add($"{families.Count} embellishment lines but {FamilyNames.Length} family names");
        var order = new List<(string Name, IReadOnlyList<string> Graces, string Family)>();
        for (var i = 0; i < Math.Min(families.Count, FamilyNames.Length); i++)
        {
            foreach (var name in families[i])
            {
                Embellishments.TryGet(name, out var graces);
                order.Add((name, graces, FamilyNames[i]));
            }
        }

        var canonical = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, graces, _) in order) canonical.TryAdd(string.Join(' ', graces), name); // first in table order wins: simpler families come first
        var embellishments = order.Select(e => (object?)new JsonObject
        {
            { "name", e.Name },
            { "graces", e.Graces },
            { "family", e.Family },
            { "beforeD", LetterOnD(e.Graces) },
            { "canonical", canonical[string.Join(' ', e.Graces)] },
            { "corpusUses", counts.GetValueOrDefault(e.Name) },
        }).ToList();

        foreach (var name in NotExpanded)
        {
            if (!BwwParser.Parse($"& 4_4 {name} D_4 !t").Diagnostics.Any(d => d.Message.Contains("unknown token", StringComparison.Ordinal)))
                problems.Add($"notExpanded {name} is read without a warning");
        }

        var json = new JsonObject
        {
            { "format", "bww-tokens" },
            { "version", 1 },
            { "description", "Machine-readable token tables for the BWW (Bagpipe Music Writer) file format. See SPEC.md." },
            { "license", "CC-BY-4.0" },
            { "headerLines", HeaderLines },
            { "textTags", TextTags.Select(t => (object?)new JsonObject { { "tag", t.Tag }, { "meaning", t.Meaning }, { "drawn", t.Drawn } }).ToList() },
            { "pitches", Pitches.Select(p => (object?)new JsonObject { { "token", p.Token }, { "lower", p.Lower }, { "name", p.Name }, { "letter", p.Letter } }).ToList() },
            { "durations", new[] { 1, 2, 4, 8, 16, 32 } },
            { "beamMarks", new[] { "", "r", "l" } },
            { "patterns", Patterns.Select(p => (object?)new JsonObject { { "id", p.Id }, { "regex", p.Regex }, { "meaning", p.Meaning }, { "context", p.Context }, { "examples", p.Examples } }).ToList() },
            { "groups", groups },
            { "embellishments", embellishments },
            { "notExpanded", NotExpanded },
        };
        return (json, embellishments.Count, tokenCount);
    }
}
