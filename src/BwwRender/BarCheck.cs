using System.Globalization;

namespace BwwRender;

public sealed record BarIssue(int Bar, double Beats, double Expected)
{
    public string Message => string.Create(CultureInfo.InvariantCulture, $"bar {Bar}: {Beats:G} beats, expected {Expected:G}");
}

public static class BarCheck
{
    private const double Tolerance = 1e-6;

    /// <summary>
    /// Lists bars whose length does not match the meter. Allowed: the first bar (a pickup), a bar that ends a repeat
    /// or the tune, and a short bar straight after one of those (a pickup into the next part), or just before a
    /// repeat start. Also a bar split across a staff break: a short last bar of a staff and a short first bar of the
    /// next staff that together make one full bar (common in Bagpipe Music Writer files).
    /// </summary>
    public static IReadOnlyList<BarIssue> Run(BwwTune tune)
    {
        // Each bar is measured against the meter in force: the tune's first meter until a bar writes another.
        var fullBar = new double[tune.Measures.Count];
        var meter = tune.Meter;
        for (var i = 0; i < tune.Measures.Count; i++)
        {
            meter = tune.Measures[i].Meter ?? meter;
            fullBar[i] = meter.BeatsPerBar;
        }

        var split = new HashSet<int>();
        for (var i = 0; i + 1 < tune.Measures.Count; i++)
        {
            var (a, b) = (tune.Measures[i], tune.Measures[i + 1]);
            var full = fullBar[i];
            if (a.SystemBreakAfter && a.Beats < full && b.Beats < full && Math.Abs(a.Beats + b.Beats - full) < Tolerance)
            {
                split.Add(i);
                split.Add(i + 1);
            }
        }

        var issues = new List<BarIssue>();
        for (var i = 0; i < tune.Measures.Count; i++)
        {
            var m = tune.Measures[i];
            var beats = m.Beats;
            var full = fullBar[i];
            if (Math.Abs(beats - full) < Tolerance || i == 0 || split.Contains(i) || m.RightBar is RightBar.RepeatEnd or RightBar.End)
            {
                continue;
            }

            var isShort = beats < full;
            var afterPartEnd = i > 0 && tune.Measures[i - 1].RightBar is RightBar.RepeatEnd or RightBar.End;
            var beforePartStart = i + 1 < tune.Measures.Count && tune.Measures[i + 1].LeftBar == LeftBar.RepeatStart;
            if (isShort && (afterPartEnd || beforePartStart))
            {
                continue;
            }

            issues.Add(new BarIssue(m.Number, beats, full));
        }

        return issues;
    }
}
