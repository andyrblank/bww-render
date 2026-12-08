using System.Text.Json.Serialization;

namespace BwwRender;

/// <summary>
/// One note in playing order. Property names are short on purpose: this is serialised to timeline.json.
/// <c>B</c> is the start and <c>D</c> the length in quarter-note beats. When a note is tied to the next one,
/// its <c>D</c> already includes the tied note, and the tied note has <c>Tie</c> set so a player highlights it
/// but does not sound it again. <c>M</c> is the bar number the note is played in (older files lack it).
/// </summary>
public sealed record TimelineEvent(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("p")] string P,
    [property: JsonPropertyName("b")] double B,
    [property: JsonPropertyName("d")] double D,
    [property: JsonPropertyName("g")] IReadOnlyList<string> G,
    [property: JsonPropertyName("tie")] bool Tie,
    [property: JsonPropertyName("m")] int M);

/// <summary>Events in playing order, the total length in beats and the bar numbers played, in order.</summary>
public sealed record TimelineResult(IReadOnlyList<TimelineEvent> Events, double TotalBeats, IReadOnlyList<int> Bars);

public static class Timeline
{
    /// <summary>
    /// Expands repeats and endings: a repeat plays its section twice, with first- and second-ending bars played
    /// on their respective passes. A repeat end with no repeat start goes back to the beginning.
    /// </summary>
    public static TimelineResult Build(BwwTune tune)
    {
        var order = PlayingOrder(tune.Measures);
        var events = new List<TimelineEvent>();
        var beat = 0.0;
        var openTie = -1; // index in events of the first note of a running tie chain
        foreach (var index in order)
        {
            var bar = tune.Measures[index].Number;
            foreach (var note in tune.Measures[index].Notes)
            {
                beat += note.RestBeatsBefore;
                var length = note.Beats;
                if (note.TieEnd && openTie >= 0)
                {
                    var head = events[openTie];
                    events[openTie] = head with { D = Math.Round(head.D + length, 4) };
                }

                events.Add(new TimelineEvent(note.Id, note.Pitch, Math.Round(beat, 4), length, note.Graces, note.TieEnd, bar));
                if (note.TieStart && !note.TieEnd)
                {
                    openTie = events.Count - 1;
                }
                else if (!note.TieStart)
                {
                    openTie = -1;
                }

                beat += length;
            }

            beat += tune.Measures[index].TrailingRests.Sum(d => 4.0 / d);
        }

        return new TimelineResult(events, beat, order.Select(i => tune.Measures[i].Number).ToList());
    }

    /// <summary>The indexes of <paramref name="ms"/> in the order they are played.</summary>
    internal static List<int> PlayingOrder(IReadOnlyList<BwwMeasure> ms)
    {
        var order = new List<int>();
        var repeatStart = 0;
        var done = new HashSet<int>();
        var secondTime = false;
        var jumped = false;
        var i = 0;
        while (i < ms.Count)
        {
            var m = ms[i];
            if (m.LeftBar == LeftBar.RepeatStart)
            {
                repeatStart = i;
                if (!jumped)
                {
                    secondTime = false;
                }
            }

            jumped = false;
            if (secondTime && m.Ending == 1)
            {
                i++;
                continue;
            }

            order.Add(i);
            if (m.RightBar == RightBar.RepeatEnd && done.Add(i))
            {
                // Some scores put the repeat sign at the end of the second ending. Use the sign to
                // jump back on the first pass, but leave that ending's bars for the second pass.
                if (!secondTime && m.Ending == 2)
                {
                    while (order.Count > 0 && order[^1] >= repeatStart && ms[order[^1]].Ending == 2)
                    {
                        order.RemoveAt(order.Count - 1);
                    }
                }

                i = repeatStart;
                secondTime = true;
                jumped = true;
                continue;
            }

            i++;
        }

        return order;
    }
}
