using System.Text;

namespace BwwRender.Tests;

/// <summary>The golden snapshot compare blanks what differs between two engravings of the same tune (Verovio's random ids, PDF dates).</summary>
public class SheetSnapshotNormalizerTests
{
    private static string Svg(string root, string note, string tie) =>
        $"<svg id=\"{root}\" viewBox=\"0 0 10 10\"><defs><g id=\"E0A4-{root}\"><path d=\"M1 2\"/></g></defs>" +
        $"<style>#{root} g.tie {{fill:red}}</style>" +
        $"<g id=\"{note}\" class=\"note\"><use xlink:href=\"#E0A4-{root}\" href=\"#E0A4-{root}\"/></g>" +
        $"<g class=\"tie id-{tie} spanning\" fill=\"url(#{root})\"/><g id=\"{tie}\"/></svg>";

    [Fact]
    public void Ids_are_renamed_in_order_of_first_appearance_whatever_they_were()
    {
        var a = SheetSnapshotNormalizer.NormalizeSvg("<g id=\"k3d9x1z\"/><g id=\"abc1234\"/>");
        Assert.Equal("<g id=\"n1\"/><g id=\"n2\"/>", a);
    }

    [Fact]
    public void A_class_id_token_is_renamed_and_matches_the_element_it_names()
    {
        var result = SheetSnapshotNormalizer.NormalizeSvg("<g class=\"tie id-q1l5h1hy spanning\"/><g id=\"q1l5h1hy\"/>");
        Assert.Equal("<g class=\"tie id-n1 spanning\"/><g id=\"n1\"/>", result);
    }

    [Fact]
    public void A_class_id_token_with_no_element_of_its_own_is_still_renamed()
    {
        Assert.Equal("<g class=\"ending id-n1 spanning\"/>", SheetSnapshotNormalizer.NormalizeSvg("<g class=\"ending id-qm6e5x2 spanning\"/>"));
    }

    [Fact]
    public void Hrefs_follow_the_id_they_point_at_including_an_id_that_ends_with_the_root_id()
    {
        var result = SheetSnapshotNormalizer.NormalizeSvg(
            "<svg id=\"y5yz3m0\"><g id=\"E050-y5yz3m0\"/><use xlink:href=\"#E050-y5yz3m0\" href=\"#E050-y5yz3m0\"/></svg>");
        Assert.Equal("<svg id=\"n1\"><g id=\"n2\"/><use xlink:href=\"#n2\" href=\"#n2\"/></svg>", result);
    }

    [Fact]
    public void A_reference_to_an_id_that_is_only_a_suffix_keeps_its_own_prefix()
    {
        // No element is called E050-y5yz3m0, but y5yz3m0 is the root: the reference still follows the root after the hyphen.
        Assert.Equal("<svg id=\"n1\"><use href=\"#E050-n1\"/></svg>",
            SheetSnapshotNormalizer.NormalizeSvg("<svg id=\"y5yz3m0\"><use href=\"#E050-y5yz3m0\"/></svg>"));
    }

    [Fact]
    public void Url_references_and_style_selectors_follow_the_id()
    {
        var result = SheetSnapshotNormalizer.NormalizeSvg("<svg id=\"y5yz3m0\"><style>#y5yz3m0 g.tie{fill:red}</style><g fill=\"url(#y5yz3m0)\"/></svg>");
        Assert.Equal("<svg id=\"n1\"><style>#n1 g.tie{fill:red}</style><g fill=\"url(#n1)\"/></svg>", result);
    }

    [Fact]
    public void Two_engravings_of_the_same_input_with_different_random_ids_normalise_to_the_same_text()
    {
        var first = SheetSnapshotNormalizer.NormalizeSvg(Svg("y5yz3m0", "k1kvkgn", "q1l5h1hy"));
        var second = SheetSnapshotNormalizer.NormalizeSvg(Svg("lk87cxa", "ntz4drb", "qm6e5x2"));
        Assert.Equal(first, second);
        Assert.DoesNotContain("y5yz3m0", first);
    }

    [Fact]
    public void Normalising_twice_changes_nothing_more()
    {
        var once = SheetSnapshotNormalizer.NormalizeSvg(Svg("y5yz3m0", "k1kvkgn", "q1l5h1hy"));
        Assert.Equal(once, SheetSnapshotNormalizer.NormalizeSvg(once));
    }

    [Fact]
    public void Everything_that_is_not_an_id_is_left_byte_for_byte()
    {
        const string svg = "<svg id=\"abc1234\" viewBox=\"0 0 1050 1485\"><path d=\"M441 -245c-23 -4 -48\"/><text>DT G HA</text></svg>";
        Assert.Equal(svg.Replace("abc1234", "n1"), SheetSnapshotNormalizer.NormalizeSvg(svg));
    }

    [Fact]
    public void A_real_difference_between_two_sheets_survives_normalising()
    {
        Assert.NotEqual(SheetSnapshotNormalizer.NormalizeSvg("<g id=\"a1\"><text>DT</text></g>"), SheetSnapshotNormalizer.NormalizeSvg("<g id=\"b2\"><text>DS</text></g>"));
    }

    private static byte[] Bytes(string text) => Encoding.Latin1.GetBytes(text);

    [Fact]
    public void Pdf_dates_and_the_file_id_are_blanked_and_the_rest_is_kept()
    {
        var pdf = Bytes("%PDF-1.4\n<</Producer (Skia/PDF m148) /CreationDate (D:20261127101010+00'00') /ModDate (D:20261127101011+00'00')>>\n" +
                        "trailer <</Size 27 /ID [<0123456789ABCDEF0123456789ABCDEF> <FEDCBA9876543210FEDCBA9876543210>]>>\n%%EOF");
        var result = Encoding.Latin1.GetString(SheetSnapshotNormalizer.NormalizePdf(pdf));
        Assert.Contains("/CreationDate ()", result);
        Assert.Contains("/ModDate ()", result);
        Assert.Contains("/ID [<> <>]", result);
        Assert.Contains("/Producer (Skia/PDF m148)", result);
        Assert.DoesNotContain("2026", result);
        Assert.DoesNotContain("0123456789ABCDEF", result);
    }

    [Fact]
    public void Two_pdfs_that_differ_only_in_dates_and_id_normalise_to_the_same_bytes()
    {
        static byte[] Make(string date, string id) => Bytes($"%PDF-1.4\n/CreationDate (D:{date}) /ModDate (D:{date}) /ID [<{id}><{id}>]\n\x01\x02\xff body");
        Assert.Equal(SheetSnapshotNormalizer.NormalizePdf(Make("20260101000000Z", "AA11")), SheetSnapshotNormalizer.NormalizePdf(Make("20261127235959Z", "BB22")));
    }

    [Fact]
    public void A_pdf_with_none_of_them_is_unchanged_byte_for_byte()
    {
        var pdf = Bytes("%PDF-1.4\n<</Producer (Skia/PDF m148)>>\n\x00\x80\xfe end");
        Assert.Equal(pdf, SheetSnapshotNormalizer.NormalizePdf(pdf));
    }
}
