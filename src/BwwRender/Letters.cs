namespace BwwRender;

/// <summary>The text printed above a melody note. <see cref="IsDEmbellishment"/> is true for DT and DS.</summary>
public readonly record struct Letter(string Label, bool IsDEmbellishment);

public static class Letters
{
    /// <summary>The key printed at the foot of a lettered PDF page.</summary>
    public const string KeyLine = "HG = High G  HA = High A  G = Low G  A = Low A  DT = D throw  DS = D strike";

    /// <summary>
    /// Applies the labelling rules. Melody notes only. A D whose gracenotes start on Low G and end on C is DT (throw);
    /// a D whose gracenotes start on High G and end on Low G is DS (strike); every other D is plain D.
    /// </summary>
    public static Letter For(BwwNote note)
    {
        if (note.Pitch == "D" && note.Graces.Count > 0)
        {
            var first = note.Graces[0];
            var last = note.Graces[^1];
            if (first == "LG" && last == "C")
            {
                return new Letter("DT", true);
            }

            if (first == "HG" && last == "LG")
            {
                return new Letter("DS", true);
            }
        }

        return new Letter(Name(note.Pitch), false);
    }

    private static string Name(string pitch) => pitch switch
    {
        "LG" => "G",
        "LA" => "A",
        _ => pitch, // B, C, D, E, F, HG and HA are written the same as their names
    };
}
