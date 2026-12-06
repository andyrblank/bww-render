using BwwRender;

namespace BwwRender.Tests;

public class BwwmReaderTests
{
    private const string Melody = "Bagpipe Reader:1.0\n\"Example\",(T,L,0,0,Times New Roman,16,700,0,0,18,0,0,0)\n& 2_4 LA_4 B_4 !t\n";
    private const string Harmony = "Bagpipe Reader:1.0\n& 2_4 C_4 D_4 !t\n";

    private static string Document => $$"""
        <bwwm version="1">
          <header>
            <part id="melody" name="Melody" description="Lead pipes" order="1" />
            <part id="harmony" name="Harmony" order="2" />
          </header>
          <blocks>
            <block part="harmony"><![CDATA[{{Harmony}}]]></block>
            <block part="melody"><![CDATA[{{Melody}}]]></block>
          </blocks>
        </bwwm>
        """;

    [Fact]
    public void Reads_parts_in_declared_order_and_parses_each_bww()
    {
        var document = BwwmReader.Read(Document);

        Assert.Equal(1, document.Version);
        Assert.Equal(new[] { "melody", "harmony" }, document.Parts.Select(p => p.Id));
        Assert.Equal("Melody", document.Parts[0].Name);
        Assert.Equal("Lead pipes", document.Parts[0].Description);
        Assert.Null(document.Parts[1].Description);
        Assert.Equal(new[] { "LA", "B" }, document.Parts[0].Parsed.Tune.Notes.Select(n => n.Pitch));
        Assert.Equal(new[] { "C", "D" }, document.Parts[1].Parsed.Tune.Notes.Select(n => n.Pitch));
        Assert.Empty(document.Parts[0].Parsed.Diagnostics);
    }

    [Fact]
    public void Export_returns_the_selected_ordinary_bww_and_preserves_parser_diagnostics()
    {
        var input = Document.Replace(Harmony, Harmony + "unknown_token\n", StringComparison.Ordinal);
        var document = BwwmReader.Read(input);

        Assert.Equal(Melody, document.ExportPart("melody"));
        var exported = document.ExportPart("harmony");
        Assert.Equal(Harmony + "unknown_token\n", exported);
        Assert.NotEmpty(document.Parts[1].Parsed.Diagnostics);
        Assert.Equal(BwwParser.Parse(exported).Diagnostics, document.Parts[1].Parsed.Diagnostics);
        Assert.Throws<KeyNotFoundException>(() => document.ExportPart("absent"));
    }

    [Fact]
    public void Export_preserves_xml_decoded_text_from_split_cdata_and_character_references()
    {
        const string input = """<bwwm version="1"><header><part id="a" name="A" order="1" /></header><blocks><block part="a"><![CDATA[& 2_4 LA_4 ]]]]><![CDATA[>]]>&#13;&#10;<![CDATA[B_4 !t]]></block></blocks></bwwm>""";
        Assert.Equal("& 2_4 LA_4 ]]>\r\nB_4 !t", BwwmReader.Read(input).ExportPart("a"));
    }

    [Fact]
    public void Explicit_order_also_overrides_the_sequence_of_header_definitions()
    {
        var input = Document
            .Replace("order=\"1\"", "order=\"3\"", StringComparison.Ordinal)
            .Replace("order=\"2\"", "order=\"1\"", StringComparison.Ordinal);
        Assert.Equal(new[] { "harmony", "melody" }, BwwmReader.Read(input).Parts.Select(p => p.Id));
    }

    [Fact]
    public void Export_preserves_a_complete_fixture_for_standalone_parsing()
    {
        var bww = BwwFixtures.Text("amazing-grace").Replace("\r\n", "\n", StringComparison.Ordinal);
        var input = $"""<bwwm version="1"><header><part id="a" name="A" order="1" /></header><blocks><block part="a"><![CDATA[{bww}]]></block></blocks></bwwm>""";
        var document = BwwmReader.Read(input);

        Assert.Equal(bww, document.ExportPart("a"));
        Assert.Equal(BwwParser.Parse(bww).Tune.Notes.Select(n => n.Pitch), document.Parts[0].Parsed.Tune.Notes.Select(n => n.Pitch));
    }

    [Theory]
    [InlineData("<part name=\"Melody\" description=\"Lead pipes\" order=\"1\" />", "part definition", "id")]
    [InlineData("<part id=\" \" name=\"Melody\" description=\"Lead pipes\" order=\"1\" />", "part definition", "id")]
    [InlineData("<part id=\"harmony\" name=\"Melody\" description=\"Lead pipes\" order=\"1\" />", "duplicate", "harmony")]
    [InlineData("<part id=\"melody\" name=\"Melody\" description=\"Lead pipes\" order=\"2\" />", "order", "2")]
    [InlineData("<part id=\"melody\" name=\"Melody\" description=\"Lead pipes\" />", "order", "melody")]
    [InlineData("<part id=\"melody\" description=\"Lead pipes\" order=\"1\" />", "name", "melody")]
    public void Rejects_invalid_part_definitions(string replacement, string first, string second)
    {
        var input = Document.Replace("<part id=\"melody\" name=\"Melody\" description=\"Lead pipes\" order=\"1\" />", replacement, StringComparison.Ordinal);
        var error = Assert.Throws<InvalidDataException>(() => BwwmReader.Read(input));
        Assert.Contains(first, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(second, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("<block><![CDATA[", "block", "part")]
    [InlineData("<block part=\"melody\"><![CDATA[", "duplicate", "melody")]
    [InlineData("<block part=\"unknown\"><![CDATA[", "undefined", "unknown")]
    public void Rejects_invalid_block_ids(string replacement, string first, string second)
    {
        var input = Document.Replace("<block part=\"harmony\"><![CDATA[", replacement, StringComparison.Ordinal);
        var error = Assert.Throws<InvalidDataException>(() => BwwmReader.Read(input));
        Assert.Contains(first, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(second, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Rejects_a_definition_without_a_block()
    {
        var input = Document.Replace($"""<block part="harmony"><![CDATA[{Harmony}]]></block>""", "", StringComparison.Ordinal);
        var error = Assert.Throws<InvalidDataException>(() => BwwmReader.Read(input));
        Assert.Contains("harmony", error.Message);
        Assert.Contains("missing", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("")]
    public void Rejects_unsupported_or_missing_version(string version)
    {
        var input = Document.Replace("version=\"1\"", $"version=\"{version}\"", StringComparison.Ordinal);
        var error = Assert.Throws<InvalidDataException>(() => BwwmReader.Read(input));
        Assert.Contains("version", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Rejects_malformed_xml_with_a_useful_error()
    {
        var error = Assert.Throws<InvalidDataException>(() => BwwmReader.Read("<bwwm version=\"1\"><header>"));
        Assert.Contains("XML", error.Message);
        Assert.Contains("line", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("<header />", "definition")]
    [InlineData("<header><part id=\"a\" name=\"A\" order=\"0\" /></header>", "order")]
    [InlineData("<header><part id=\"a\" name=\"A\" order=\"no\" /></header>", "order")]
    public void Rejects_missing_definitions_or_invalid_order(string header, string message)
    {
        var input = $"""<bwwm version="1">{header}<blocks /></bwwm>""";
        var error = Assert.Throws<InvalidDataException>(() => BwwmReader.Read(input));
        Assert.Contains(message, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("<bwwm version=\"1\"><blocks /></bwwm>", "header")]
    [InlineData("<bwwm version=\"1\"><header /></bwwm>", "blocks")]
    [InlineData("<bwwm version=\"1\"><header /><header /><blocks /></bwwm>", "header")]
    [InlineData("<bwwm version=\"1\"><header><part id=\"a\" name=\"A\" order=\"1\" /></header><blocks><block part=\"a\" /></blocks></bwwm>", "empty")]
    [InlineData("<bwwm version=\"1\"><header><part id=\"a\" name=\"A\" order=\"1\" /></header><blocks><block part=\"a\"><other /></block></blocks></bwwm>", "text")]
    [InlineData("<!DOCTYPE bwwm [<!ENTITY x \"hello\">]><bwwm version=\"1\">&x;</bwwm>", "XML")]
    public void Rejects_invalid_structure_and_dtd(string input, string message)
    {
        var error = Assert.Throws<InvalidDataException>(() => BwwmReader.Read(input));
        Assert.Contains(message, error.Message, StringComparison.OrdinalIgnoreCase);
    }
}
