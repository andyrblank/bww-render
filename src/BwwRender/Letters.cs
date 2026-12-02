namespace BwwRender;

/// <summary>
/// The text printed above a melody note. <see cref="IsDEmbellishment"/> is true for DT and DS. <see cref="Birled"/> is true when
/// the note comes straight after a birl (brl, abr, gbr, tbr); the label itself is not changed by it.
/// </summary>
public readonly record struct Letter(string Label, bool IsDEmbellishment, bool Birled = false);

public static class Letters
{
    /// <summary>The key printed at the foot of a lettered PDF page.</summary>
    public const string KeyLine = "HG = High G  HA = High A  G = Low G  A = Low A  DT = D throw  DS = D strike";

    private static readonly HashSet<string> BirlNames = new(["brl", "abr", "gbr", "tbr"], StringComparer.Ordinal);

    /// <summary>
    /// Applies the labelling rules. Melody notes only. A D whose gracenotes start on Low G and end on C is DT (throw);
    /// a D whose gracenotes start on High G and end on Low G is DS (strike); every other D is plain D.
    /// </summary>
    public static Letter For(BwwNote note)
    {
        var birled = note.EmbellishmentNames.Any(BirlNames.Contains);
        if (note.Pitch == "D" && note.Graces.Count > 0)
        {
            var first = note.Graces[0];
            var last = note.Graces[^1];
            if (first == "LG" && last == "C")
            {
                return new Letter("DT", true, birled);
            }

            if (first == "HG" && last == "LG")
            {
                return new Letter("DS", true, birled);
            }
        }

        return new Letter(Name(note.Pitch), false, birled);
    }

    private static string Name(string pitch) => pitch switch
    {
        "LG" => "G",
        "LA" => "A",
        _ => pitch, // B, C, D, E, F, HG and HA are written the same as their names
    };
}
