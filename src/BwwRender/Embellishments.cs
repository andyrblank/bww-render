namespace BwwRender;

/// <summary>
/// Bagpipe Music Writer embellishment names and the gracenote sequence each one plays.
/// Format data taken from the BWW token list. The last four lines (piobaireachd movements,
/// cadences, echo beats, movements over or under the next note) are the notes Bagpipe Music Writer's own symbol map
/// (bmw32.ini) plays for them, pitches only (G6, docs/bww-crosscheck.md).
/// </summary>
public static class Embellishments
{
    private static readonly List<IReadOnlyList<string>> FamilyList = [];
    private static readonly Dictionary<string, IReadOnlyList<string>> Table = Build();

    public static int Count => Table.Count;

    public static IReadOnlyCollection<string> Names => Table.Keys;

    /// <summary>The names in the order the table lists them, one group per line of the table (a family: single gracenotes, doublings, ...).</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Families => FamilyList;

    /// <summary>Looks up an embellishment token such as <c>thrd</c>; the gracenotes come in playing order.</summary>
    public static bool TryGet(string name, out IReadOnlyList<string> graces)
    {
        if (Table.TryGetValue(name, out var found))
        {
            graces = found;
            return true;
        }

        graces = [];
        return false;
    }

    /// <summary>
    /// The piobaireachd taorluath, crunluath and lemluath abbreviations: a letter under the note before (as WebPiper draws
    /// them; G6). Playback doesn't follow them.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Abbreviations = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["pt"] = "T", ["ptb"] = "T", ["phtla"] = "T", ["ptbrea"] = "T", ["ptlg"] = "T", ["ptbbrea"] = "T", ["ptblg"] = "T", ["phtlabrea"] = "T", ["phtlg"] = "T",
        ["pc"] = "c", ["pcb"] = "c", ["phcla"] = "c", ["pclg"] = "c", ["pcbbrea"] = "c", ["pcblg"] = "c", ["pcbrea"] = "c", ["phclabrea"] = "c", ["phclg"] = "c",
        ["pl"] = "L", ["plb"] = "L", ["plbbrea"] = "L", ["plbrea"] = "L", ["phlla"] = "L", ["phllabrea"] = "L",
    };

    private static Dictionary<string, IReadOnlyList<string>> Build()
    {
        var table = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var line in Source.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var names = new List<string>();
            foreach (var entry in line.Split('|'))
            {
                var parts = entry.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                table.Add(parts[0], parts[1..]);
                names.Add(parts[0]);
            }

            FamilyList.Add(names);
        }

        return table;
    }

    private const string Source = """
ag LA|bg B|cg C|dg D|eg E|fg F|gg HG|tg HA
dblg HG LG D|dbla HG LA D|dbb HG B D|dbc HG C D|dbd HG D E|dbe HG E F|dbf HG F HG|dbhg HG F|dbha HA HG
tdblg HA LG D|tdbla HA LA D|tdbb HA B D|tdbc HA C D|tdbd HA D E|tdbe HA E F|tdbf HA F HG
hdblg LG D|hdbla LA D|hdbb B D|hdbc C D|hdbd D E|hdbe E F|hdbf F HG
strlg LG|strla LA|strb B|strc C|strd D|stre E|strf F|strhg HG
gstla HG LA LG|gstb HG B LG|gstc HG C LG|gstd HG D LG|lgstd HG D C|gste HG E LA|gstf HG F E
tstla HA LA LG|tstb HA B LG|tstc HA C LG|tstd HA D LG|ltstd HA D C|tste HA E LA|tstf HA F E|tsthg HA HG F
hstla LA LG|hstb B LG|hstc C LG|hstd D LG|lhstd D C|hste E LA|hstf F E|hsthg HG F
grp LG D LG|hgrp D LG|grpb LG B LG
ggrpla HG LA LG D LG|ggrpb HG B LG D LG|ggrpc HG C LG D LG|ggrpd HG D LG D LG|ggrpdb HG D LG B LG|ggrpe HG E LG D LG|ggrpf HG F LG F LG
tgrpla HA LA LG D LG|tgrpb HA B LG D LG|tgrpc HA C LG D LG|tgrpd HA D LG D LG|tgrpdb HA D LG B LG|tgrpe HA E LG D LG|tgrpf HA F LG F LG|tgrphg HA HG LG F LG
hgrpla LA LG D LG|hgrpb B LG D LG|hgrpc C LG D LG|hgrpd D LG D LG|hgrpdb D LG B LG|hgrpe E LG D LG|hgrpf F LG F LG|hgrphg HG LG D LG|hgrpha HA LG D LG
tar LG D LG E|tarb LG B LG E|htar D LG E|bubly LG D LG C LG|hbubly D LG C LG
brl LG LA LG|abr LA LG LA LG|gbr HG LA LG LA LG|tbr HA LA LG LA LG
thrd LG D C|hvthrd LG D LG C|hthrd D C|hhvthrd D LG C
pella HG LA E LA LG|pelb HG B E B LG|pelc HG C E C LG|peld HG D E D LG|lpeld HG D E D C|pele HG E F E LA|pelf HG F HG F E
tpella HA LA E LA LG|tpelb HA B E B LG|tpelc HA C E C LG|tpeld HA D E D LG|ltpeld HA D E D C|tpele HA E F E LA|tpelf HA F HG F E|tpelhg HA HG HA HG F
hpella LA E LA LG|hpelb B E B LG|hpelc C E C LG|hpeld D E D LG|lhpeld D E D C|hpele E F E LA|hpelf F HG F E|hpelhg HG HA HG F
st2la LG LA LG|st2b LG B LG|st2c LG C LG|st2d LG D LG|lst2d C D C|st2e LA E LA|st2f E F E|st2hg F HG F|st2ha HG HA HG
gst2la HG LA LG LA LG|gst2b HG B LG B LG|gst2c HG C LG C LG|gst2d HG D LG D LG|lgst2d HG D C D C|gst2e HG E LA E LA|gst2f HG F E F E
tst2la HA LA LG LA LG|tst2b HA B LG B LG|tst2c HA C LG C LG|tst2d HA D LG D LG|ltst2d HA D C D C|tst2e HA E LA E LA|tst2f HA F E F E|tst2hg HA HG F HG F
hst2la LA LG LA LG|hst2b B LG B LG|hst2c C LG C LG|hst2d D LG D LG|lhst2d D C D C|hst2e E LA E LA|hst2f F E F E|hst2hg HG F HG F|hst2ha HA HG HA HG
st3la LG LA LG LA LG|st3b LG B LG B LG|st3c LG C LG C LG|st3d LG D LG D LG|lst3d C D C D C|st3e LA E LA E LA|st3f E F E F E|st3hg F HG F HG F|st3ha HG HA HG HA HG
gst3la HG LA LG LA LG LA LG|gst3b HG B LG B LG B LG|gst3c HG C LG C LG C LG|gst3d HG D LG D LG D LG|lgst3d HG D C D C D C|gst3e HG E LA E LA E LA|gst3f HG F E F E F E
tst3la HA LA LG LA LG LA LG|tst3b HA B LG B LG B LG|tst3c HA C LG C LG C LG|tst3d HA D LG D LG D LG|ltst3d HA D C D C D C|tst3e HA E LA E LA E LA|tst3f HA F E F E F E|tst3hg HA HG F HG F HG F
hst3la LA LG LA LG LA LG|hst3b B LG B LG B LG|hst3c C LG C LG C LG|hst3d D LG D LG D LG|lhst3d D C D C D C|hst3e E LA E LA E LA|hst3f F E F E F E|hst3hg HG F HG F HG F|hst3ha HA HG HA HG HA HG
dlg D LG|dla D LA|db D B|dc D C|elg E LG|ela E LA|eb E B|ec E C|ed E D|flg F LG|fla F LA|fb F B|fc F C|fd F D|fe F E
glg HG LG|gla HG LA|gb HG B|gc HG C|gd HG D|ge HG E|gf HG F|tlg HA LG|tla HA LA|tb HA B|tc HA C|td HA D|te HA E|tf HA F|thg HA HG
adeda D LG E LG|chechere HG E HA E|chedare F E HG E|chedari F E HG E F E|chelalho F D E|crunl LG D LG E LA F LA|crunlb LG B LG E LA F LA|crunlbbrea LG B LG E LA F LA|crunlblg LG B LG E LG F LG|crunlbrea LG D LG E LA F LA|crunllg LG D LG E LG F LG|dare F E HG E|darodo LG D LG C LG|darodo16 LG D LG C LG|dbstf F HG F|dbsthg HG HA HG|deda LG E LG|dili HA HG|dre LA F LA|edre E LA F LA|edreb E B F B|edrec E C F C|edred E D F D|edrela E LA F LA|edrelg E LG F LG|embari E LG F LG|enbain LA LG D LG|endari E LA F LA|endarig F E HG E|gadeda HG D LG E LG|gdare HG F E HG E|gedre HG E LA F LA|genbain HG LA LG D LG|gendari HG E F E|godro HG C LG D LG|gotro HG B LG D LG|hchechere E HA E|hcrunl D LG E LA F LA|hcrunlla D LA E LA F LA|hcrunllabrea D LA E LA F LA|hcrunllg D LG E LG F LG|hcrunllgla D LG E LA F LA|hdarodo D LG C LG|hedale E HG E|hedari E HG E F E|hiharin D LA LG LA LG|hlemla D LA|hlemlabrea D LA|hlemlg D LG|htarla D LA E|htarlabrea D LA E|htarlg D LG E|htra D C|lem LG D LG|lemb LG B LG|lembbrea LG B LG|lembrea LG D LG|odro C LG D LG|otro B LG D LG|rodin LG B LG|tadeda HA D LG E LG|tarbbrea LG B LG E|tarblg LG B LG E|tarbrea LG D LG E|tarlg LG D LG E|tchechere HA HG E HA E|tdare HA F E HG E|tedre HA E LA F LA|tenbain HA LA LG D LG|todro HA C LG D LG|totro HA B LG D LG|tra LG D C|tra8 LG D C
cadae HA E|cadaed HA E D|cadaf HA F|cade E|caded E D|cadge HG E|cadged HG E D|cadgf HG F|fcadae HA E|fcadaed HA E D|fcadaf HA F|fcade E|fcaded E D|fcadge HG E|fcadged HG E D|fcadgf HG F
din LG|echob B|echoc C|echod D|echoe E|echof F|echoha HA|echohg HG|echola LA|echolg LG
padeda D LG E LG|pchechere HG E HA E|pchedari F E HG E F E|pcmb HG B LG D LG B E B F B|pcmc HG C LG D LG C E C F C|pcmd HG B LG D C D E D F D|pdare F E HG E|pdarodo LG D LG C LG|pdarodo16 LG D LG C LG|pdili HA HG|pedre E LA F LA|pedreb E B F B|pedrec E C F C|pedred E D F D|pedrela E LA F LA|pedrelg E LG F LG|pembari E LG F LG|penbain LA LG D LG|pendari E LA F LA|pgrp LG D LG|phdarodo D LG C LG|phedari E HG E F E|phiharin D LA LG LA LG|phtra D C|phtripb B D B E|phtripc C D C E|phtripla LA D LA E|phtriplg LG D LG E|podro C LG D LG|potro B LG D LG|ptmb HG B LG D LG E|ptmc HG C LG D LG E|ptmd HG B LG D C D E|ptra LG D C|ptra8 LG D C|ptripb HG B D B E|ptripc HG C D C E|ptripla HG LA D LA E|ptriplg HG LG D LG E|pttripb HA B D B E|pttripc HA C D C E|pttripla HA LA D LA E|pttriplg HA LG D LG E
""";
}
