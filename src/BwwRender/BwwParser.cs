using System.Text.RegularExpressions;

namespace BwwRender;

/// <summary>
/// Reads Bagpipe Music Writer (.bww) text into a <see cref="BwwTune"/>. Anything it does not understand becomes a
/// <see cref="BwwDiagnostic"/>; nothing is dropped silently.
/// </summary>
public static partial class BwwParser
{
    private static readonly string[] SkippedHeaderPrefixes =
    [
        "Bagpipe ", "MIDINoteMappings", "FrequencyMappings", "InstrumentMappings", "GracenoteDurations",
        "FontSizes", "TuneFormat",
    ];

    [GeneratedRegex("""^(LG|LA|[B-F]|HG|HA)([lr]?)_(1|2|4|8|16|32)$""")]
    private static partial Regex NoteToken();

    [GeneratedRegex("""^REST_(1|2|4|8|16|32)$""")]
    private static partial Regex RestToken();

    [GeneratedRegex("""^(?:flat|natural|sharp)(?:lg|la|[b-f]|hg|ha)$""")]
    private static partial Regex AccidentalToken();

    [GeneratedRegex("""^\^([1-9])([1-9])?([se])$""")]
    private static partial Regex TupletToken();

    // Source for the next four: limepipes-plugin-bww symbolmapper (time_lines.go, fermatas.go) and bww2tex expressions.l.
    [GeneratedRegex("""^'([1-9]\d{0,2})$""")]
    private static partial Regex EndingToken();

    /// <summary>
    /// The text over an ending, as BMW prints it (BMW-printed sheets, and WebPiper): <c>'1</c> "1.",
    /// <c>'23</c> "2 of 3", <c>'224</c> "2 of 2 &amp; 4" (G4).
    /// </summary>
    internal static string EndingLabel(string digits) => digits switch
    {
        { Length: 1 } => digits + ".",
        "224" => "2 of 2 & 4",
        { Length: 2 } => $"{digits[0]} of {digits[1]}",
        _ => digits[0] + ".",
    };

    [GeneratedRegex("""^fermat(lg|la|b|c|d|e|f|hg|ha)$""")]
    private static partial Regex FermataToken();

    [GeneratedRegex("""^\^3(lg|la|b|c|d|e|f|hg|ha)$""")]
    private static partial Regex OldTripletToken();

    // A quoted text item, with the attribute list that usually follows it. Either may wrap onto the next line.
    // (The opening bracket of the attribute list is missing in a few files.)
    [GeneratedRegex(@"""[^""\r\n]{0,600}""(?:[ \t]*,[ \t]*\(?[^)""\r\n]{0,300}\))?|^[ \t]*(?:MIDINoteMappings|FrequencyMappings|InstrumentMappings|GracenoteDurations|FontSizes|TuneFormat),\s*\([^)]{0,300}\)|^[ \t]*(?:New[ \t]+)?Roman,[0-9,]+\)", RegexOptions.Multiline)]
    private static partial Regex QuotedText();

    [GeneratedRegex("""^(\d{1,2})_(1|2|4|8|16|32)$""")]
    private static partial Regex TimeSignatureToken();

    [GeneratedRegex("""^('{1,2})(lg|la|b|c|d|e|f|hg|ha)$""")]
    private static partial Regex DotToken();

    [GeneratedRegex("""^"([^"]*)",\(?(\w)""")]
    private static partial Regex HeaderTextLine();

    [GeneratedRegex(@"\S+")]
    private static partial Regex Word();

    public static BwwParseResult Parse(string text)
    {
        var state = new ParserState();
        var lineNo = 0;
        // DOS files end with a Ctrl+Z mark; it is not music.
        text = text.TrimStart('﻿').Replace('\u001a', ' ');
        text = BlankQuotedText(text, state);
        foreach (var rawLine in text.Split('\n'))
        {
            lineNo++;
            var raw = rawLine.TrimEnd('\r');
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (SkippedHeaderPrefixes.Any(p => line.StartsWith(p, StringComparison.Ordinal)))
            {
                continue;
            }

            if (line.StartsWith("TuneTempo", StringComparison.Ordinal))
            {
                state.ReadTempo(line, lineNo);
                continue;
            }

            foreach (Match word in Word().Matches(raw))
            {
                state.ReadToken(word.Value, lineNo, word.Index + 1);
            }
        }

        return state.Finish();
    }

    /// <summary>
    /// Reads the title, type, composer and footer from quoted text that starts a line, then blanks every quoted item
    /// (and its attribute list) with spaces, so positions stay the same and wrapped text never reaches the tokenizer.
    /// </summary>
    private static string BlankQuotedText(string text, ParserState state)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (!lines[i].TrimStart().StartsWith('"'))
            {
                continue;
            }

            // A text line starts with a quote. It may wrap onto up to three more lines (never onto a staff line).
            var chunk = lines[i];
            var last = i;
            while (!IsBalanced(chunk) && last + 1 < lines.Length && last - i < 3 && !lines[last + 1].TrimStart().StartsWith('&'))
            {
                last++;
                chunk += "\n" + lines[last];
            }

            if (!IsBalanced(chunk))
            {
                (chunk, last) = (lines[i], i); // stray quote: skip just this line
            }

            state.ReadHeaderText(chunk.Trim(), i + 1);
            for (var j = i; j <= last; j++)
            {
                lines[j] = Blank(lines[j]);
            }

            i = last;
        }

        // Quoted text in the middle of a line, and header lists that wrap.
        return QuotedText().Replace(string.Join('\n', lines), m => Blank(m.Value));
    }

    private static string Blank(string s) =>
        string.Create(s.Length, s, (span, src) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = src[i] is '\n' or '\r' ? src[i] : ' ';
            }
        });

    // Balanced: the quotes pair up and an attribute list opened after the last quote is closed.
    private static bool IsBalanced(string chunk)
    {
        var quotes = chunk.Count(c => c == '"');
        if (quotes % 2 == 1)
        {
            return false;
        }

        var tail = chunk[(chunk.LastIndexOf('"') + 1)..];
        return !tail.Contains('(') || tail.Contains(')');
    }

    private sealed class ParserState
    {
        private readonly BwwTune _tune = new();
        private readonly List<BwwDiagnostic> _diagnostics = [];
        private readonly HashSet<string> _keys = [];
        private BwwMeasure _current = new() { Number = 1 };
        private List<string> _pendingGraces = [];
        private List<string> _pendingNames = [];
        private bool _pendingTieStart;
        private bool _oldTieNext;
        private bool _openTie;
        private int _tieMarkStart; // index in _allNotes of the note a ^ts mark started on
        private readonly List<BwwNote> _allNotes = [];
        private bool _tupletNext;
        private bool _inTuplet;
        private int _tupletVisibleNotes = 3;
        private int _tupletPlayedNotes = 2;
        private List<int> _pendingRests = [];
        private int? _ending;
        private string? _endingLabel;
        private bool _endingClose;
        private string? _bracket;
        private bool _bracketClose;
        private BwwNote? _last;
        private string? _pendingAccidental;
        private readonly List<(int Line, string Text)> _inlineTexts = [];
        private int _inlineNext;
        private bool _gotKey;
        private int _noteCount;

        public void ReadHeaderText(string line, int lineNo)
        {
            var m = HeaderTextLine().Match(line);
            if (!m.Success)
            {
                return;
            }

            var value = m.Groups[1].Value;
            var bad = XmlText.IndexOfInvalid(value);
            if (bad >= 0)
            {
                Diagnose(lineNo, line.IndexOf('"') + 2 + bad,
                    $"The text on this line has a character that can't be used (code {(int)value[bad]:X4}). Remove it, and check the file is a .bww tune.");
                value = XmlText.Clean(value);
            }

            switch (m.Groups[2].Value)
            {
                case "T": _tune.Title = value; break;
                case "Y": _tune.TuneType = value; break;
                case "M": _tune.Composer = value; break;
                case "F": _tune.Footer = value; break;
                case "I": _inlineTexts.Add((lineNo, value)); break; // placed on the bar that follows (see ReadToken)
            }
        }

        public void ReadToken(string w, int line, int col)
        {
            while (_inlineNext < _inlineTexts.Count && _inlineTexts[_inlineNext].Line < line)
            {
                _current.Directions.Add(new BwwDirection("text", _current.Notes.Count, _inlineTexts[_inlineNext++].Text));
            }

            if (w.StartsWith("I!''", StringComparison.Ordinal) && w.Length > 4)
            {
                ReadToken("I!''", line, col);
                ReadToken(w[4..], line, col + 4);
                return;
            }

            var tuplet = TupletToken().Match(w);
            if (tuplet.Success && TryTupletRatio(tuplet, out var visible, out var played))
            {
                if (tuplet.Groups[3].Value == "s")
                {
                    _tupletNext = true;
                    _tupletVisibleNotes = visible;
                    _tupletPlayedNotes = played;
                }
                else
                {
                    if (_last is not null)
                    {
                        _last.TupletEnd = true;
                    }

                    _inTuplet = false;
                }

                return;
            }

            Match m;
            switch (w)
            {
                case "&":
                    if (_tune.Measures.Count > 0 && _current.Notes.Count == 0)
                    {
                        _tune.Measures[^1].SystemBreakAfter = true;
                    }

                    if (_keys.Count > 0)
                    {
                        _gotKey = true;
                    }

                    return;
                case "sharpf" or "sharpc":
                    if (!_gotKey)
                    {
                        _keys.Add(w);
                    }

                    return;
                case "I!''" or "I!":
                    Close(RightBar.Single, false);
                    _current.LeftBar = LeftBar.RepeatStart;
                    return;
                case "''!I": Close(RightBar.RepeatEnd, false); return;
                case "!I": Close(RightBar.End, false); return;
                case "!": Close(RightBar.Single, false); return;
                case "!t": Close(RightBar.Single, true); return;
                case "!!t": Close(RightBar.Double, true); return;
                case "!!": Close(RightBar.Double, false); return;
                case "C" or "c":
                    AddMeter(new BwwMeter(4, 4), "common"); // common time (bww2tex expressions.l, limepipes time_signatures.go)
                    return;
                case "C_":
                    AddMeter(new BwwMeter(2, 2), "cut"); // cut time
                    return;
                case "fine" or "dacapoalfine" or "dalsegno" or "dacapoalcoda" or "segno" or "coda" or "codasection":
                    // Text marks: drawn, but playback does not follow them.
                    _current.Directions.Add(new BwwDirection(w, _current.Notes.Count));
                    return;
                case "'si" or "'do" or "'bis" or "'intro":
                    // Singling, doubling, bis and introduction brackets: time lines like the endings (BMW's symbol map,
                    // limepipes time_lines.go, WebPiper; G4). They run to _' (bis_' for bis) and don't change playback.
                    // Written after a note, like an ending, the bracket starts with the next bar.
                    _bracket = w[1..];
                    _bracketClose = false;
                    if (_current.Notes.Count == 0)
                    {
                        _current.Bracket = _bracket;
                    }

                    return;
                case "naturalc" or "naturalf" or "cnat":
                    // Accidentals are drawn on the next note. Letters and playback ignore them.
                    _pendingAccidental = "n";
                    return;
                case "''!It":
                    Close(RightBar.RepeatEnd, true);
                    return;
                case "!It":
                    Close(RightBar.End, true);
                    return;
                case "_'":
                    // Closes the open ending, or else the open bracket, at the end of this bar.
                    if (_ending is null && _bracket is not null)
                    {
                        _bracketClose = true;
                    }
                    else
                    {
                        _endingClose = true;
                    }

                    return;
                case "space":
                    // Layout-only spacer in Bagpipe Music Writer: no note, no bar effect.
                    return;
                case "bis_'":
                    // Ends a bis bracket (BMW: "end of a bis time line"). The catalog also writes it inside endings
                    // (11 files), where it changes nothing: a later _' closes the ending.
                    if (_bracket == "bis")
                    {
                        _bracketClose = true;
                    }

                    return;
                case "^ts":
                    _pendingTieStart = true;
                    return;
            }

            if (w is "wrst" or "hrst")
            {
                // This catalog uses "hrst" for a half rest, equivalent to REST_2.
                _pendingRests.Add(w == "wrst" ? 1 : 2);
                return;
            }

            if ((m = EndingToken().Match(w)).Success)
            {
                // '1 first time, '2 second time; '22 .. '28 are "second of n" and '224 is second and fourth (limepipes
                // time_lines.go). The first digit is the time, so the bar belongs to ending 1 or 2 for playback.
                var digits = m.Groups[1].Value;
                _ending = digits[0] - '0';
                _endingLabel = EndingLabel(digits);
                if (_current.Notes.Count == 0)
                {
                    _current.Ending = _ending;
                    _current.EndingLabel = _endingLabel;
                }

                return;
            }

            if (RestToken().IsMatch(w))
            {
                _pendingRests.Add(int.Parse(w[5..]));
                return;
            }

            if (AccidentalToken().IsMatch(w))
            {
                // Drawn on the next note; letters and playback ignore accidentals.
                _pendingAccidental = w[0] switch { 'f' => "f", 'n' => "n", _ => "s" };
                return;
            }

            if (FermataToken().IsMatch(w))
            {
                // Display only: the note keeps its pitch and length.
                if (_last is not null)
                {
                    _last.Fermata = true;
                }

                return;
            }

            if (OldTripletToken().IsMatch(w))
            {
                // Old style (bww2tex): ^3hg closes a triplet of the three notes before it.
                var notes = _current.Notes;
                if (notes.Count >= 3 && !notes[^3..].Any(n => n.InTuplet))
                {
                    foreach (var n in notes[^3..])
                    {
                        n.InTuplet = true;
                        n.TupletVisibleNotes = 3;
                        n.TupletPlayedNotes = 2;
                    }

                    notes[^3].TupletStart = true;
                    notes[^1].TupletEnd = true;
                }
                else
                {
                    Diagnose(line, col, $"triplet mark {w} needs three notes before it in the bar");
                }

                return;
            }

            if ((m = TimeSignatureToken().Match(w)).Success)
            {
                AddMeter(new BwwMeter(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)));
                return;
            }

            if ((m = NoteToken().Match(w)).Success)
            {
                AddNote(m, line, col);
                return;
            }

            if ((m = DotToken().Match(w)).Success)
            {
                // The dot is drawn at its own height, which is often not the note's (a dotted F can carry 'e), so
                // it belongs to the note before it whatever its pitch (limepipes dots.go does the same).
                if (_last is null)
                {
                    Diagnose(line, col, $"dot {w} has no note before it");
                }
                else
                {
                    _last.Dots = m.Groups[1].Length;
                }

                return;
            }

            if (w.StartsWith("^t", StringComparison.Ordinal))
            {
                // ^te closes a new-style tie; any other ^tX is an old-style tie written after the first note.
                if (w == "^te" && _openTie && _last is not null)
                {
                    CloseTieMark();
                    _openTie = false;
                }
                else if (_last is not null)
                {
                    _last.TieStart = true;
                    _oldTieNext = true;
                }
                else
                {
                    Diagnose(line, col, $"tie {w} has no note before it");
                }

                return;
            }

            if (Embellishments.Abbreviations.TryGetValue(w, out var letter))
            {
                // A piobaireachd abbreviation belongs to the note before it, which can be in the bar before (G6).
                var owner = _current.Notes.Count > 0 ? _current : _tune.Measures.LastOrDefault(x => x.Notes.Count > 0);
                if (owner is null)
                {
                    Diagnose(line, col, $"abbreviation {w} has no note before it");
                }
                else
                {
                    owner.Directions.Add(new BwwDirection("abbrev", owner.Notes.Count - 1, letter));
                }

                return;
            }

            if (Embellishments.TryGet(w, out var graces))
            {
                _pendingGraces = [.. _pendingGraces, .. graces];
                _pendingNames.Add(w);
                return;
            }

            if (w.Length > 1 && w[0] == '!' && Embellishments.TryGet(w[1..], out _))
            {
                // A barline typed without a space before the embellishment of the next note ("!gg").
                ReadToken("!", line, col);
                ReadToken(w[1..], line, col + 1);
                return;
            }

            Diagnose(line, col, $"unknown token '{w}'");
        }

        public BwwParseResult Finish()
        {
            for (; _inlineNext < _inlineTexts.Count; _inlineNext++)
            {
                _current.Directions.Add(new BwwDirection("text", _current.Notes.Count, _inlineTexts[_inlineNext].Text));
            }

            if (_current.Notes.Count == 0 && _pendingRests.Count == 0 && _current.Directions.Count > 0 && _tune.Measures.Count > 0)
            {
                // Marks after the last bar (for example a fine after the end barline) belong to the end of that bar.
                var last = _tune.Measures[^1];
                last.Directions.AddRange(_current.Directions.Select(d => d with { NoteIndex = last.Notes.Count }));
                _current.Directions.Clear();
            }

            Close(RightBar.End, false);
            if (_inTuplet)
            {
                Diagnose(_last?.Line ?? 1, _last?.Column ?? 1, "tuplet is never closed");
            }

            if (_pendingGraces.Count > 0)
            {
                Diagnose(_last?.Line ?? 1, _last?.Column ?? 1, "gracenotes at the end of the tune have no note to attach to");
            }

            _tune.KeySharps = _keys.Count;
            return new BwwParseResult(_tune, _diagnostics);
        }

        private void AddNote(Match m, int line, int col)
        {
            _noteCount++;
            var note = new BwwNote
            {
                Id = $"n{_noteCount}",
                Pitch = m.Groups[1].Value,
                Beam = m.Groups[2].Value switch { "r" => BeamMark.Right, "l" => BeamMark.Left, _ => BeamMark.None },
                Duration = int.Parse(m.Groups[3].Value),
                Graces = _pendingGraces,
                EmbellishmentNames = _pendingNames,
                RestsBefore = _pendingRests,
                Line = line,
                Column = col,
                Accidental = _pendingAccidental,
            };
            _pendingAccidental = null;
            _pendingGraces = [];
            _pendingNames = [];
            _pendingRests = [];

            if (_oldTieNext)
            {
                // An old-style ^tX joins the note before to this one: a tie on the same pitch without a gracenote,
                // otherwise a slur (a gracenote sounds the note again).
                var before = _allNotes[^1];
                if (before.Pitch == note.Pitch && note.Graces.Count == 0)
                {
                    note.TieEnd = true;
                }
                else
                {
                    before.TieStart = false;
                    before.SlurTo = note.Id;
                }

                _oldTieNext = false;
            }

            if (_pendingTieStart)
            {
                note.TieStart = true;
                _pendingTieStart = false;
                _openTie = true;
                _tieMarkStart = _allNotes.Count;
            }

            _allNotes.Add(note);

            if (_tupletNext)
            {
                note.TupletStart = true;
                _tupletNext = false;
                _inTuplet = true;
            }

            note.InTuplet = _inTuplet;
            if (_inTuplet)
            {
                note.TupletVisibleNotes = _tupletVisibleNotes;
                note.TupletPlayedNotes = _tupletPlayedNotes;
            }

            _current.Notes.Add(note);
            _last = note;
        }

        // ^ts … ^te: BWW writes ties and slurs the same way. Over one repeated pitch with no gracenotes after the first
        // note, every note is tied to the next (a chain). Otherwise it is a slur from the first note to the last, and
        // every note is played (on the pipes a gracenote sounds the note again).
        private void CloseTieMark()
        {
            var span = _allNotes[_tieMarkStart..];
            if (span.Count < 2)
            {
                // A mark around one note ("^ts C_2 'c ^te ! C_2") joins it to the next note, as an old-style tie does.
                _oldTieNext = true;
                return;
            }

            if (span.All(n => n.Pitch == span[0].Pitch) && span.Skip(1).All(n => n.Graces.Count == 0))
            {
                for (var i = 0; i < span.Count; i++)
                {
                    span[i].TieStart |= i < span.Count - 1;
                    span[i].TieEnd |= i > 0;
                }

                return;
            }

            span[0].TieStart = false;
            span[0].SlurTo = span[^1].Id;
        }

        private static bool TryTupletRatio(Match match, out int visible, out int played)
        {
            visible = int.Parse(match.Groups[1].Value);
            played = match.Groups[2].Success
                ? int.Parse(match.Groups[2].Value)
                : visible switch { 2 => 3, 3 => 2, _ => 0 };
            return played > 0;
        }

        private void Close(RightBar right, bool systemBreak)
        {
            if (_current.Notes.Count == 0 && _pendingRests.Count == 0)
            {
                if (_tune.Measures.Count > 0)
                {
                    // A barline right after a closed bar (for example "! ''!I") belongs to that bar: it can only
                    // make the right barline stronger, never weaker.
                    var previous = _tune.Measures[^1];
                    if (right != RightBar.Single && (previous.RightBar == RightBar.Single || right == RightBar.RepeatEnd))
                    {
                        previous.RightBar = right;
                    }

                    if (systemBreak)
                    {
                        previous.SystemBreakAfter = true;
                    }
                }

                return;
            }

            _current.TrailingRests.AddRange(_pendingRests);
            _pendingRests = [];
            _current.RightBar = right;
            _current.SystemBreakAfter = systemBreak;
            if (_endingClose)
            {
                _ending = null;
                _endingLabel = null;
                _endingClose = false;
            }

            if (_bracketClose)
            {
                _bracket = null;
                _bracketClose = false;
            }

            _tune.Measures.Add(_current);
            _current = new BwwMeasure { Number = _tune.Measures.Count + 1, Ending = _ending, EndingLabel = _endingLabel, Bracket = _bracket };
        }

        public void ReadTempo(string line, int lineNo)
        {
            const string prefix = "TuneTempo,";
            var value = line.StartsWith(prefix, StringComparison.Ordinal) ? line[prefix.Length..].Trim() : "";
            if (int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0)
            {
                _tune.Tempo = n;
            }
            else
            {
                Diagnose(lineNo, 1, $"TuneTempo must be a positive whole number, found \"{value}\".");
            }
        }

        private void Diagnose(int line, int col, string message) => _diagnostics.Add(new BwwDiagnostic(line, col, message));

        private void AddMeter(BwwMeter meter, string? symbol = null)
        {
            if (_current.Meter is null)
            {
                _current.Meter = meter;
                _current.MeterSymbol = symbol;
            }

            if (!_tune.MeterList.Contains(meter))
            {
                _tune.MeterList.Add(meter);
            }
        }
    }
}
