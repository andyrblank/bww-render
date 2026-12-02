using System.Globalization;
using System.Text;
using System.Xml;

namespace BwwRender;

public sealed record MusicXmlOptions
{
    /// <summary>The work and movement title. Null takes the title of the first source.</summary>
    public string? Title { get; init; }

    /// <summary>The composer. Null takes the composer of the first source.</summary>
    public string? Composer { get; init; }

    /// <summary>Write <c>&lt;print new-system="yes"/&gt;</c> wherever the .bww starts a new staff line.</summary>
    public bool EncodedBreaks { get; init; } = true;
}

/// <summary>One part of a score: a name and the sources that are written one after another in it.</summary>
public sealed record MusicXmlPart(string Name, IReadOnlyList<BwwTune> Sources);

/// <summary>
/// Writes parsed tunes as MusicXML 4.0 <c>score-partwise</c>. Melody notes keep the BWW pitches (Low G = G4 ... High A = A5),
/// the key signature the tune declares and its beaming, meters, repeats and endings. Gracenotes are written as
/// <c>&lt;grace/&gt;</c> notes, expanded the way <see cref="Timeline"/> does (<see cref="BwwNote.Graces"/>), stems up and
/// beamed together. Letters are a rendering, not music, and are not written. All text goes through XmlWriter, so it is escaped.
/// </summary>
public static class MusicXmlWriter
{
    private static readonly Dictionary<string, (string Step, int Octave)> Pitches = new()
    {
        ["LG"] = ("G", 4), ["LA"] = ("A", 4), ["B"] = ("B", 4), ["C"] = ("C", 5), ["D"] = ("D", 5),
        ["E"] = ("E", 5), ["F"] = ("F", 5), ["HG"] = ("G", 5), ["HA"] = ("A", 5),
    };

    private static readonly Dictionary<int, string> NoteTypes = new()
    {
        [1] = "whole", [2] = "half", [4] = "quarter", [8] = "eighth", [16] = "16th", [32] = "32nd",
    };

    /// <summary>One tune as a MusicXML document with a single part.</summary>
    public static string Write(BwwTune tune, MusicXmlOptions? options = null) => Write([tune], options);

    /// <summary>Several sources of one part, one after another in a single part, with a double bar between them.</summary>
    public static string Write(IReadOnlyList<BwwTune> sources, MusicXmlOptions? options = null) =>
        WriteScore([new MusicXmlPart("Bagpipes", sources)], options);

    /// <summary>
    /// A score with one <c>score-part</c> for each part. Parts may have different lengths; nothing is aligned.
    /// The title and composer come from the first source of the first part unless the options give them.
    /// </summary>
    public static string WriteScore(IReadOnlyList<MusicXmlPart> parts, MusicXmlOptions? options = null)
    {
        options ??= new MusicXmlOptions();
        using var stream = new MemoryStream();
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true };
        using (var w = XmlWriter.Create(stream, settings))
        {
            WriteDocument(w, parts, options);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteDocument(XmlWriter w, IReadOnlyList<MusicXmlPart> parts, MusicXmlOptions options)
    {
        var first = parts.SelectMany(p => p.Sources).FirstOrDefault();
        var title = options.Title ?? first?.Title ?? "";
        var composer = options.Composer ?? first?.Composer ?? "";
        var tuneType = first?.TuneType ?? "";

        w.WriteStartDocument();
        w.WriteStartElement("score-partwise");
        w.WriteAttributeString("version", "4.0");
        if (!string.IsNullOrWhiteSpace(title))
        {
            w.WriteStartElement("work");
            w.WriteElementString("work-title", XmlText.Clean(title));
            w.WriteEndElement();
            w.WriteElementString("movement-title", XmlText.Clean(title));
        }

        w.WriteStartElement("identification");
        if (!string.IsNullOrWhiteSpace(composer))
        {
            w.WriteStartElement("creator");
            w.WriteAttributeString("type", "composer");
            w.WriteString(XmlText.Clean(composer));
            w.WriteEndElement();
        }

        w.WriteStartElement("encoding");
        w.WriteElementString("software", "bww-render");
        w.WriteEndElement();
        if (!string.IsNullOrWhiteSpace(tuneType))
        {
            w.WriteStartElement("miscellaneous");
            w.WriteStartElement("miscellaneous-field");
            w.WriteAttributeString("name", "tune-type");
            w.WriteString(XmlText.Clean(tuneType));
            w.WriteEndElement();
            w.WriteEndElement();
        }

        w.WriteEndElement(); // identification

        w.WriteStartElement("part-list");
        for (var i = 0; i < parts.Count; i++)
        {
            var id = PartId(i);
            w.WriteStartElement("score-part");
            w.WriteAttributeString("id", id);
            w.WriteElementString("part-name", XmlText.Clean(string.IsNullOrWhiteSpace(parts[i].Name) ? "Bagpipes" : parts[i].Name));
            w.WriteStartElement("score-instrument");
            w.WriteAttributeString("id", id + "-I1");
            w.WriteElementString("instrument-name", "Bagpipe");
            w.WriteEndElement();
            w.WriteStartElement("midi-instrument");
            w.WriteAttributeString("id", id + "-I1");
            w.WriteElementString("midi-channel", Num(Math.Min(i < 9 ? i + 1 : i + 2, 16))); // channel 10 is for drums
            w.WriteElementString("midi-program", "110"); // General MIDI bagpipe
            w.WriteEndElement();
            w.WriteEndElement(); // score-part
        }

        w.WriteEndElement(); // part-list

        for (var i = 0; i < parts.Count; i++)
        {
            new PartEmitter(w, options, parts[i].Sources).Write(PartId(i));
        }

        w.WriteEndElement(); // score-partwise
        w.WriteEndDocument();
    }

    private static string PartId(int index) => "P" + Num(index + 1);

    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static long Gcd(long a, long b) => b == 0 ? a : Gcd(b, a % b);

    /// <summary>A length in quarter notes as a fraction, so that <c>divisions</c> can be chosen to hold every one.</summary>
    private readonly record struct Frac(long N, long D)
    {
        public static Frac Of(long n, long d)
        {
            var g = Gcd(Math.Abs(n), d);
            return g <= 1 ? new Frac(n, d) : new Frac(n / g, d / g);
        }

        public static Frac Note(int duration, int dots, bool inTuplet, int visible, int played)
        {
            var f = Of(4, duration);
            f = dots switch { 1 => Of(f.N * 3, f.D * 2), 2 => Of(f.N * 7, f.D * 4), _ => f };
            return inTuplet && visible > 0 ? Of(f.N * played, f.D * visible) : f;
        }

        public long Units(long divisions) => N * divisions / D;
    }

    private static Frac LengthOf(BwwNote n) => Frac.Note(n.Duration, n.Dots, n.InTuplet, n.TupletVisibleNotes, n.TupletPlayedNotes);

    private sealed class PartEmitter(XmlWriter w, MusicXmlOptions options, IReadOnlyList<BwwTune> sources)
    {
        private long _divisions = 1;
        private int? _keySharps;
        private BwwMeter? _meter;
        private string? _meterSymbol;
        private int _number;
        private bool _first = true;

        // Ids of the notes that end a slur that is open, with the slur's number.
        private readonly Dictionary<string, int> _slurs = [];

        public void Write(string partId)
        {
            _divisions = ChooseDivisions();
            w.WriteStartElement("part");
            w.WriteAttributeString("id", partId);
            for (var s = 0; s < sources.Count; s++)
            {
                WriteSource(sources[s], s == sources.Count - 1);
            }

            w.WriteEndElement();
        }

        private long ChooseDivisions()
        {
            long lcm = 1;
            void Add(Frac f) => lcm = lcm / Gcd(lcm, f.D) * f.D;
            foreach (var tune in sources)
            {
                foreach (var m in tune.Measures)
                {
                    foreach (var n in m.Notes)
                    {
                        Add(LengthOf(n));
                        foreach (var r in n.RestsBefore) Add(Frac.Of(4, r));
                    }

                    foreach (var r in m.TrailingRests) Add(Frac.Of(4, r));
                    if (m.Meter is { } meter) Add(Frac.Of(meter.Count * 4L, meter.Unit));
                }

                Add(Frac.Of(tune.Meter.Count * 4L, tune.Meter.Unit));
            }

            return lcm;
        }

        private void WriteSource(BwwTune tune, bool last)
        {
            _slurs.Clear();
            var meter = tune.Meter;
            var symbol = tune.Measures.FirstOrDefault(m => m.Meter is not null) is { } firstMeter && firstMeter.Meter == meter
                ? firstMeter.MeterSymbol
                : null;
            var sourceStart = true;
            var bracket = (string?)null;
            var ms = tune.Measures;
            for (var i = 0; i < ms.Count; i++)
            {
                var m = ms[i];
                var endingStart = m.Ending is { } e && (i == 0 || ms[i - 1].Ending != e || ms[i - 1].EndingLabel != m.EndingLabel);
                var endingStop = m.Ending is { } e2 && (i == ms.Count - 1 || ms[i + 1].Ending != e2 || ms[i + 1].EndingLabel != m.EndingLabel);
                var bracketStart = m.Ending is null && m.Bracket is not null && m.Bracket != bracket;
                bracket = m.Ending is null ? m.Bracket : null;
                var pickup = _first && i == 0 && ms.Count > 1 && m.Beats < (m.Meter ?? meter).BeatsPerBar - 1e-9;
                var doubleBar = !last && i == ms.Count - 1;
                WriteMeasure(tune, m, new MeasureContext
                {
                    SourceStart = sourceStart,
                    SourceMeter = meter,
                    SourceSymbol = symbol,
                    Pickup = pickup,
                    EndingStart = endingStart,
                    EndingStop = endingStop,
                    BracketStart = bracketStart,
                    NewSystem = options.EncodedBreaks && i > 0 && ms[i - 1].SystemBreakAfter,
                    DoubleBar = doubleBar,
                });
                sourceStart = false;
            }
        }

        private sealed class MeasureContext
        {
            public bool SourceStart;
            public BwwMeter SourceMeter;
            public string? SourceSymbol;
            public bool Pickup;
            public bool EndingStart;
            public bool EndingStop;
            public bool BracketStart;
            public bool NewSystem;
            public bool DoubleBar;
        }

        private void WriteMeasure(BwwTune tune, BwwMeasure m, MeasureContext c)
        {
            w.WriteStartElement("measure");
            w.WriteAttributeString("number", Num(c.Pickup ? 0 : ++_number));
            if (c.Pickup)
            {
                w.WriteAttributeString("implicit", "yes");
            }

            WriteLeftBarline(m, c);
            if (c.NewSystem)
            {
                w.WriteStartElement("print");
                w.WriteAttributeString("new-system", "yes");
                w.WriteEndElement();
            }

            WriteAttributes(tune, m, c);
            if (c.BracketStart)
            {
                WriteWords(BracketText.GetValueOrDefault(m.Bracket!, m.Bracket!), "above");
            }

            var beams = BeamPlan(m);
            var tuplets = TupletPlan(m);
            var wrote = false;
            for (var i = 0; i < m.Notes.Count; i++)
            {
                var n = m.Notes[i];
                WriteDirections(m, i);
                foreach (var r in n.RestsBefore)
                {
                    WriteRest(Frac.Of(4, r), r);
                    wrote = true;
                }

                WriteGraces(n);
                WriteNote(tune, n, beams.GetValueOrDefault(n), tuplets.GetValueOrDefault(n));
                wrote = true;
            }

            WriteDirections(m, m.Notes.Count);
            foreach (var r in m.TrailingRests)
            {
                WriteRest(Frac.Of(4, r), r);
                wrote = true;
            }

            if (!wrote)
            {
                var bar = c.SourceStart ? c.SourceMeter : _meter ?? c.SourceMeter;
                var length = Frac.Of(bar.Count * 4L, bar.Unit);
                w.WriteStartElement("note");
                w.WriteStartElement("rest");
                w.WriteAttributeString("measure", "yes");
                w.WriteEndElement();
                w.WriteElementString("duration", Num((int)length.Units(_divisions)));
                w.WriteElementString("voice", "1");
                w.WriteEndElement();
            }

            WriteRightBarline(m, c);
            w.WriteEndElement(); // measure
            _first = false;
        }

        private void WriteAttributes(BwwTune tune, BwwMeasure m, MeasureContext c)
        {
            BwwMeter? newMeter = null;
            string? newSymbol = null;
            if (c.SourceStart && (_meter != c.SourceMeter || _meterSymbol != c.SourceSymbol))
            {
                (newMeter, newSymbol) = (c.SourceMeter, c.SourceSymbol);
            }

            if (m.Meter is { } written && (written != (newMeter ?? _meter) || m.MeterSymbol != (newMeter is null ? _meterSymbol : newSymbol)))
            {
                (newMeter, newSymbol) = (written, m.MeterSymbol);
            }

            var newKey = _keySharps != tune.KeySharps;
            if (!_first && !newKey && newMeter is null)
            {
                return;
            }

            w.WriteStartElement("attributes");
            if (_first)
            {
                w.WriteElementString("divisions", Num((int)_divisions));
            }

            if (newKey)
            {
                w.WriteStartElement("key");
                w.WriteElementString("fifths", Num(tune.KeySharps));
                w.WriteEndElement();
                _keySharps = tune.KeySharps;
            }

            if (newMeter is { } meter)
            {
                w.WriteStartElement("time");
                if (newSymbol is not null)
                {
                    w.WriteAttributeString("symbol", newSymbol);
                }

                w.WriteElementString("beats", Num(meter.Count));
                w.WriteElementString("beat-type", Num(meter.Unit));
                w.WriteEndElement();
                (_meter, _meterSymbol) = (meter, newSymbol);
            }

            if (_first)
            {
                w.WriteStartElement("clef");
                w.WriteElementString("sign", "G");
                w.WriteElementString("line", "2");
                w.WriteEndElement();
            }

            w.WriteEndElement();
        }

        private void WriteLeftBarline(BwwMeasure m, MeasureContext c)
        {
            var repeat = m.LeftBar == LeftBar.RepeatStart;
            if (!repeat && !c.EndingStart)
            {
                return;
            }

            w.WriteStartElement("barline");
            w.WriteAttributeString("location", "left");
            if (repeat)
            {
                w.WriteElementString("bar-style", "heavy-light");
            }

            if (c.EndingStart)
            {
                w.WriteStartElement("ending");
                w.WriteAttributeString("number", Num(m.Ending!.Value));
                w.WriteAttributeString("type", "start");
                w.WriteString(XmlText.Clean(m.EndingLabel ?? Num(m.Ending.Value) + "."));
                w.WriteEndElement();
            }

            if (repeat)
            {
                w.WriteStartElement("repeat");
                w.WriteAttributeString("direction", "forward");
                w.WriteEndElement();
            }

            w.WriteEndElement();
        }

        private void WriteRightBarline(BwwMeasure m, MeasureContext c)
        {
            var right = m.RightBar;
            if (c.DoubleBar && right != RightBar.RepeatEnd)
            {
                right = RightBar.Double; // a double bar between the sources of one part
            }

            var style = right switch
            {
                RightBar.RepeatEnd or RightBar.End => "light-heavy",
                RightBar.Double => "light-light",
                _ => null,
            };
            if (style is null && !c.EndingStop)
            {
                return;
            }

            w.WriteStartElement("barline");
            w.WriteAttributeString("location", "right");
            if (style is not null)
            {
                w.WriteElementString("bar-style", style);
            }

            if (c.EndingStop)
            {
                w.WriteStartElement("ending");
                w.WriteAttributeString("number", Num(m.Ending!.Value));
                w.WriteAttributeString("type", right == RightBar.RepeatEnd ? "stop" : "discontinue");
                w.WriteEndElement();
            }

            if (right == RightBar.RepeatEnd)
            {
                w.WriteStartElement("repeat");
                w.WriteAttributeString("direction", "backward");
                w.WriteEndElement();
            }

            w.WriteEndElement();
        }

        // Text and sign marks. A mark with note index i stands before note i; the index after the last note means after it.
        private void WriteDirections(BwwMeasure m, int index)
        {
            foreach (var d in m.Directions)
            {
                var at = Math.Min(d.NoteIndex, m.Notes.Count);
                if (at != index)
                {
                    continue;
                }

                switch (d.Kind)
                {
                    case "segno":
                        WriteSign("segno");
                        break;
                    case "coda":
                    case "codasection":
                        WriteSign("coda");
                        break;
                    case "abbrev":
                        WriteWords(d.Text ?? "", "below");
                        break;
                    case "text":
                        WriteWords(d.Text ?? "", "above");
                        break;
                    default:
                        WriteWords(DirectionText.GetValueOrDefault(d.Kind) ?? BracketText.GetValueOrDefault(d.Kind, d.Kind), "above");
                        break;
                }
            }
        }

        private void WriteSign(string name)
        {
            w.WriteStartElement("direction");
            w.WriteAttributeString("placement", "above");
            w.WriteStartElement("direction-type");
            w.WriteStartElement(name);
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
        }

        private void WriteWords(string text, string placement)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            w.WriteStartElement("direction");
            w.WriteAttributeString("placement", placement);
            w.WriteStartElement("direction-type");
            w.WriteElementString("words", XmlText.Clean(text));
            w.WriteEndElement();
            w.WriteEndElement();
        }

        private static readonly Dictionary<string, string> DirectionText = new(StringComparer.Ordinal)
        {
            ["fine"] = "Fine", ["dacapoalfine"] = "D.C. al Fine", ["dalsegno"] = "D.S.", ["dacapoalcoda"] = "D.C. al Coda",
        };

        private static readonly Dictionary<string, string> BracketText = new(StringComparer.Ordinal)
        {
            ["si"] = "Singling", ["do"] = "Doubling", ["bis"] = "bis", ["intro"] = "Introduction",
        };

        private void WriteRest(Frac length, int written)
        {
            w.WriteStartElement("note");
            w.WriteStartElement("rest");
            w.WriteEndElement();
            w.WriteElementString("duration", Num((int)length.Units(_divisions)));
            w.WriteElementString("voice", "1");
            w.WriteElementString("type", NoteTypes[written]);
            w.WriteEndElement();
        }

        private static readonly string[] Levels = ["1", "2", "3"];

        private void WriteGraces(BwwNote n)
        {
            for (var i = 0; i < n.Graces.Count; i++)
            {
                var (step, octave) = Pitches[n.Graces[i]];
                w.WriteStartElement("note");
                w.WriteStartElement("grace");
                if (n.Graces.Count == 1)
                {
                    w.WriteAttributeString("slash", "yes");
                }

                w.WriteEndElement();
                WritePitch(step, octave, null);
                w.WriteElementString("voice", "1");
                w.WriteElementString("type", "32nd");
                w.WriteElementString("stem", "up");
                if (n.Graces.Count > 1)
                {
                    var state = i == 0 ? "begin" : i == n.Graces.Count - 1 ? "end" : "continue";
                    foreach (var level in Levels)
                    {
                        WriteBeam(level, state);
                    }
                }

                w.WriteEndElement();
            }
        }

        private void WriteBeam(string number, string state)
        {
            w.WriteStartElement("beam");
            w.WriteAttributeString("number", number);
            w.WriteString(state);
            w.WriteEndElement();
        }

        private void WritePitch(string step, int octave, string? accidental)
        {
            var alter = accidental switch
            {
                "s" => 1,
                "f" => -1,
                "n" => 0,
                _ => (_keySharps ?? 0) > 0 && "FCGDAEB"[..Math.Min(_keySharps ?? 0, 7)].Contains(step, StringComparison.Ordinal) ? 1 : 0,
            };
            w.WriteStartElement("pitch");
            w.WriteElementString("step", step);
            if (alter != 0)
            {
                w.WriteElementString("alter", Num(alter));
            }

            w.WriteElementString("octave", Num(octave));
            w.WriteEndElement();
        }

        private sealed record TupletMark(bool Start, bool Stop);

        private void WriteNote(BwwTune tune, BwwNote n, List<(int Level, string State)>? beams, TupletMark? tuplet)
        {
            var (step, octave) = Pitches[n.Pitch];
            w.WriteStartElement("note");
            WritePitch(step, octave, n.Accidental);
            w.WriteElementString("duration", Num((int)LengthOf(n).Units(_divisions)));
            if (n.TieEnd)
            {
                WriteTie("tie", "stop");
            }

            if (n.TieStart)
            {
                WriteTie("tie", "start");
            }

            w.WriteElementString("voice", "1");
            w.WriteElementString("type", NoteTypes[n.Duration]);
            for (var i = 0; i < n.Dots && i < 2; i++)
            {
                w.WriteStartElement("dot");
                w.WriteEndElement();
            }

            var accidental = n.Accidental switch { "s" => "sharp", "f" => "flat", "n" => "natural", _ => null };
            if (accidental is not null)
            {
                w.WriteElementString("accidental", accidental);
            }

            if (n.InTuplet)
            {
                w.WriteStartElement("time-modification");
                w.WriteElementString("actual-notes", Num(n.TupletVisibleNotes));
                w.WriteElementString("normal-notes", Num(n.TupletPlayedNotes));
                w.WriteEndElement();
            }

            w.WriteElementString("stem", "down");
            foreach (var (level, state) in beams ?? [])
            {
                WriteBeam(Num(level), state);
            }

            // Slurs: a tie mark over different pitches. The number is free from the start to the stop.
            var slurStop = _slurs.Remove(n.Id, out var stopNumber);
            var slurStart = 0;
            if (n.SlurTo is not null)
            {
                slurStart = Enumerable.Range(1, 8).FirstOrDefault(k => !_slurs.ContainsValue(k), 8);
                _slurs[n.SlurTo] = slurStart;
            }

            var hasNotations = n.TieStart || n.TieEnd || slurStop || slurStart > 0 || tuplet is not null || n.Fermata;
            if (hasNotations)
            {
                w.WriteStartElement("notations");
                if (n.TieEnd)
                {
                    WriteTie("tied", "stop");
                }

                if (n.TieStart)
                {
                    WriteTie("tied", "start");
                }

                if (slurStop)
                {
                    WriteSlur("stop", stopNumber);
                }

                if (slurStart > 0)
                {
                    WriteSlur("start", slurStart);
                }

                if (tuplet is { Stop: true })
                {
                    w.WriteStartElement("tuplet");
                    w.WriteAttributeString("type", "stop");
                    w.WriteAttributeString("number", "1");
                    w.WriteEndElement();
                }

                if (tuplet is { Start: true })
                {
                    w.WriteStartElement("tuplet");
                    w.WriteAttributeString("type", "start");
                    w.WriteAttributeString("number", "1");
                    w.WriteAttributeString("bracket", "yes");
                    w.WriteEndElement();
                }

                if (n.Fermata)
                {
                    w.WriteStartElement("fermata");
                    w.WriteAttributeString("type", "upright");
                    w.WriteEndElement();
                }

                w.WriteEndElement();
            }

            w.WriteEndElement(); // note
        }

        private void WriteTie(string name, string type)
        {
            w.WriteStartElement(name);
            w.WriteAttributeString("type", type);
            w.WriteEndElement();
        }

        private void WriteSlur(string type, int number)
        {
            w.WriteStartElement("slur");
            w.WriteAttributeString("type", type);
            w.WriteAttributeString("number", Num(number));
            w.WriteEndElement();
        }

        // Which notes start, continue and end a beam, and on which levels. Mirrors MeiWriter: an <c>r</c> note starts a beam
        // when none is open, an <c>l</c> note ends it, and a bar ends it; a note shorter than an eighth cannot be beamed.
        private static Dictionary<BwwNote, List<(int Level, string State)>> BeamPlan(BwwMeasure m)
        {
            var plan = new Dictionary<BwwNote, List<(int Level, string State)>>();
            List<BwwNote>? group = null;

            void Finish()
            {
                if (group is { Count: >= 2 })
                {
                    PlanGroup(group, plan);
                }

                group = null;
            }

            foreach (var n in m.Notes)
            {
                if (group is null)
                {
                    if (n.Beam == BeamMark.Right && n.Duration >= 8)
                    {
                        group = [n];
                    }
                }
                else if (n.Duration >= 8)
                {
                    group.Add(n);
                }
                else
                {
                    Finish();
                }

                if (n.Beam == BeamMark.Left)
                {
                    Finish();
                }
            }

            Finish();
            return plan;
        }

        private static int LevelOf(BwwNote n) => n.Duration switch { 8 => 1, 16 => 2, _ => 3 };

        private static void PlanGroup(List<BwwNote> group, Dictionary<BwwNote, List<(int Level, string State)>> plan)
        {
            foreach (var n in group)
            {
                plan[n] = [];
            }

            for (var level = 1; level <= 3; level++)
            {
                var i = 0;
                while (i < group.Count)
                {
                    if (LevelOf(group[i]) < level)
                    {
                        i++;
                        continue;
                    }

                    var j = i;
                    while (j + 1 < group.Count && LevelOf(group[j + 1]) >= level)
                    {
                        j++;
                    }

                    if (i == j)
                    {
                        plan[group[i]].Add((level, i == 0 ? "forward hook" : "backward hook"));
                    }
                    else
                    {
                        for (var k = i; k <= j; k++)
                        {
                            plan[group[k]].Add((level, k == i ? "begin" : k == j ? "end" : "continue"));
                        }
                    }

                    i = j + 1;
                }
            }
        }

        // Where a tuplet bracket starts and stops. A tuplet that was never closed ends with the bar, as in MeiWriter.
        private static Dictionary<BwwNote, TupletMark> TupletPlan(BwwMeasure m)
        {
            var marks = new Dictionary<BwwNote, (bool Start, bool Stop)>();
            BwwNote? lastInside = null;
            var open = false;
            foreach (var n in m.Notes)
            {
                if (n.TupletStart && open && lastInside is not null)
                {
                    marks[lastInside] = (marks.GetValueOrDefault(lastInside).Start, true);
                    open = false;
                }

                if (n.TupletStart)
                {
                    marks[n] = (true, marks.GetValueOrDefault(n).Stop);
                    open = true;
                }

                if (open)
                {
                    lastInside = n;
                }

                if (n.TupletEnd && open)
                {
                    marks[n] = (marks.GetValueOrDefault(n).Start, true);
                    open = false;
                }
            }

            if (open && lastInside is not null)
            {
                marks[lastInside] = (marks.GetValueOrDefault(lastInside).Start, true);
            }

            return marks.ToDictionary(kv => kv.Key, kv => new TupletMark(kv.Value.Start, kv.Value.Stop));
        }
    }
}
