using BwwRender.Cli;
using System.Text.RegularExpressions;
using BwwRender.Engraving;
using BwwRender.Verovio.Native;

namespace BwwRender.Tests;

/// <summary>
/// Finds a native Verovio build: the folder <c>BWW_VEROVIO_NATIVE</c> names, else <c>native/out</c> in the repository
/// (made by <c>native/build-verovio.sh</c>). Either holds <c>&lt;rid&gt;/&lt;library&gt;</c> and <c>data/</c>.
/// </summary>
internal static class NativeTestEnvironment
{
    public const string Variable = "BWW_VEROVIO_NATIVE";
    public const string MissingReason = "No native Verovio build found. Run native/build-verovio.sh or set BWW_VEROVIO_NATIVE.";

    private static readonly Lazy<NativeVerovioOptions?> Found = new(Find);

    public static NativeVerovioOptions? Options => Found.Value;

    public static bool Available => Options is not null;

    public static NativeVerovioEngraver Engraver() => new(Options!);

    private static NativeVerovioOptions? Find()
    {
        var root = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(root)) root = Path.Combine(TestPaths.RepoRoot, "native", "out");
        var library = Path.Combine(root, VerovioLocator.Rid, VerovioLocator.LibraryFile);
        var data = Path.Combine(root, "data");
        return File.Exists(library) && Directory.Exists(data) ? new NativeVerovioOptions(data, library) : null;
    }
}

internal sealed class NativeFactAttribute : FactAttribute
{
    public NativeFactAttribute()
    {
        if (!NativeTestEnvironment.Available) Skip = NativeTestEnvironment.MissingReason;
    }
}

public class NativeEngraverTests
{
    [NativeFact]
    public async Task Bad_mei_is_an_engraving_error_that_names_the_layout()
    {
        var ex = await Assert.ThrowsAsync<EngravingException>(() =>
            NativeTestEnvironment.Engraver().EngraveAsync("this is not music", [MusicLayouts.DesktopLayout()]));

        Assert.Contains("desktop", ex.Message);
        Assert.False(ex.IsTransient);
    }

    [NativeFact]
    public void Reports_the_pinned_verovio_version() =>
        Assert.StartsWith(EngraverVersion.Verovio, NativeTestEnvironment.Engraver().Version());

    [NativeFact]
    public async Task A_missing_data_folder_is_a_clear_transient_error()
    {
        var engraver = new NativeVerovioEngraver(NativeTestEnvironment.Options! with { ResourcePath = Path.Combine(Path.GetTempPath(), "no-verovio-data-here") });

        var ex = await Assert.ThrowsAsync<EngravingException>(() => engraver.EngraveAsync("<mei/>", [MusicLayouts.DesktopLayout()]));

        Assert.Contains("no-verovio-data-here", ex.Message);
        Assert.True(ex.IsTransient);
    }

    [NativeFact]
    public async Task Calls_beyond_the_queue_are_refused_as_busy()
    {
        var tune = BwwParser.Parse(File.ReadAllText(TestPaths.FixtureFiles("spec")[0])).Tune;
        var mei = MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = true, Header = true });
        var engraver = new NativeVerovioEngraver(NativeTestEnvironment.Options! with { MaxQueuedEngravings = 0 });
        var layouts = Enumerable.Range(0, 20).Select(_ => MusicLayouts.PrintLayout()).ToList(); // long enough to overlap

        var first = engraver.EngraveAsync(mei, layouts);
        await Assert.ThrowsAsync<EngravingBusyException>(() => engraver.EngraveAsync(mei, [MusicLayouts.DesktopLayout()]));
        Assert.NotEmpty((await first).Pages[MusicLayouts.Print]);
    }

    [Fact]
    public void Needs_a_data_folder() =>
        Assert.Throws<ArgumentException>(() => new NativeVerovioEngraver(new NativeVerovioOptions(" ")));
}

/// <summary>Verovio gives elements random ids; this renames them in order of first appearance so pages compare.</summary>
internal static partial class SvgIds
{
    [GeneratedRegex("""\bid="([^"]+)"|(?<=[" ])id-([a-z0-9]+)(?=[" ])""")]
    private static partial Regex IdPattern();

    public static string Normalise(string svg)
    {
        var names = new Dictionary<string, string>();
        foreach (Match m in IdPattern().Matches(svg))
        {
            var id = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            names.TryAdd(id, $"id{names.Count}");
        }

        if (names.Count == 0) return svg;
        var any = new Regex(@"(?<!\w)(" + string.Join("|", names.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)) + @")(?!\w)");
        return any.Replace(svg, m => names[m.Value]);
    }
}
