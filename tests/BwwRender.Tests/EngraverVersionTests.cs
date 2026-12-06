using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BwwRender.Engraving;

namespace BwwRender.Tests;

/// <summary>
/// <see cref="EngraverVersion.Current"/> changes whenever the engraved files would. The fingerprint covers the MEI of
/// every fixture in <c>Fixtures/{bww,spec,crosscheck}</c> in the three forms an application engraves (letters with the
/// source's line breaks, letters reflowed, and no letters), their playback timelines, the Verovio layouts, the key line,
/// and the pinned Verovio release. Line endings are normalised: MeiWriter writes Environment.NewLine.
/// </summary>
public class EngraverVersionTests
{
    /// <summary>
    /// Every engraver version and its fingerprint. When this test fails, the engraver's output changed: add a row with a
    /// new <see cref="EngraverVersion.Current"/> and the fingerprint the failure printed. Never change an old row.
    /// </summary>
    private static readonly Dictionary<string, string> Known = new()
    {
        // The first version of this repository: the engine as extracted (engraver 2026-11-25.3), fingerprinted over
        // this repository's own fixtures (the original fingerprint covered tunes that cannot be published).
        // Was dcfd53b5ba491ebc until 2026-11-27, when the Python engraver left this repository: the fingerprint stopped
        // hashing engrave.py and requirements.txt and hashes EngraverVersion.Verovio instead, and every generated file
        // for the fixtures (108 files: three MEI variants, the timeline, the SVG pages of five layouts and three PDFs per
        // tune) was compared before and after the change (108 of 108 identical), so the version stays and the sheets
        // already engraved are not engraved again.
        ["2026-11-25.3"] = "1e8ece3b556a9b4e",
        // The birl mark (D23): a small "birl" verse above the letter after brl, abr, gbr or tbr. The fixtures had no birl, so
        // bww/birls.bww was added (it also changes what the old version would fingerprint to; old rows are history).
        ["2026-12-02"] = "6725d9030960f981",
        ["2026-12-05"] = "fd34dcd18510b8f1",
    };

    internal static IEnumerable<string> FingerprintFixtures() =>
        new[] { "bww", "spec", "crosscheck" }.SelectMany(TestPaths.FixtureFiles);

    internal static string Fingerprint()
    {
        var parts = new List<string>();
        foreach (var file in FingerprintFixtures())
        {
            var tune = BwwParser.Parse(File.ReadAllText(file)).Tune;
            parts.Add(Path.GetFileName(file));
            parts.Add(MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = true, Header = true }).ReplaceLineEndings("\n"));
            parts.Add(MeiWriter.Write(tune, new MeiOptions { Letters = true, EncodedBreaks = false, Header = true }).ReplaceLineEndings("\n"));
            parts.Add(MeiWriter.Write(tune, new MeiOptions { Letters = false, EncodedBreaks = true, Header = true }).ReplaceLineEndings("\n"));
            parts.Add(JsonSerializer.Serialize(Timeline.Build(tune), JsonSerializerOptions.Web));
        }

        foreach (var layout in new[] { MusicLayouts.DesktopLayout(), MusicLayouts.PhoneLayout(), MusicLayouts.PrintLayout(), MusicLayouts.LetterLayout() })
            parts.Add(layout.Name + JsonSerializer.Serialize(layout.Options.OrderBy(o => o.Key, StringComparer.Ordinal)));
        parts.Add(Letters.KeyLine);
        parts.Add(EngraverVersion.Verovio);

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n\u0001\n", parts))))[..16].ToLowerInvariant();
    }

    [Fact]
    public void The_fingerprint_covers_every_fixture_folder()
    {
        var names = FingerprintFixtures().Select(Path.GetFileName).ToList();
        Assert.Contains("auld-lang-syne.bww", names);
        Assert.Contains("march-2-4.bww", names);
        Assert.Contains("piobaireachd-test.bww", names);
    }

    [Fact]
    public void The_current_version_matches_what_the_engraver_makes()
    {
        var fingerprint = Fingerprint();
        Assert.True(Known.TryGetValue(EngraverVersion.Current, out var recorded) && recorded == fingerprint,
            $"The engraver's output changed (fingerprint {fingerprint}). Bump EngraverVersion.Current and add a row for it in " +
            "EngraverVersionTests.Known, so applications that cache engraved files engrave them again.");
    }

    [Fact]
    public void The_build_script_builds_the_verovio_the_engraver_version_names()
    {
        var script = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "native", "build-verovio.sh"));
        Assert.Contains($"VEROVIO_VERSION={EngraverVersion.Verovio}\n", script.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Every_version_has_its_own_fingerprint() =>
        Assert.Equal(Known.Count, Known.Values.Distinct().Count());
}
