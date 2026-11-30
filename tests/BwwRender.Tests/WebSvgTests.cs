using System.Text.Json;
using System.Text.RegularExpressions;
using BwwRender.Engraving;

namespace BwwRender.Tests;

public class WebSvgTests
{
    private sealed record Case(string Name, string Svg, string IdPrefix, int SourceId, string Layout, string? Label, string? Expected);

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private static List<Case> Load() =>
        JsonSerializer.Deserialize<List<Case>>(File.ReadAllText(TestPaths.Fixture("web-svg-cases.json")), Json)!;

    public static IEnumerable<object[]> CaseNames() => Load().Select(c => new object[] { c.Name });

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Matches_the_shared_fixture(string name)
    {
        var c = Load().Single(x => x.Name == name);

        Assert.Equal(c.Expected, WebSvg.Prepare(c.Svg, c.IdPrefix, c.SourceId, c.Layout, c.Label));
    }

    [Fact]
    public void The_fixture_has_accepted_and_refused_cases_with_unique_names()
    {
        var cases = Load();

        Assert.True(cases.Count >= 18);
        Assert.Contains(cases, c => c.Expected is null);
        Assert.Contains(cases, c => c.Expected is not null);
        Assert.Equal(cases.Count, cases.Select(c => c.Name).Distinct().Count());
    }

    private const string Verovio = """
        <svg viewBox="0 0 1050 400" version="1.1" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" overflow="visible" id="c2gmp8u">
          <defs><g id="E050-c2gmp8u"><path d="M0 0"/></g><clipPath id="clip1"><rect/></clipPath></defs>
          <g id="n1" class="note"><use xlink:href="#E050-c2gmp8u" x="1" y="2"/><rect clip-path="url(#clip1)"/></g>
        </svg>
        """;

    [Fact]
    public void Prefixes_every_id_and_every_reference_to_one()
    {
        var svg = WebSvg.Prepare(Verovio, "m7-", 7, "desktop")!;

        Assert.Contains("id=\"m7-n1\"", svg);
        Assert.Contains("id=\"m7-E050-c2gmp8u\"", svg);
        Assert.Contains("xlink:href=\"#m7-E050-c2gmp8u\"", svg);
        Assert.Contains("clip-path=\"url(#m7-clip1)\"", svg);
        Assert.Contains("id=\"m7-c2gmp8u\"", svg);
        Assert.DoesNotContain(" id=\"n1\"", svg);
    }

    [Fact]
    public void The_same_svg_with_different_prefixes_shares_no_ids()
    {
        var ids = (string svg) => Regex.Matches(svg, "\\sid=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet();

        var a = ids(WebSvg.Prepare(Verovio, "m1-", 1, "desktop")!);
        var b = ids(WebSvg.Prepare(Verovio, "m1p-", 1, "phone")!);

        Assert.Empty(a.Intersect(b));
    }

    [Fact]
    public void Without_a_label_there_is_no_role()
    {
        Assert.DoesNotContain("role=", WebSvg.Prepare("<svg><g/></svg>", "m7-", 7, "desktop")!);
    }
}
