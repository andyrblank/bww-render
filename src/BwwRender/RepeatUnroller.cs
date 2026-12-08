using System.Globalization;

namespace BwwRender;

/// <summary>Writes a tune's repeats out, so its bars appear once each in the order they are played.</summary>
public static class RepeatUnroller
{
    /// <summary>
    /// A copy of <paramref name="tune"/> with its bars in playing order (see <see cref="Timeline"/>): no repeat marks and no
    /// endings. Every note is a new copy whose id is the written id plus its pass, <c>n12x1</c>, <c>n12x2</c>, so the k-th
    /// time the timeline plays <c>n12</c> is the note <c>n12x{k}</c>. The written tune is not changed.
    /// </summary>
    public static BwwTune Unroll(BwwTune tune)
    {
        ArgumentNullException.ThrowIfNull(tune);
        var result = new BwwTune
        {
            Title = tune.Title, TuneType = tune.TuneType, Composer = tune.Composer, Footer = tune.Footer,
            KeySharps = tune.KeySharps, Tempo = tune.Tempo,
        };
        result.MeterList.AddRange(tune.MeterList);

        var inForce = new BwwMeter[tune.Measures.Count];
        var meter = tune.Meter;
        for (var i = 0; i < tune.Measures.Count; i++) inForce[i] = meter = tune.Measures[i].Meter ?? meter;

        var passes = new Dictionary<string, int>(StringComparer.Ordinal);
        var written = new List<(BwwNote Copy, string WrittenId)>();
        var order = Timeline.PlayingOrder(tune.Measures);
        BwwMeter? previous = null;
        foreach (var index in order)
        {
            var source = tune.Measures[index];
            var copy = new BwwMeasure
            {
                Number = result.Measures.Count + 1,
                Meter = source.Meter ?? (previous is { } before && before != inForce[index] ? inForce[index] : null),
                MeterSymbol = source.Meter is null ? null : source.MeterSymbol,
                RightBar = source.RightBar == RightBar.RepeatEnd ? RightBar.Double : source.RightBar,
                SystemBreakAfter = source.SystemBreakAfter,
                Bracket = source.Bracket,
            };
            copy.Directions.AddRange(source.Directions);
            copy.TrailingRests.AddRange(source.TrailingRests);
            foreach (var note in source.Notes)
            {
                var pass = passes[note.Id] = passes.GetValueOrDefault(note.Id) + 1;
                var clone = Copy(note, note.Id + "x" + pass.ToString(CultureInfo.InvariantCulture));
                copy.Notes.Add(clone);
                written.Add((clone, note.Id));
            }

            result.Measures.Add(copy);
            previous = inForce[index];
        }

        if (result.Measures.Count > 0 && result.Measures[^1].RightBar is RightBar.Single or RightBar.Double)
            result.Measures[^1].RightBar = RightBar.End;

        // A slur ends on the first copy of its written end note that is played after it.
        for (var i = 0; i < written.Count; i++)
        {
            var note = written[i].Copy;
            if (note.SlurTo is not { } target) continue;
            note.SlurTo = null;
            for (var j = i + 1; j < written.Count; j++)
            {
                if (written[j].WrittenId != target) continue;
                note.SlurTo = written[j].Copy.Id;
                break;
            }
        }

        return result;
    }

    private static BwwNote Copy(BwwNote note, string id) => new()
    {
        Id = id,
        Pitch = note.Pitch,
        Duration = note.Duration,
        Beam = note.Beam,
        Dots = note.Dots,
        Accidental = note.Accidental,
        Fermata = note.Fermata,
        SlurTo = note.SlurTo,
        Graces = note.Graces,
        EmbellishmentNames = note.EmbellishmentNames,
        RestsBefore = note.RestsBefore,
        TieStart = note.TieStart,
        TieEnd = note.TieEnd,
        TupletStart = note.TupletStart,
        TupletEnd = note.TupletEnd,
        InTuplet = note.InTuplet,
        TupletVisibleNotes = note.TupletVisibleNotes,
        TupletPlayedNotes = note.TupletPlayedNotes,
        Line = note.Line,
        Column = note.Column,
    };
}
