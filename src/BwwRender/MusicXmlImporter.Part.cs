using System.Text;
using System.Xml.Linq;

namespace BwwRender;

public static partial class MusicXmlImporter
{
    private sealed partial class PartConverter(Part part, Metadata metadata, MusicXmlImportOptions options,
        IReadOnlyList<string> inputWarnings, bool multiPart)
    {
        private readonly List<string> _warnings = [.. inputWarnings];
        private readonly List<Bar> _bars = [];
        private BwwMeter _meter = new(4, 4);
        private decimal _divisions = 1;
        private int _keySharps = 2;
        private int? _tempo;
        private bool _warnedOtherVoice;
        private readonly (string Voice, string Staff) _voice = PrimaryVoice(part);
        private bool _startRepeat, _breakBefore;
        private string? _startEnding, _startMeter;
        private readonly bool _celticPipes4 = IsCelticPipes4(part);

        public MusicXmlImportedPart Convert()
        {
            if (part.Measures.Count == 0 || part.Measures.Count > BwwLimitOptions.Default.MaxBars)
                throw new InvalidDataException($"Part '{part.Name}' has no bars or exceeds the BWW bar limit.");
            foreach (var measure in part.Measures)
                if (ReadBar(measure) is { } bar) _bars.Add(bar);

            var notesByBar = _bars.Select(b => b.Events.OfType<Note>().ToArray()).ToArray();
            var notes = notesByBar.SelectMany(n => n).ToArray();
            if (notes.Length == 0 || notes.Length > BwwLimitOptions.Default.MaxNotes)
                throw new InvalidDataException($"Part '{part.Name}' has no pipe melody notes or exceeds the BWW note limit.");
            MarkTiesAndSlurs(notes);
            var bww = Write();
            if (BwwLimits.CheckText(bww) is { } sizeProblem)
                throw new InvalidDataException($"Part '{part.Name}': {sizeProblem.Message}");
            var parsed = BwwParser.Parse(bww);
            if (parsed.Diagnostics.FirstOrDefault() is { } problem)
                throw new InvalidDataException($"Part '{part.Name}' produced invalid BWW on line {problem.Line}: {problem.Message}");
            if (parsed.Tune.Notes.Count() != notes.Length || parsed.Tune.Measures.Count != _bars.Count)
                throw new InvalidDataException($"Part '{part.Name}' could not be represented as a single pipe melody.");
            return new(part.Id, part.Name, bww, _warnings.ToArray(), BarCheck.Run(parsed.Tune));
        }

        private static (string Voice, string Staff) PrimaryVoice(Part part)
        {
            var first = part.Measures.SelectMany(m => Children(m.Body, "note"))
                .FirstOrDefault(n => Element(n, "chord") is null && Element(n, "grace") is null
                    && (Element(n, "pitch") is not null || Element(n, "rest") is not null));
            return (Voice(first), Staff(first));
        }

        private static string Voice(XElement? note) => Value(note, "voice") is { Length: > 0 } voice ? voice : "1";
        private static string Staff(XElement? note) => Value(note, "staff") is { Length: > 0 } staff ? staff : "1";

        private Bar? ReadBar(Measure measure)
        {
            var bar = new Bar(measure with { BreakBefore = measure.BreakBefore || _breakBefore })
                { RepeatStart = _startRepeat, Ending = _startEnding, Meter = _startMeter };
            _breakBefore = false;
            _startRepeat = false;
            _startEnding = null;
            _startMeter = null;
            var graces = new List<GraceNote>();
            var backedUp = false;
            var countedEvents = 0;
            var firstGraceIndex = 0;
            var positions = _celticPipes4 ? new List<XmlNotePosition>() : null;
            foreach (var child in measure.Body.Elements().Where(e => e.Name.Namespace == measure.Body.Name.Namespace))
            {
                switch (child.Name.LocalName)
                {
                    case "attributes":
                        ReadAttributes(child, bar);
                        break;
                    case "barline":
                        ReadBarline(child, bar);
                        break;
                    case "direction":
                        if (!backedUp) ReadDirection(child, bar);
                        break;
                    case "sound":
                        if (!backedUp) ReadSound(child, bar);
                        break;
                    case "backup":
                        backedUp = true;
                        break;
                    case "forward" when !backedUp && (Value(child, "voice").Length == 0 || Voice(child) == _voice.Voice)
                        && (Value(child, "staff").Length == 0 || Staff(child) == _voice.Staff):
                        AddRest(bar, Duration(child), graces);
                        break;
                    case "note":
                        if (++countedEvents > BwwLimitOptions.Default.MaxNotes)
                            throw new InvalidDataException($"Measure {measure.Number} of part '{part.Name}' exceeds the BWW note limit.");
                        if (Voice(child) != _voice.Voice || Staff(child) != _voice.Staff)
                        {
                            if (!_warnedOtherVoice)
                            {
                                Warn(bar, $"Only voice {_voice.Voice} on staff {_voice.Staff} can be imported as a pipe melody.");
                                _warnedOtherVoice = true;
                            }
                            break;
                        }
                        if (Element(child, "chord") is not null)
                        {
                            Warn(bar, "Skipped a chord note because a BWW part is monophonic.");
                            break;
                        }
                        var isGrace = Element(child, "grace") is not null;
                        if (isGrace && graces.Count == 0) firstGraceIndex = countedEvents;
                        var firstNote = graces.Count == 0 ? countedEvents : firstGraceIndex;
                        var eventStart = bar.Events.Count;
                        ReadNote(child, bar, graces);
                        if (!isGrace && eventStart < bar.Events.Count)
                            positions?.Add(new XmlNotePosition(firstNote, countedEvents, eventStart, bar.Events.Count));
                        break;
                }
            }
            if (graces.Count > 0) Warn(bar, "Dropped trailing grace notes without a melody note.");
            if (!bar.Events.Any(e => e is Note or Rest))
            {
                if (metadata.IsCelticPipes && bar.Events.Count == 0
                    && (IsEmptyCelticLayoutBar(bar) || bar.Meter is null && bar.Right == "!"
                        && !bar.RepeatStart && bar.Ending is null && !bar.CloseEnding))
                {
                    // Celtic Pipes uses empty measures for layout. Explicit rests and timed forwards still sound.
                    CarryLayoutBarControls(bar);
                    return null;
                }
                Warn(bar, "An empty measure was represented by a full-bar rest.");
                AddRest(bar, (decimal)_meter.BeatsPerBar, graces: []);
            }
            bar.ActiveMeter = _meter;
            ApplyBeams(bar);
            if (positions is not null) RestoreCelticEndings(bar, positions);
            return bar;
        }

        private void ReadAttributes(XElement attributes, Bar bar)
        {
            var divisions = Decimal(Value(attributes, "divisions"));
            if (divisions is >= 0.001m and <= 1_000_000_000m) _divisions = divisions;
            if (Element(attributes, "key") is { } key && Value(key, "fifths") is { Length: > 0 } fifths)
            {
                var requested = Integer(fifths);
                var sharps = Math.Clamp(requested, 0, 2);
                if (sharps != requested) Warn(bar, $"Key signature with {requested} fifths was reduced to {sharps} sharps.");
                if (_bars.Count == 0 && bar.Events.Count == 0) _keySharps = sharps;
                else if (sharps != _keySharps) Warn(bar, "Skipped a key change because BWW uses one key signature.");
            }

            if (Element(attributes, "time") is not { } time) return;
            var denominators = Children(time, "beat-type").Select(x => Integer(x.Value)).Distinct().ToArray();
            var numerator = Children(time, "beats").SelectMany(x => x.Value.Split('+'))
                .Sum(s => (long)Integer(s));
            if (numerator is < 1 or > 99 || denominators is not [1 or 2 or 4 or 8 or 16 or 32])
            {
                Warn(bar, "Skipped a time signature that BWW cannot represent.");
                return;
            }

            var symbol = Attribute(time, "symbol");
            var meter = new BwwMeter((int)numerator, denominators[0]);
            if (_bars.Count == 0 || meter != _meter || symbol is "common" or "cut")
            {
                bar.Meter = (symbol, meter) switch
                {
                    ("common", { Count: 4, Unit: 4 }) => "C",
                    ("cut", { Count: 2, Unit: 2 }) => "C_",
                    _ => Num(meter.Count) + "_" + Num(meter.Unit),
                };
            }
            _meter = meter;
        }

        private void ReadBarline(XElement element, Bar bar)
        {
            var left = Attribute(element, "location") == "left";
            var style = Value(element, "bar-style");
            if (!left)
                bar.Right = style switch
                {
                    // Celtic Pipes 4 exports BWW section endings with a light-light right barline.
                    "light-light" when _celticPipes4 => "!I",
                    "light-heavy" => "!I",
                    "light-light" or "heavy-heavy" => "!!",
                    _ => bar.Right,
                };

            switch (Attribute(Element(element, "repeat"), "direction"))
            {
                // Celtic Pipes 4 writes a bare BWW I! as a heavy-light left barline.
                case "" when _celticPipes4 && left && style == "heavy-light":
                case "forward" when left: bar.RepeatStart = true; break;
                case "forward": _startRepeat = true; break;
                case "backward" when left && _bars.Count > 0: _bars[^1].Right = "''!I"; break;
                case "backward": bar.Right = "''!I"; break;
            }

            foreach (var ending in Children(element, "ending"))
            {
                var kind = Attribute(ending, "type");
                if (kind == "start")
                {
                    var number = Attribute(ending, "number").Trim();
                    var token = number switch { "2,4" or "2, 4" => "224", _ => number };
                    if (token.Length is < 1 or > 3 || token.Any(c => c is < '1' or > '9'))
                    {
                        Warn(bar, $"Skipped ending '{number}' because it has no supported BWW marker.");
                        continue;
                    }
                    if (left || bar.Events.Count == 0) bar.Ending = token;
                    else _startEnding = token;
                }
                else if (kind is "stop" or "discontinue")
                {
                    if (left && _bars.Count > 0) _bars[^1].CloseEnding = true;
                    else bar.CloseEnding = true;
                }
            }
        }

        private void ReadDirection(XElement direction, Bar bar)
        {
            var sound = Element(direction, "sound");
            if (sound is not null) ReadSound(sound, bar);
            foreach (var type in Children(direction, "direction-type"))
            {
                if (_tempo is null && Element(type, "metronome") is { } metronome)
                {
                    var unit = NoteValue(Value(metronome, "beat-unit"));
                    var tempo = Positive(Decimal(Value(metronome, "per-minute")));
                    if (tempo is not null)
                        SetTempo(unit == 0 ? tempo.Value : tempo.Value * 4 / unit * DotFactor(Children(metronome, "beat-unit-dot").Count()));
                }

                if (Element(type, "segno") is not null) AddDirection(bar, "segno");
                if (Element(type, "coda") is not null) AddDirection(bar, "coda");
                if (Value(type, "words") is { Length: > 0 } words)
                {
                    var token = words.ToLowerInvariant() switch
                    {
                        "fine" => "fine",
                        "d.c. al fine" or "da capo al fine" => "dacapoalfine",
                        "d.c. al coda" or "da capo al coda" => "dacapoalcoda",
                        "d.s." or "dal segno" => "dalsegno",
                        "segno" => "segno",
                        "coda" => "coda",
                        _ => null,
                    };
                    if (token is not null) AddDirection(bar, token);
                }
            }
        }

        private void ReadSound(XElement sound, Bar bar)
        {
            if (Positive(Decimal(Attribute(sound, "tempo"))) is { } tempo) SetTempo(tempo);
            if (Attribute(sound, "dacapo") == "yes")
                AddDirection(bar, Attribute(sound, "tocoda").Length > 0 ? "dacapoalcoda" : "dacapoalfine");
            if (Attribute(sound, "dalsegno").Length > 0) AddDirection(bar, "dalsegno");
            if (Attribute(sound, "segno").Length > 0) AddDirection(bar, "segno");
            if (Attribute(sound, "coda").Length > 0) AddDirection(bar, "coda");
            if (Attribute(sound, "fine").Length > 0) AddDirection(bar, "fine");
        }

        private static void AddDirection(Bar bar, string token)
        {
            if (bar.Events.LastOrDefault() is not Direction { Token: var previous } || token != previous)
                bar.Events.Add(new Direction(token));
        }

        private void SetTempo(decimal tempo)
        {
            if (_tempo is null && tempo is >= 1 and <= 1000) _tempo = (int)decimal.Round(tempo, MidpointRounding.AwayFromZero);
        }

        private static decimal? Positive(decimal amount) => amount is > 0 and <= 1_000_000_000m ? amount : null;
        private decimal Duration(XElement note) => (Positive(Decimal(Value(note, "duration"))) ?? 0) / _divisions;

        private void ReadNote(XElement element, Bar bar, List<GraceNote> graces)
        {
            var rest = Element(element, "rest");
            var grace = Element(element, "grace") is not null;
            var duration = Duration(element);
            var written = NoteValue(Value(element, "type"));
            var dots = Children(element, "dot").Count();
            var ratio = ReadTuplet(Element(element, "time-modification"), bar);
            if (rest is not null)
            {
                if (grace)
                    Warn(bar, "Skipped a grace rest.");
                else
                {
                    if (duration == 0)
                        duration = Attribute(rest, "measure") == "yes" ? (decimal)_meter.BeatsPerBar
                            : written == 0 ? 0 : 4m / written * DotFactor(dots) * (ratio?.Scale ?? 1);
                    AddRest(bar, duration, graces);
                }
                return;
            }

            var pitch = ReadPitch(Element(element, "pitch"), bar);
            if (pitch is null)
            {
                Warn(bar, "Skipped an unpitched or unreadable note.");
                if (!grace && duration > 0) AddRest(bar, duration, graces);
                return;
            }
            if (grace)
            {
                var code = Children(Element(element, "notations"), "other-notation")
                    .Select(n => n.Value.Trim()).FirstOrDefault(n => n.StartsWith("bww-code:", StringComparison.Ordinal));
                graces.Add(new GraceNote(pitch, code is null ? null : code["bww-code:".Length..].Trim()));
                return;
            }

            if (dots > 2)
            {
                Warn(bar, "BWW supports at most two dots. Reduced the written value to two dots.");
                dots = 2;
            }
            if (written == 0)
            {
                var actual = duration / (ratio?.Scale ?? 1);
                (written, dots) = ClosestNoteValue(actual);
                if (actual != 4m / written * DotFactor(dots))
                    Warn(bar, $"Approximated an unsupported note duration ({Value(element, "type")}) in BWW.");
            }
            else
            {
                var undotted = 4m / written * (ratio?.Scale ?? 1);
                // Celtic Pipes 3 can write an undotted duration alongside a dotted written note.
                if (duration > 0 && Math.Abs(duration - undotted * DotFactor(dots)) > 0.001m
                    && !(metadata.IsCelticPipes && dots > 0 && Math.Abs(duration - undotted) < 0.001m))
                    Warn(bar, "A note's performed duration differs from its written value. Kept the written value.");
            }

            var ties = Children(element, "tie").Concat(Children(Element(element, "notations"), "tied")).ToArray();
            var slurs = Children(Element(element, "notations"), "slur").ToArray();
            var note = new Note(pitch, written, dots, ratio, [.. graces], bar)
            {
                IncomingTie = ties.Any(t => Attribute(t, "type") is "stop" or "continue"),
                OutgoingTie = ties.Any(t => Attribute(t, "type") is "start" or "continue"),
                SlurStarts = slurs.Where(s => Attribute(s, "type") == "start").Select(SlurNumber).ToArray(),
                SlurEnds = slurs.Where(s => Attribute(s, "type") == "stop").Select(SlurNumber).ToArray(),
                Fermata = Element(Element(element, "notations"), "fermata") is not null,
                Accidental = Accidental(element, pitch, bar),
                Beam = FirstBeam(element),
                NewTuplet = Children(Element(element, "notations"), "tuplet").Any(t => Attribute(t, "type") == "start"),
                EndTuplet = Children(Element(element, "notations"), "tuplet").Any(t => Attribute(t, "type") == "stop"),
            };
            graces.Clear();
            bar.Events.Add(note);
        }

        private static string SlurNumber(XElement slur) => Attribute(slur, "number") is { Length: > 0 } number ? number : "1";

        private Tuplet? ReadTuplet(XElement? modification, Bar bar)
        {
            if (modification is null) return null;
            var actual = Integer(Value(modification, "actual-notes"));
            var normal = Integer(Value(modification, "normal-notes"));
            if (actual is >= 1 and <= 9 && normal is >= 1 and <= 9) return new(actual, normal);
            Warn(bar, "Skipped a tuplet ratio that BWW cannot represent.");
            return null;
        }

        private string? Accidental(XElement element, string pitch, Bar bar)
        {
            var text = Value(element, "accidental");
            if (text.Length == 0) return null;
            if (text == "sharp" && pitch is "C" or "F")
            {
                if (_keySharps < (pitch == "C" ? 2 : 1))
                    Warn(bar, $"BWW can only write {pitch} sharp in the key signature.");
                return null;
            }

            if (text is "flat" or "sharp" or "natural") return text + pitch.ToLowerInvariant();
            Warn(bar, $"Skipped unsupported accidental '{text}'.");
            return null;
        }

        private void AddRest(Bar bar, decimal quarters, List<GraceNote> graces)
        {
            if (graces.Count > 0)
            {
                Warn(bar, "Dropped grace notes before a rest.");
                graces.Clear();
            }
            if (quarters is <= 0 or > 400)
            {
                Warn(bar, "Skipped a missing or unsupported rest duration.");
                return;
            }

            var ticks = (int)decimal.Round(quarters * 8, MidpointRounding.AwayFromZero);
            if (ticks / 8m != quarters) Warn(bar, "Rounded a rest to the nearest BWW 32nd note.");
            foreach (var value in Durations)
            {
                var step = 32 / value;
                while (ticks >= step)
                {
                    bar.Events.Add(new Rest(value));
                    ticks -= step;
                }
            }
        }

        private void Warn(Bar bar, string warning)
        {
            var text = $"Measure {bar.Input.Number}: {warning}";
            if (_warnings.Count < 1000 && !_warnings.Contains(text)) _warnings.Add(text);
        }

        private string Write()
        {
            var bww = new StringBuilder("Bagpipe Reader:1.0\n");
            foreach (var title in metadata.Titles) Header(bww, title, 'T');
            Header(bww, metadata.Style, 'Y');
            Header(bww, metadata.Composer, 'M');
            var footer = multiPart ? new[] { $"Part: {part.Name}" }.Concat(metadata.Footer) : metadata.Footer;
            Header(bww, string.Join(" | ", footer), 'F');
            foreach (var line in metadata.PositionedFooters) Header(bww, line.Text, 'F', line.Alignment);
            if ((_tempo ?? metadata.Tempo) is { } tempo)
                bww.Append("TuneTempo,").Append(Num(tempo)).Append('\n');

            var explicitBreaks = _bars.Skip(1).Any(b => b.Input.BreakBefore);
            bww.Append('&');
            if (_keySharps > 0) bww.Append(" sharpf");
            if (_keySharps > 1) bww.Append(" sharpc");
            if (_bars[0].Meter is null) bww.Append(" 4_4");
            bww.Append(' ');
            for (var index = 0; index < _bars.Count; index++)
            {
                var bar = _bars[index];
                if (index > 0 && (explicitBreaks ? bar.Input.BreakBefore
                    : options.BarsPerSystem > 0 && index % options.BarsPerSystem == 0))
                    bww.Append("\n& ");
                var tokens = new List<string>();
                if (bar.RepeatStart) tokens.Add("I!''");
                if (bar.Ending is { } ending) tokens.Add("'" + ending);
                if (bar.Meter is { } meter) tokens.Add(meter);
                WriteEvents(tokens, bar.Events, options.AllowPiobaireachd);
                if (bar.CloseEnding) tokens.Add("_'");
                tokens.Add(index == _bars.Count - 1 && bar.Right == "!" ? "!I" : bar.Right);
                bww.AppendJoin(' ', tokens).Append(' ');
            }
            return bww.ToString().TrimEnd() + "\n";
        }

        private sealed class Bar(Measure input)
        {
            public Measure Input { get; } = input;
            public List<Event> Events { get; } = [];
            public string? Meter { get; set; }
            public BwwMeter ActiveMeter { get; set; }
            public bool RepeatStart { get; set; }
            public string Right { get; set; } = "!";
            public string? Ending { get; set; }
            public bool CloseEnding { get; set; }
        }

        private abstract class Event;
        private sealed class Rest(int value) : Event { public int Value { get; } = value; }
        private sealed class Direction(string token) : Event { public string Token { get; } = token; }

        private sealed class Note(string pitch, int value, int dots, Tuplet? tuplet, GraceNote[] graces, Bar bar) : Event
        {
            public string Pitch { get; } = pitch;
            public int Value { get; } = value;
            public int Dots { get; } = dots;
            public Tuplet? Tuplet { get; } = tuplet;
            public GraceNote[] Graces { get; } = graces;
            public Bar Bar { get; } = bar;
            public string Beam { get; set; } = "";
            public string? Accidental { get; init; }
            public bool Fermata { get; init; }
            public bool IncomingTie { get; init; }
            public bool OutgoingTie { get; init; }
            public string[] SlurStarts { get; init; } = [];
            public string[] SlurEnds { get; init; } = [];
            public bool NewTuplet { get; init; }
            public bool EndTuplet { get; init; }
            public bool OpenLink { get; set; }
            public bool CloseLink { get; set; }
        }

        private sealed record GraceNote(string Pitch, string? Code);

        private sealed record Tuplet(int Actual, int Normal)
        {
            public decimal Scale => (decimal)Normal / Actual;
            public string Mark => Num(Actual) + Num(Normal);
        }
    }
}
