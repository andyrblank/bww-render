using System.Globalization;
using System.Text;
using System.Xml;

namespace BwwRender;

public sealed record MeiOptions
{
    /// <summary>Print the note names above the melody notes.</summary>
    public bool Letters { get; init; } = true;

    /// <summary>Write a system break wherever the .bww starts a new staff line.</summary>
    public bool EncodedBreaks { get; init; } = true;

    /// <summary>Write an meiHead with the title (and composer) so Verovio can print the page header.</summary>
    public bool Header { get; init; } = true;
}

/// <summary>One BWWM part and the stable numeric source ID used by the player.</summary>
public sealed record MeiScorePart(long SourceId, BwwmPart Part);

/// <summary>Writes a <see cref="BwwTune"/> as MEI 5 for Verovio. All text goes through XmlWriter, so it is escaped.</summary>
public static class MeiWriter
{
    public const string Blue = "#1d4ed8";
    public const string Red = "#c81e1e";

    private const string MeiNs = "http://www.music-encoding.org/ns/mei";
    private const string XmlNs = "http://www.w3.org/XML/1998/namespace";

    private static readonly Dictionary<string, (string Pname, int Oct)> Pitches = new()
    {
        ["LG"] = ("g", 4), ["LA"] = ("a", 4), ["B"] = ("b", 4), ["C"] = ("c", 5), ["D"] = ("d", 5),
        ["E"] = ("e", 5), ["F"] = ("f", 5), ["HG"] = ("g", 5), ["HA"] = ("a", 5),
    };

    public static string Write(BwwTune tune, MeiOptions? options = null)
    {
        options ??= new MeiOptions();
        using var stream = new MemoryStream();
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = true,
            OmitXmlDeclaration = false,
        };
        using (var w = XmlWriter.Create(stream, settings))
        {
            new Emitter(w, tune, options).Write();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Writes aligned BWWM parts as a score, with note IDs prefixed by <c>s{sourceId}</c>.</summary>
    /// <exception cref="ArgumentException">Parts have duplicate or invalid source IDs or incompatible written bars.</exception>
    public static string WriteScore(IReadOnlyList<MeiScorePart> parts, MeiOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count == 0 || parts.Any(p => p is null || p.Part is null || p.SourceId <= 0) ||
            parts.Select(p => p.SourceId).Distinct().Count() != parts.Count)
            throw new ArgumentException("A score needs parts with distinct positive source IDs.", nameof(parts));

        if (parts[0].Part.Parsed.Tune.Measures.Count == 0)
            throw new ArgumentException("A score needs at least one written bar.", nameof(parts));
        if (ScoreProblem(parts) is { } written)
        {
            // The written bars differ, for example one part writes out a repeat that another part repeats. When the bars
            // line up one for one as played, every part is stacked with its repeats written out.
            var unrolled = parts.Select(p => p with
            {
                Part = p.Part with { Parsed = new BwwParseResult(RepeatUnroller.Unroll(p.Part.Parsed.Tune), p.Part.Parsed.Diagnostics) },
            }).ToArray();
            if (ScoreProblem(unrolled) is not null) throw new ArgumentException(written, nameof(parts));
            parts = unrolled;
        }

        var first = parts[0].Part.Parsed.Tune;
        using var stream = new MemoryStream();
        using (var w = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            new Emitter(w, first, options ?? new MeiOptions(), parts).Write();
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Why the parts cannot share the first part's written bars, or null when they can: every part needs the same bars
    /// (meter and length) played in the same order. The first part's repeat marks are drawn, so marks that do not change
    /// what is played (a repeat start that nothing repeats back to) need not match.
    /// </summary>
    private static string? ScoreProblem(IReadOnlyList<MeiScorePart> parts)
    {
        var first = parts[0].Part.Parsed.Tune;
        var firstOrder = Timeline.PlayingOrder(first.Measures);
        foreach (var part in parts.Skip(1))
        {
            var other = part.Part.Parsed.Tune;
            if (first.Measures.Count != other.Measures.Count)
                return $"Part '{part.Part.Name}' has a different number of written bars.";
            var firstMeter = first.Meter;
            var otherMeter = other.Meter;
            for (var i = 0; i < first.Measures.Count; i++)
            {
                var a = first.Measures[i];
                var b = other.Measures[i];
                firstMeter = a.Meter ?? firstMeter;
                otherMeter = b.Meter ?? otherMeter;
                if (firstMeter != otherMeter || Math.Abs(a.Beats - b.Beats) > 1e-8)
                    return $"Part '{part.Part.Name}' differs at written bar {i + 1}.";
            }

            if (!firstOrder.SequenceEqual(Timeline.PlayingOrder(other.Measures)))
                return $"Part '{part.Part.Name}' repeats different bars.";
        }

        return null;
    }

    private sealed class Emitter(XmlWriter w, BwwTune tune, MeiOptions options, IReadOnlyList<MeiScorePart>? scoreParts = null, string idPrefix = "", int staffNumber = 1)
    {
        private BwwTune Tune => tune;
        // Open <beam>/<tuplet> elements, innermost last.
        private readonly List<string> _open = [];

        // When any note is birled, every letter goes on the second line so that all the letters of the tune stay level and the
        // small "birl" sits on the first line above its letter.
        private readonly bool _tuneHasBirls = options.Letters && tune.Notes.Any(note => global::BwwRender.Letters.For(note).Birled);
        private bool _beamCloseDeferred;

        public void Write()
        {
            w.WriteStartDocument();
            Start("mei");
            w.WriteAttributeString("meiversion", "5.0");
            if (options.Header)
            {
                WriteHead();
            }

            Start("music");
            Start("body");
            Start("mdiv");
            Start("score");
            WriteScoreDef();
            Start("section");
            WriteMeasures();
            End(); // section
            End(); // score
            End(); // mdiv
            End(); // body
            End(); // music
            End(); // mei
            w.WriteEndDocument();
        }

        private void WriteHead()
        {
            Start("meiHead");
            Start("fileDesc");
            Start("titleStmt");
            w.WriteElementString("title", MeiNs, XmlText.Clean(tune.Title));
            if (!string.IsNullOrEmpty(tune.Composer))
            {
                Start("respStmt");
                Start("persName");
                w.WriteAttributeString("role", "composer");
                w.WriteString(XmlText.Clean(tune.Composer));
                End();
                End();
            }

            End(); // titleStmt
            Start("pubStmt");
            End();
            End(); // fileDesc
            End(); // meiHead
        }

        // The meter in force while writing measures, so a later bar that writes another meter gets a change.
        private BwwMeter _meter;
        private string? _meterSymbol;

        private void WriteScoreDef()
        {
            Start("scoreDef");
            w.WriteAttributeString("mnum.visible", "false");
            if (options.Header)
            {
                WritePageHeadAndFoot();
            }

            Start("staffGrp");
            if (scoreParts is not null)
            {
                w.WriteAttributeString("symbol", "bracket");
                for (var i = 0; i < scoreParts.Count; i++)
                {
                    var part = scoreParts[i];
                    var emitter = new Emitter(w, part.Part.Parsed.Tune, options, idPrefix: Prefix(part.SourceId), staffNumber: i + 1);
                    emitter.WriteStaffDef(string.IsNullOrWhiteSpace(part.Part.Description) ? part.Part.Name : part.Part.Description);
                }
            }
            else
            {
                WriteStaffDef(null);
            }
            End(); // staffGrp
            End(); // scoreDef
        }

        private void InitMeter()
        {
            _meter = tune.Meter;
            _meterSymbol = tune.Measures.FirstOrDefault(m => m.Meter is not null) is { } first && first.Meter == tune.Meter
                ? first.MeterSymbol
                : null;
        }

        private void WriteStaffDef(string? label)
        {
            InitMeter();
            Start("staffDef");
            w.WriteAttributeString("n", staffNumber.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("lines", "5");
            if (label is not null) w.WriteAttributeString("label", XmlText.Clean(label));
            Start("clef");
            w.WriteAttributeString("shape", "G");
            w.WriteAttributeString("line", "2");
            End();
            Start("keySig");
            w.WriteAttributeString("sig", tune.KeySharps == 0 ? "0" : $"{tune.KeySharps}s");
            End();
            WriteMeterSig();
            End(); // staffDef
        }

        private void WriteMeterSig()
        {
            Start("meterSig");
            w.WriteAttributeString("count", _meter.Count.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("unit", _meter.Unit.ToString(CultureInfo.InvariantCulture));
            if (_meterSymbol is not null)
            {
                w.WriteAttributeString("sym", _meterSymbol);
            }

            End();
        }

        // A time signature written later in the tune, as the first thing in its bar's layer. (A new scoreDef at a line
        // break makes Verovio add a courtesy meter at the end of the line before, which BMW never prints.)
        private void WriteMeterChange(BwwMeasure m)
        {
            if (m.Meter is not { } meter || (meter == _meter && m.MeterSymbol == _meterSymbol))
            {
                return;
            }

            (_meter, _meterSymbol) = (meter, m.MeterSymbol);
            WriteMeterSig();
        }

        // Bagpipe Music Writer's layout: title centred, tune type on the left, composer on the right, footer at the
        // bottom right. Verovio's own header ignores the composer in respStmt, so the page header is written out.
        private void WritePageHeadAndFoot()
        {
            var parts = new List<(string Align, string Text)>();
            if (!string.IsNullOrWhiteSpace(tune.Title)) parts.Add(("center", tune.Title));
            if (!string.IsNullOrWhiteSpace(tune.TuneType)) parts.Add(("left", tune.TuneType));
            if (!string.IsNullOrWhiteSpace(tune.Composer)) parts.Add(("right", tune.Composer));
            if (parts.Count > 0)
            {
                Start("pgHead");
                foreach (var (align, text) in parts)
                {
                    Start("rend");
                    w.WriteAttributeString("halign", align);
                    w.WriteAttributeString("valign", align == "center" ? "top" : "bottom");
                    if (align == "center")
                    {
                        Start("rend");
                        w.WriteAttributeString("fontsize", "x-large");
                        w.WriteString(XmlText.Clean(text));
                        End();
                    }
                    else
                    {
                        w.WriteString(XmlText.Clean(text));
                    }

                    End();
                }

                End(); // pgHead
            }

            if (!string.IsNullOrWhiteSpace(tune.Footer))
            {
                Start("pgFoot");
                Start("rend");
                w.WriteAttributeString("halign", "right");
                w.WriteString(XmlText.Clean(tune.Footer));
                End();
                End();
            }
        }

        private void WriteMeasures()
        {
            var emitters = scoreParts?.Select((part, i) =>
                new Emitter(w, part.Part.Parsed.Tune, options, idPrefix: Prefix(part.SourceId), staffNumber: i + 1)).ToArray();
            if (emitters is not null)
                foreach (var emitter in emitters) emitter.InitMeter();
            // A bar under an ending, or else under a singling/doubling/bis/intro bracket, goes in an <ending>; Verovio draws
            // both as a labelled bracket. Where the two overlap, the ending is drawn (it decides what plays).
            string? openEnding = null;
            for (var index = 0; index < tune.Measures.Count; index++)
            {
                var m = tune.Measures[index];
                // The label is part of the key, so '23 next to '224 (both ending 2) are two brackets.
                var (n, label) = m.Ending is { } number
                    ? (number.ToString(CultureInfo.InvariantCulture), m.EndingLabel ?? number + ".")
                    : m.Bracket is { } bracket ? (bracket, BracketText[bracket]) : ((string?)null, (string?)null);
                var key = n is null ? null : n + "|" + label;
                if (key != openEnding)
                {
                    if (openEnding is not null)
                    {
                        End();
                    }

                    if (key is not null)
                    {
                        Start("ending");
                        w.WriteAttributeString("n", n);
                        w.WriteAttributeString("label", label);
                        w.WriteAttributeString("lform", "solid");
                        w.WriteAttributeString("lendsym", "angledown");
                    }

                    openEnding = key;
                }

                WriteMeasure(m, emitters, index);
                if (options.EncodedBreaks && m.SystemBreakAfter)
                {
                    Start("sb");
                    End();
                }
            }

            if (openEnding is not null)
            {
                End();
            }
        }

        private void WriteMeasure(BwwMeasure m, Emitter[]? emitters, int index)
        {
            Start("measure");
            w.WriteAttributeString("n", m.Number.ToString(CultureInfo.InvariantCulture));
            if (m.LeftBar == LeftBar.RepeatStart)
            {
                w.WriteAttributeString("left", "rptstart");
            }

            var right = m.RightBar switch
            {
                RightBar.RepeatEnd => "rptend",
                RightBar.End => "end",
                RightBar.Double => "dbl",
                _ => null,
            };
            if (right is not null)
            {
                w.WriteAttributeString("right", right);
            }

            if (emitters is null)
            {
                WriteStaff(m);
                WriteControls(m);
            }
            else
            {
                foreach (var emitter in emitters) emitter.WriteStaff(emitter.Tune.Measures[index]);
                foreach (var emitter in emitters) emitter.WriteControls(emitter.Tune.Measures[index]);
            }

            End(); // measure
        }

        private void WriteStaff(BwwMeasure m)
        {
            Start("staff");
            w.WriteAttributeString("n", staffNumber.ToString(CultureInfo.InvariantCulture));
            Start("layer");
            w.WriteAttributeString("n", "1");
            WriteMeterChange(m);
            foreach (var note in m.Notes)
            {
                WriteRests(note.RestsBefore);
                WriteNote(note);
            }

            WriteRests(m.TrailingRests);

            while (_open.Count > 0)
            {
                CloseTop();
            }

            End(); // layer
            End(); // staff
        }

        private void WriteControls(BwwMeasure m)
        {
            foreach (var n in m.Notes.Where(n => n.SlurTo is not null))
            {
                Start("slur");
                w.WriteAttributeString("startid", "#" + idPrefix + n.Id);
                w.WriteAttributeString("endid", "#" + idPrefix + n.SlurTo);
                End();
            }

            foreach (var d in m.Directions)
            {
                WriteDirection(m, d);
            }
        }

        private static readonly Dictionary<string, string> DirectionText = new(StringComparer.Ordinal)
        {
            ["fine"] = "Fine", ["dacapoalfine"] = "D.C. al Fine", ["dalsegno"] = "D.S.", ["dacapoalcoda"] = "D.C. al Coda",
        };

        // The text over a singling, doubling, bis or introduction bracket (WebPiper's labels; G4).
        private static readonly Dictionary<string, string> BracketText = new(StringComparer.Ordinal)
        {
            ["si"] = "Singling", ["do"] = "Doubling", ["bis"] = "bis", ["intro"] = "Introduction",
        };

        // Drawn as <repeatMark>, which Verovio draws as a glyph (<use>). A SMuFL <symbol> in a <dir> came out as text in
        // the Leipzig font: an empty box wherever that font isn't installed.
        private static readonly Dictionary<string, string> RepeatMark = new(StringComparer.Ordinal)
        {
            ["segno"] = "segno", ["coda"] = "coda", ["codasection"] = "coda",
        };

        // A text mark, attached to the note it stands before (or the bar's last note when it comes after it).
        private void WriteDirection(BwwMeasure m, BwwDirection d)
        {
            var mark = RepeatMark.GetValueOrDefault(d.Kind);
            Start(mark is null ? "dir" : "repeatMark");
            if (mark is not null)
            {
                w.WriteAttributeString("func", mark);
            }

            if (m.Notes.Count > 0)
            {
                w.WriteAttributeString("startid", "#" + idPrefix + m.Notes[Math.Min(d.NoteIndex, m.Notes.Count - 1)].Id);
            }
            else
            {
                w.WriteAttributeString("tstamp", "1");
                if (idPrefix.Length > 0) w.WriteAttributeString("staff", staffNumber.ToString(CultureInfo.InvariantCulture));
            }

            w.WriteAttributeString("place", d.Kind == "abbrev" ? "below" : "above");
            if (mark is not null)
            {
                End(); // repeatMark: empty, Verovio draws the sign for func
                return;
            }

            if (d.Kind == "abbrev")
            {
                // T, c or L under the note, upright and bold as WebPiper draws them (Verovio's default is italic).
                Start("rend");
                w.WriteAttributeString("fontstyle", "normal");
                w.WriteAttributeString("fontweight", "bold");
                w.WriteString(d.Text ?? "");
                End();
            }
            else if (d.Kind == "text")
            {
                Start("rend");
                w.WriteAttributeString("fontweight", "bold");
                w.WriteString(XmlText.Clean(d.Text ?? ""));
                End();
            }
            else
            {
                w.WriteString(DirectionText.GetValueOrDefault(d.Kind, d.Kind));
            }

            End(); // dir
        }

        private void WriteRests(IEnumerable<int> rests)
        {
            foreach (var dur in rests)
            {
                Start("rest");
                w.WriteAttributeString("dur", dur.ToString(CultureInfo.InvariantCulture));
                End();
            }
        }

        private void WriteNote(BwwNote n)
        {
            if (n.Graces.Count > 0)
            {
                WriteGraces(n);
            }

            if (n.TupletStart && _open.Contains("tuplet"))
            {
                CloseNamed("tuplet"); // the one before was never closed with ^3e: a new ^3s starts a new tuplet
            }

            if (n.TupletStart && !_open.Contains("tuplet"))
            {
                Start("tuplet");
                w.WriteAttributeString("num", n.TupletVisibleNotes.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("numbase", n.TupletPlayedNotes.ToString(CultureInfo.InvariantCulture));
                _open.Add("tuplet");
            }

            if (n.Beam == BeamMark.Right && !_open.Contains("beam") && n.Duration >= 8)
            {
                Start("beam");
                _open.Add("beam");
            }

            var (pname, oct) = Pitches[n.Pitch];
            Start("note");
            w.WriteAttributeString("id", XmlNs, idPrefix + n.Id);
            w.WriteAttributeString("pname", pname);
            w.WriteAttributeString("oct", oct.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("dur", n.Duration.ToString(CultureInfo.InvariantCulture));
            if (n.Dots > 0)
            {
                w.WriteAttributeString("dots", n.Dots.ToString(CultureInfo.InvariantCulture));
            }

            if (n.TieStart && n.TieEnd)
            {
                w.WriteAttributeString("tie", "m");
            }
            else if (n.TieStart)
            {
                w.WriteAttributeString("tie", "i");
            }
            else if (n.TieEnd)
            {
                w.WriteAttributeString("tie", "t");
            }

            w.WriteAttributeString("stem.dir", "down");
            if (n.Accidental is not null)
            {
                w.WriteAttributeString("accid", n.Accidental); // written: it replaces the key signature's default
            }
            else
            {
                w.WriteAttributeString("accid.ges", AccidGes(pname));
            }

            if (n.Fermata)
            {
                w.WriteAttributeString("fermata", "above");
            }

            if (options.Letters)
            {
                WriteLetter(global::BwwRender.Letters.For(n));
            }

            End(); // note

            if (n.Beam == BeamMark.Left && _open.Contains("beam"))
            {
                CloseNamed("beam");
            }

            if (n.TupletEnd && _open.Contains("tuplet"))
            {
                CloseNamed("tuplet");
            }

            if (_beamCloseDeferred && !_open.Contains("tuplet"))
            {
                CloseNamed("beam");
            }
        }

        private void WriteGraces(BwwNote n)
        {
            Start("graceGrp");
            w.WriteAttributeString("grace", "acc");
            w.WriteAttributeString("attach", "pre");
            var beamed = n.Graces.Count > 1;
            if (beamed)
            {
                Start("beam");
            }

            for (var i = 0; i < n.Graces.Count; i++)
            {
                var (pname, oct) = Pitches[n.Graces[i]];
                Start("note");
                w.WriteAttributeString("id", XmlNs, $"{idPrefix}{n.Id}g{i}");
                w.WriteAttributeString("pname", pname);
                w.WriteAttributeString("oct", oct.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("dur", "32");
                w.WriteAttributeString("grace", "acc");
                w.WriteAttributeString("stem.dir", "up");
                w.WriteAttributeString("accid.ges", AccidGes(pname));
                End();
            }

            if (beamed)
            {
                End();
            }

            End();
        }

        private void WriteLetter(Letter letter)
        {
            if (letter.Birled)
            {
                WriteVerse("1", Blue, "birl", small: true);
            }

            WriteVerse(_tuneHasBirls ? "2" : "1", letter.IsDEmbellishment ? Red : Blue, letter.Label, bold: letter.IsDEmbellishment);
        }

        private void WriteVerse(string n, string color, string text, bool bold = false, bool small = false)
        {
            Start("verse");
            w.WriteAttributeString("n", n);
            w.WriteAttributeString("place", "above");
            Start("syl");
            Start("rend");
            w.WriteAttributeString("color", color);
            if (bold)
            {
                w.WriteAttributeString("fontweight", "bold");
            }

            if (small)
            {
                w.WriteAttributeString("fontsize", "small");
            }

            w.WriteString(text);
            End();
            End();
            End();
        }

        private string AccidGes(string pname)
        {
            var sharps = "fcgdaeb"[..Math.Min(tune.KeySharps, 7)];
            return sharps.Contains(pname, StringComparison.Ordinal) ? "s" : "n";
        }

        // Closes a beam or tuplet. If another element was opened inside it, a beam waits until that one closes,
        // and a tuplet closes what is inside it first. This keeps the XML properly nested.
        private void CloseNamed(string name)
        {
            var at = _open.LastIndexOf(name);
            if (name == "beam" && at < _open.Count - 1)
            {
                _beamCloseDeferred = true;
                return;
            }

            while (_open.Count - 1 >= at)
            {
                CloseTop();
            }
        }

        private void CloseTop()
        {
            End();
            _open.RemoveAt(_open.Count - 1);
            if (!_open.Contains("beam"))
            {
                _beamCloseDeferred = false;
            }
        }

        private void Start(string name) => w.WriteStartElement(name, MeiNs);

        private void End() => w.WriteEndElement();
    }

    private static string Prefix(long sourceId) => "s" + sourceId.ToString(CultureInfo.InvariantCulture);
}
