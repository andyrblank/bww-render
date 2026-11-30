using System.Text;
using System.Text.Json;
using BwwRender.Engraving;
using BwwRender.Pdf;
using BwwRender.Verovio;

namespace BwwRender.Tests;

/// <summary>
/// Opt-in snapshot of the engraver's output. Does nothing unless <c>BWW_SNAPSHOT_OUT</c> names a folder; then it writes
/// everything the library makes for every <c>.bww</c> under <c>tests/BwwRender.Tests/Fixtures</c> (the three MEI variants,
/// the timeline, the SVG pages of the desktop, print, phone, print-plain and letter layouts, and the letters and plain
/// PDFs), with the native worker. <see cref="SheetSnapshotCompare"/> compares two such folders after
/// <see cref="SheetSnapshotNormalizer"/>. Take one before an engine change and one after: they must be identical.
/// </summary>
public class FixtureSnapshotTests
{
    public const string OutVariable = "BWW_SNAPSHOT_OUT";
    private static readonly UTF8Encoding Utf8 = new(false);

    [NativeFact]
    public async Task Writes_a_snapshot_of_everything_generated_for_every_fixture_when_BWW_SNAPSHOT_OUT_is_set()
    {
        var outDir = Environment.GetEnvironmentVariable(OutVariable);
        if (string.IsNullOrWhiteSpace(outDir)) return; // opt-in: nothing to do

        outDir = Path.GetFullPath(outDir.Trim()).TrimEnd(Path.DirectorySeparatorChar);
        Directory.CreateDirectory(outDir);
        var fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var files = Directory.EnumerateFiles(fixtures, "*.bww", SearchOption.AllDirectories)
            .Select(path => (Path: path, Relative: Path.GetRelativePath(fixtures, path).Replace(Path.DirectorySeparatorChar, '/')))
            .OrderBy(f => f.Relative, StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(files);

        var engraver = new NativeWorkerEngraver(WorkerTestEnvironment.Options(120));
        var pdfMaker = new SkiaPdfMaker();
        var letterPdfMaker = new SkiaPdfMaker(SkiaPdfMaker.LetterWidth, SkiaPdfMaker.LetterHeight);
        foreach (var (path, relative) in files)
        {
            var dir = Path.Combine(outDir, relative.Replace('/', '_'));
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            Directory.CreateDirectory(dir);

            var tune = BwwParser.Parse(File.ReadAllText(path)).Tune;
            var withBreaks = MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = true, Header = true });
            var reflowed = MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = false, Header = true });
            var plain = MeiWriter.Write(tune, new MeiOptions { Letters = false, EncodedBreaks = true, Header = true });
            File.WriteAllText(Path.Combine(dir, "a.mei"), withBreaks, Utf8);
            File.WriteAllText(Path.Combine(dir, "b.mei"), reflowed, Utf8);
            File.WriteAllText(Path.Combine(dir, "c.mei"), plain, Utf8);
            File.WriteAllText(Path.Combine(dir, "timeline.json"), JsonSerializer.Serialize(Timeline.Build(tune), JsonSerializerOptions.Web), Utf8);

            var result = await engraver.EngraveAsync(withBreaks,
            [
                MusicLayouts.DesktopLayout(),
                MusicLayouts.PrintLayout(),
                MusicLayouts.PhoneLayout() with { Mei = reflowed },
                MusicLayouts.PrintLayout() with { Name = MusicLayouts.PrintPlain, Mei = plain },
                MusicLayouts.LetterLayout() with { Name = "letter" },
            ]);

            foreach (var (layout, pages) in result.Pages.OrderBy(p => p.Key, StringComparer.Ordinal))
                for (var i = 0; i < pages.Count; i++)
                    File.WriteAllText(Path.Combine(dir, $"{layout}-{i + 1}.svg"), pages[i], Utf8);

            File.WriteAllBytes(Path.Combine(dir, "letters.pdf"), pdfMaker.Make(result.Pages[MusicLayouts.Print], Letters.KeyLine));
            File.WriteAllBytes(Path.Combine(dir, "plain.pdf"), pdfMaker.Make(result.Pages[MusicLayouts.PrintPlain], null));
            File.WriteAllBytes(Path.Combine(dir, "letter.pdf"), letterPdfMaker.Make(result.Pages["letter"], Letters.KeyLine));
        }
    }
}
