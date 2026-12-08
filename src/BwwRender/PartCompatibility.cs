using System.Globalization;

namespace BwwRender;

/// <summary>What alignment needs to know about one music source: its length in quarter-note beats and its meters (<c>"6/8,2/4"</c>).</summary>
public sealed record AlignmentSource(double TotalBeats, string Meters);

/// <summary>Whether two parts line up, and when they do not, a reason in plain words.</summary>
public sealed record AlignmentResult(bool Aligned, string? Reason);

/// <summary>Two parts line up when they have the same number of sources and each pair has the same length and meters.</summary>
public static class PartAlignment
{
    private const double Tolerance = 0.001;

    /// <summary>Compares <paramref name="other"/> with <paramref name="part"/>; the reason speaks about the other part.</summary>
    public static AlignmentResult Compare(string partName, IReadOnlyList<AlignmentSource> part, string otherName, IReadOnlyList<AlignmentSource> other)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(other);

        if (part.Count == 0 && other.Count == 0) return new(false, $"{otherName} and {partName} have no tunes");
        if (part.Count != other.Count)
            return new(false, $"{otherName} has {Tunes(other.Count)}, {partName} has {part.Count}");

        for (var i = 0; i < part.Count; i++)
        {
            var mine = Normalise(part[i].Meters);
            var theirs = Normalise(other[i].Meters);
            if (mine != theirs)
                return new(false, $"{otherName} is in {Show(theirs)} in tune {i + 1}, {partName} in {Show(mine)}");
        }

        for (var i = 0; i < part.Count; i++)
        {
            var diff = other[i].TotalBeats - part[i].TotalBeats;
            if (Math.Abs(diff) <= Tolerance) continue;
            var direction = diff < 0 ? "shorter" : "longer";
            var size = Math.Abs(diff);
            var perBar = BeatsPerBar(Normalise(part[i].Meters));
            if (perBar is { } bar && Math.Abs(size / bar - Math.Round(size / bar)) < 0.01 && Math.Round(size / bar) >= 1)
            {
                var bars = (int)Math.Round(size / bar);
                return new(false, $"{otherName} is {bars} {(bars == 1 ? "bar" : "bars")} {direction} in tune {i + 1}");
            }

            var beats = Math.Round(size, 2).ToString("0.##", CultureInfo.InvariantCulture);
            return new(false, $"{otherName} is {beats} {(beats == "1" ? "beat" : "beats")} {direction} in tune {i + 1}");
        }

        return new(true, null);
    }

    private static string Tunes(int count) => count == 1 ? "1 tune" : $"{count} tunes";

    private static string Normalise(string? meters) =>
        string.Join(",", (meters ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static string Show(string meters) => meters.Length == 0 ? "no time signature" : meters.Replace(",", ", ", StringComparison.Ordinal);

    private static double? BeatsPerBar(string meters)
    {
        var first = meters.Split(',')[0].Split('/');
        if (first.Length != 2
            || !int.TryParse(first[0], NumberStyles.None, CultureInfo.InvariantCulture, out var top)
            || !int.TryParse(first[1], NumberStyles.None, CultureInfo.InvariantCulture, out var bottom)
            || top <= 0 || bottom <= 0)
        {
            return null;
        }

        return 4.0 * top / bottom;
    }
}

/// <summary>One written bar's timing and repeat structure.</summary>
public sealed record PartBarShape(string Meter, double Beats, bool RepeatStart, bool RepeatEnd, int? Ending);

/// <summary>The playing length and written layout of one BWW source. <paramref name="Played"/> is the written bar numbers
/// (1-based) in playing order; null means the bars are played once each, as written.</summary>
public sealed record PartShape(double TotalBeats, string Meters, IReadOnlyList<PartBarShape> Bars, IReadOnlyList<int>? Played = null)
{
    public static PartShape FromTune(BwwTune tune)
    {
        ArgumentNullException.ThrowIfNull(tune);
        var meter = tune.Meter;
        var bars = new List<PartBarShape>(tune.Measures.Count);
        foreach (var measure in tune.Measures)
        {
            meter = measure.Meter ?? meter;
            bars.Add(new PartBarShape(
                (measure.Meter ?? meter).ToString(),
                measure.Beats,
                measure.LeftBar == LeftBar.RepeatStart,
                measure.RightBar == RightBar.RepeatEnd,
                measure.Ending));
        }

        var metersText = string.Join(",", tune.Meters.Select(m => m.ToString()));
        var timeline = Timeline.Build(tune);
        return new PartShape(timeline.TotalBeats, metersText, bars, timeline.Bars);
    }

    public AlignmentSource Alignment => new(TotalBeats, Meters);

    /// <summary>The written bar numbers in playing order.</summary>
    public IReadOnlyList<int> PlayingOrder => Played ?? Enumerable.Range(1, Bars.Count).ToArray();
}

/// <summary>
/// Whether two parts play together and stack on one score. <paramref name="Unrolled"/> is true when they stack only with
/// every part's repeats written out (their written bars differ, but the bars line up one for one as played).
/// </summary>
public sealed record PartCompatibilityResult(bool PlaysTogether, bool Stacks, string? Reason, bool Unrolled = false);

/// <summary>Checks play-along alignment and whether the bars can share a stacked score.</summary>
public static class PartCompatibility
{
    private const double Tolerance = 0.001;

    public static PartCompatibilityResult Check(string referenceName, BwwTune reference, string candidateName, BwwTune candidate) =>
        Check(referenceName, [PartShape.FromTune(reference)], candidateName, [PartShape.FromTune(candidate)]);

    /// <summary>
    /// Parts stack as written when each pair of sources has the same bars (meter and length) played in the same order;
    /// the repeat marks themselves may differ, so a repeat start that nothing repeats back to does not matter. Otherwise
    /// they stack unrolled when the bars as played line up one for one.
    /// </summary>
    public static PartCompatibilityResult Check(
        string referenceName, IReadOnlyList<PartShape> reference,
        string candidateName, IReadOnlyList<PartShape> candidate)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(candidate);

        var alignment = PartAlignment.Compare(
            referenceName, reference.Select(s => s.Alignment).ToArray(),
            candidateName, candidate.Select(s => s.Alignment).ToArray());
        if (!alignment.Aligned) return new(false, false, alignment.Reason);

        var unrolled = false;
        for (var tuneIndex = 0; tuneIndex < reference.Count; tuneIndex++)
        {
            var written = WrittenDifference(referenceName, reference[tuneIndex], candidateName, candidate[tuneIndex], tuneIndex + 1);
            if (written is null) continue;
            if (!SameBarsAsPlayed(reference[tuneIndex], candidate[tuneIndex])) return new(true, false, written);
            unrolled = true;
        }

        return new(true, true, null, unrolled);
    }

    /// <summary>Why the two sources cannot share their written bars, or null when they can.</summary>
    private static string? WrittenDifference(string referenceName, PartShape mine, string candidateName, PartShape theirs, int tune)
    {
        if (mine.Bars.Count != theirs.Bars.Count)
        {
            if (WritesRepeatOut(mine, theirs)) return $"{candidateName} writes the repeat out in tune {tune}";
            if (WritesRepeatOut(theirs, mine)) return $"{referenceName} writes the repeat out in tune {tune}";
            return $"{candidateName} has {theirs.Bars.Count} bars in tune {tune}, {referenceName} has {mine.Bars.Count}";
        }

        if (mine.Bars.Count == 0) return null;

        if (Math.Abs(mine.Bars[0].Beats - theirs.Bars[0].Beats) > Tolerance
            && (IsPickup(mine.Bars[0]) || IsPickup(theirs.Bars[0])))
        {
            return $"{candidateName} has a different pickup in tune {tune}";
        }

        for (var barIndex = 0; barIndex < mine.Bars.Count; barIndex++)
        {
            var refBar = mine.Bars[barIndex];
            var candidateBar = theirs.Bars[barIndex];
            if (refBar.Meter != candidateBar.Meter)
                return $"Bar {barIndex + 1} is {candidateBar.Meter} in {candidateName} and {refBar.Meter} in {referenceName}";
            if (Math.Abs(refBar.Beats - candidateBar.Beats) > Tolerance)
                return $"Bar {barIndex + 1} has different lengths in {candidateName} and {referenceName} in tune {tune}";
        }

        return mine.PlayingOrder.SequenceEqual(theirs.PlayingOrder)
            ? null
            : $"{candidateName} and {referenceName} repeat different bars in tune {tune}";
    }

    /// <summary>True when the bars as played have the same meters and lengths, one for one.</summary>
    private static bool SameBarsAsPlayed(PartShape mine, PartShape theirs)
    {
        var a = mine.PlayingOrder;
        var b = theirs.PlayingOrder;
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (a[i] < 1 || a[i] > mine.Bars.Count || b[i] < 1 || b[i] > theirs.Bars.Count) return false;
            var x = mine.Bars[a[i] - 1];
            var y = theirs.Bars[b[i] - 1];
            if (x.Meter != y.Meter || Math.Abs(x.Beats - y.Beats) > Tolerance) return false;
        }

        return true;
    }

    private static bool WritesRepeatOut(PartShape repeated, PartShape written)
    {
        var hasRepeat = repeated.Bars.Any(b => b.RepeatStart || b.RepeatEnd || b.Ending is not null);
        var writtenHasRepeat = written.Bars.Any(b => b.RepeatStart || b.RepeatEnd || b.Ending is not null);
        return hasRepeat && !writtenHasRepeat && written.Bars.Count > repeated.Bars.Count;
    }

    private static bool IsPickup(PartBarShape bar)
    {
        var values = bar.Meter.Split('/');
        if (values.Length != 2
            || !int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out var top)
            || !int.TryParse(values[1], NumberStyles.None, CultureInfo.InvariantCulture, out var bottom)
            || top <= 0 || bottom <= 0)
        {
            return false;
        }

        return bar.Beats < 4.0 * top / bottom - Tolerance;
    }
}
