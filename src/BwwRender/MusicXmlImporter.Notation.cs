using System.Xml.Linq;

namespace BwwRender;

public static partial class MusicXmlImporter
{
    private static readonly int[] Durations = [1, 2, 4, 8, 16, 32];

    private static int NoteValue(string type) => type switch
    {
        "whole" => 1,
        "half" => 2,
        "quarter" => 4,
        "eighth" => 8,
        "16th" => 16,
        "32nd" => 32,
        _ => 0,
    };

    private static decimal DotFactor(int dots) => dots switch
    {
        1 => 1.5m,
        2 => 1.75m,
        > 2 => 1.875m,
        _ => 1,
    };

    private static (int Value, int Dots) ClosestNoteValue(decimal quarters)
    {
        if (quarters <= 0) return (4, 0);
        var value = 4;
        var dots = 0;
        var best = decimal.MaxValue;
        foreach (var candidate in Durations)
        {
            for (var count = 0; count <= 2; count++)
            {
                var distance = Math.Abs(4m / candidate * DotFactor(count) - quarters);
                if (distance >= best) continue;
                (best, value, dots) = (distance, candidate, count);
            }
        }
        return (value, dots);
    }

    private sealed partial class PartConverter
    {
        private string? ReadPitch(XElement? element, Bar bar)
        {
            var step = Value(element, "step").ToUpperInvariant();
            var octave = Integer(Value(element, "octave"), -1);
            if (octave is < 0 or > 9) return null;

            var (pitch, expected) = step switch
            {
                "G" when octave <= 4 => ("LG", 4),
                "G" => ("HG", 5),
                "A" when octave <= 4 => ("LA", 4),
                "A" => ("HA", 5),
                "B" => ("B", 4),
                "C" or "D" or "E" or "F" => (step, 5),
                _ => ("", -1),
            };
            if (expected < 0) return null;
            if (octave != expected) Warn(bar, $"Mapped out-of-range {step}{Num(octave)} to {pitch}.");
            return pitch;
        }

        private static string FirstBeam(XElement note)
        {
            var beam = Children(note, "beam").FirstOrDefault(b => Attribute(b, "number") is "" or "1");
            return beam?.Value.Trim() switch { "begin" or "continue" => "r", "end" => "l", _ => "" };
        }

        private static void ApplyBeams(Bar bar)
        {
            if (bar.Events.OfType<Note>().Any(n => n.Beam.Length > 0)) return;
            var meter = bar.ActiveMeter;
            var pulse = 4m / meter.Unit * (meter.Unit >= 8 && meter.Count > 3 && meter.Count % 3 == 0 ? 3 : 1);
            var group = new List<Note>();
            decimal position = 0;
            long bucket = -1;
            void Flush()
            {
                if (group.Count > 1)
                {
                    foreach (var note in group) note.Beam = "r";
                    group[^1].Beam = "l";
                }
                group.Clear();
            }
            foreach (var item in bar.Events)
            {
                if (item is Rest rest)
                {
                    Flush();
                    position += 4m / rest.Value;
                }
                else if (item is Note note)
                {
                    var start = (long)decimal.Floor((position + 0.000001m) / pulse);
                    if (start != bucket || note.Value < 8) Flush();
                    bucket = start;
                    if (note.Value >= 8) group.Add(note);
                    position += 4m / note.Value * DotFactor(note.Dots) * (note.Tuplet?.Scale ?? 1);
                }
            }
            Flush();
        }

        private void MarkTiesAndSlurs(Note[] notes)
        {
            var linkedToNext = new bool[notes.Length];
            var index = 0;
            var previous = -1;
            foreach (var item in _bars.SelectMany(b => b.Events))
            {
                if (item is Rest) previous = -1;
                if (item is not Note note) continue;
                if (note.IncomingTie)
                {
                    if (previous >= 0 && notes[previous].OutgoingTie && notes[previous].Pitch == note.Pitch
                        && note.Graces.Length == 0)
                        linkedToNext[previous] = true;
                    else
                        Warn(note.Bar, "Skipped an unmatched tie stop.");
                }
                previous = index++;
            }

            // BWW represents each uninterrupted tie chain by one start and one stop.
            var occupied = new bool[notes.Length];
            for (var i = 0; i < notes.Length; i++)
            {
                if (notes[i].OutgoingTie && !linkedToNext[i]) Warn(notes[i].Bar, "Dropped an unclosed tie start.");
                if (!linkedToNext[i]) continue;
                var end = i + 1;
                while (linkedToNext[end]) end++;
                notes[i].OpenLink = true;
                notes[end].CloseLink = true;
                Array.Fill(occupied, true, i, end - i + 1);
                i = end - 1;
            }

            var open = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var end = 0; end < notes.Length; end++)
            {
                var note = notes[end];
                foreach (var number in note.SlurEnds)
                {
                    if (!open.Remove(number, out var start) || start == end)
                    {
                        Warn(note.Bar, "Skipped an unmatched slur stop.");
                        continue;
                    }
                    var interval = notes.AsSpan(start, end - start + 1);
                    if (occupied.AsSpan(start, interval.Length).Contains(true)
                        || AllSameSound(interval))
                    {
                        Warn(note.Bar, "Skipped an overlapping or same-pitch slur that BWW cannot distinguish from a tie.");
                        continue;
                    }
                    notes[start].OpenLink = true;
                    note.CloseLink = true;
                    Array.Fill(occupied, true, start, interval.Length);
                }
                foreach (var number in note.SlurStarts) open[number] = end;
            }
            foreach (var start in open.Values) Warn(notes[start].Bar, "Dropped an unclosed slur start.");
        }

        private static bool AllSameSound(ReadOnlySpan<Note> notes)
        {
            foreach (var note in notes[1..])
                if (note.Pitch != notes[0].Pitch || note.Graces.Length != 0) return false;
            return true;
        }

        private void WriteEvents(List<string> tokens, IEnumerable<Event> events, bool allowPiobaireachd)
        {
            Tuplet? open = null;
            void CloseTuplet()
            {
                if (open is null) return;
                tokens.Add("^" + open.Mark + "e");
                open = null;
            }
            foreach (var item in events)
            {
                switch (item)
                {
                    case Direction direction:
                        tokens.Add(direction.Token);
                        break;
                    case Rest rest:
                        CloseTuplet();
                        tokens.Add("REST_" + Num(rest.Value));
                        break;
                    case Note note:
                        if (note.Tuplet != open || note.NewTuplet)
                        {
                            CloseTuplet();
                            open = note.Tuplet;
                            if (open is not null) tokens.Add("^" + open.Mark + "s");
                        }
                        if (note.OpenLink) tokens.Add("^ts");
                        if (note.Accidental is not null) tokens.Add(note.Accidental);
                        tokens.AddRange(EncodeGraces(note, allowPiobaireachd));
                        tokens.Add(note.Pitch + (note.Value >= 8 ? note.Beam : "") + "_" + Num(note.Value));
                        if (note.Dots > 0) tokens.Add(new string('\'', note.Dots) + note.Pitch.ToLowerInvariant());
                        if (note.Fermata) tokens.Add("fermat" + note.Pitch.ToLowerInvariant());
                        if (note.CloseLink) tokens.Add("^te");
                        if (note.EndTuplet) CloseTuplet();
                        break;
                }
            }
            CloseTuplet();
        }
    }

    private sealed record GraceGroup(string Token, IReadOnlyList<string> Pitches);
    private static readonly ILookup<string, GraceGroup> LightGraces = GraceGroups(allowPiobaireachd: false);
    private static readonly ILookup<string, GraceGroup> AllGraces = GraceGroups(allowPiobaireachd: true);

    private static ILookup<string, GraceGroup> GraceGroups(bool allowPiobaireachd)
    {
        // The last four families are the piobaireachd movements, cadences and echo beats.
        var names = allowPiobaireachd ? Embellishments.Families : Embellishments.Families.Take(Embellishments.Families.Count - 4);
        return names.SelectMany(f => f)
            .Select(name => Embellishments.TryGet(name, out var pitches) ? new GraceGroup(name, pitches) : null)
            .OfType<GraceGroup>().Where(group => group.Pitches.Count > 0)
            .OrderByDescending(group => group.Pitches.Count).ToLookup(group => group.Pitches[0], StringComparer.Ordinal);
    }

    private sealed partial class PartConverter
    {
        private IEnumerable<string> EncodeGraces(Note note, bool allowPiobaireachd)
        {
            var graces = note.Graces;
            var table = allowPiobaireachd ? AllGraces : LightGraces;
            for (var start = 0; start < graces.Length;)
            {
                var grace = graces[start];
                if (grace.Code is { } code)
                {
                    // Celtic Pipes 4 writes the original token on each grace in a group.
                    if (Embellishments.TryGet(code, out var pitches) && pitches.Count > 0
                        && Matches(pitches, graces, start, code))
                    {
                        yield return code;
                        start += pitches.Count;
                        continue;
                    }
                    Warn(note.Bar, $"BWW ornament '{code}' did not match the written graces. Used the pitches to infer a token.");
                }

                var match = table[grace.Pitch].FirstOrDefault(group => Matches(group.Pitches, graces, start, grace.Code));
                if (match is null) throw new InvalidDataException($"No BWW grace note exists for {grace.Pitch}.");
                yield return match.Token;
                start += match.Pitches.Count;
            }
        }

        private static bool Matches(IReadOnlyList<string> pattern, GraceNote[] notes, int start, string? code)
        {
            if (pattern.Count > notes.Length - start) return false;
            for (var offset = 0; offset < pattern.Count; offset++)
            {
                var grace = notes[start + offset];
                if (pattern[offset] != grace.Pitch || grace.Code is not null && grace.Code != code) return false;
            }
            return true;
        }
    }
}
