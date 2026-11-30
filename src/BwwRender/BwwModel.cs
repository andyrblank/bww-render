namespace BwwRender;

/// <summary>Time signature, for example 4/4 or 6/8.</summary>
public readonly record struct BwwMeter(int Count, int Unit)
{
    /// <summary>Length of a full bar in quarter-note beats.</summary>
    public double BeatsPerBar => Count * 4.0 / Unit;

    /// <summary>The meter as text, for example <c>6/8</c>.</summary>
    public override string ToString() => $"{Count}/{Unit}";
}

/// <summary>Beam mark on a note: <c>r</c> starts or continues a beam, <c>l</c> ends it.</summary>
public enum BeamMark { None, Right, Left }

public enum LeftBar { None, RepeatStart }

public enum RightBar { Single, RepeatEnd, End, Double }

/// <summary>One melody note with the gracenotes and marks that came before and after it in the source.</summary>
public sealed class BwwNote
{
    /// <summary>Stable id, <c>n1</c>, <c>n2</c>, ... in source order.</summary>
    public required string Id { get; init; }

    /// <summary>One of LG, LA, B, C, D, E, F, HG, HA.</summary>
    public required string Pitch { get; init; }

    /// <summary>Written note value: 1, 2, 4, 8, 16 or 32.</summary>
    public required int Duration { get; init; }

    public BeamMark Beam { get; init; }
    public int Dots { get; set; }

    /// <summary>Written accidental: <c>n</c> natural, <c>f</c> flat, <c>s</c> sharp; null when none is written.
    /// Display only: letters and playback ignore it.</summary>
    public string? Accidental { get; set; }

    /// <summary>A fermata is written over this note (display only).</summary>
    public bool Fermata { get; set; }

    /// <summary>The id of the note a slur from this note ends on, or null. A tie mark over different pitches is a slur;
    /// it is drawn and every note under it is played.</summary>
    public string? SlurTo { get; set; }
    public IReadOnlyList<string> Graces { get; init; } = [];
    public IReadOnlyList<string> EmbellishmentNames { get; init; } = [];

    /// <summary>Written values (1, 2, 4, 8, 16, 32) of rests that sound just before this note.</summary>
    public IReadOnlyList<int> RestsBefore { get; set; } = [];

    /// <summary>Length of <see cref="RestsBefore"/> in quarter-note beats.</summary>
    public double RestBeatsBefore => RestsBefore.Sum(d => 4.0 / d);
    public bool TieStart { get; set; }
    public bool TieEnd { get; set; }
    public bool TupletStart { get; set; }
    public bool TupletEnd { get; set; }

    /// <summary>True for notes inside a tuplet.</summary>
    public bool InTuplet { get; set; }
    public int TupletVisibleNotes { get; set; } = 3;
    public int TupletPlayedNotes { get; set; } = 2;

    public int Line { get; init; }
    public int Column { get; init; }

    /// <summary>Length in quarter-note beats.</summary>
    public double Beats
    {
        get
        {
            var beats = 4.0 / Duration;
            beats *= Dots switch { 1 => 1.5, 2 => 1.75, _ => 1.0 };
            return InTuplet ? beats * TupletPlayedNotes / TupletVisibleNotes : beats;
        }
    }
}

/// <summary>
/// A text mark in a bar: <c>fine</c>, <c>dacapoalfine</c>, <c>dalsegno</c>, <c>dacapoalcoda</c>, <c>segno</c>, <c>coda</c>,
/// <c>si</c>, <c>do</c>, <c>bis</c>, <c>intro</c>, or <c>text</c> (an inline text line, in <see cref="Text"/>). It sits
/// before the note at <see cref="NoteIndex"/> in the bar; an index equal to the note count means after the last note.
/// Display only.
/// </summary>
public sealed record BwwDirection(string Kind, int NoteIndex, string? Text = null);

public sealed class BwwMeasure
{
    /// <summary>1-based, counting the pickup bar.</summary>
    public required int Number { get; init; }

    public List<BwwNote> Notes { get; } = [];

    /// <summary>The time signature written in this bar, or null. The meter in force is the last one written.</summary>
    public BwwMeter? Meter { get; set; }

    /// <summary><c>common</c> (written <c>C</c>) or <c>cut</c> (written <c>C_</c>) when <see cref="Meter"/> is a symbol.</summary>
    public string? MeterSymbol { get; set; }

    /// <summary>Text marks in this bar, in source order.</summary>
    public List<BwwDirection> Directions { get; } = [];
    public LeftBar LeftBar { get; set; }
    public RightBar RightBar { get; set; } = RightBar.Single;

    /// <summary>1 or 2 when the bar is inside a first or second ending, otherwise null.</summary>
    public int? Ending { get; set; }

    /// <summary>The source started a new staff line after this bar.</summary>
    public bool SystemBreakAfter { get; set; }

    /// <summary>Written values of rests after the last note of the bar.</summary>
    public List<int> TrailingRests { get; } = [];

    /// <summary>The text of an ending bracket, for example <c>2 of 2 &amp; 4</c>; null outside endings.</summary>
    public string? EndingLabel { get; set; }

    /// <summary>
    /// <c>si</c>, <c>do</c>, <c>bis</c> or <c>intro</c> when the bar is under a singling, doubling, bis or introduction
    /// bracket (<c>'si</c> … <c>_'</c>, <c>'bis</c> … <c>bis_'</c>). Drawn like an ending; playback ignores it (G4).
    /// </summary>
    public string? Bracket { get; set; }

    public double Beats => Notes.Sum(n => n.RestBeatsBefore + n.Beats) + TrailingRests.Sum(d => 4.0 / d);
}

public sealed class BwwTune
{
    public string Title { get; set; } = "";
    public string TuneType { get; set; } = "";
    public string Composer { get; set; } = "";
    public string Footer { get; set; } = "";
    public int KeySharps { get; set; }

    /// <summary>The first time signature in the file, or 4/4 when there is none.</summary>
    public BwwMeter Meter => MeterList.Count > 0 ? MeterList[0] : new BwwMeter(4, 4);

    /// <summary>Every distinct time signature, in order of first appearance. Empty when the file has none.</summary>
    public IReadOnlyList<BwwMeter> Meters => MeterList;

    internal List<BwwMeter> MeterList { get; } = [];

    /// <summary>Tempo from a <c>TuneTempo,n</c> header line, or null.</summary>
    public int? Tempo { get; set; }

    public List<BwwMeasure> Measures { get; } = [];

    public IEnumerable<BwwNote> Notes => Measures.SelectMany(m => m.Notes);
}

/// <summary>A problem found while reading a .bww file. Line and column are 1-based.</summary>
public sealed record BwwDiagnostic(int Line, int Column, string Message);

public sealed record BwwParseResult(BwwTune Tune, IReadOnlyList<BwwDiagnostic> Diagnostics);
