using BwwRender;

namespace BwwRender.Tests;

public class BwwmWriterTests
{
    private const string Melody = "Bagpipe Reader:1.0\n\"Example\",(T,L,0,0,Times New Roman,16,700,0,0,18,0,0,0)\n& 2_4 LA_4 B_4 !t\n";
    private const string Harmony = "Bagpipe Reader:1.0\n& 2_4 C_4 D_4 !t\n";

    [Fact]
    public void Round_trips_parts_sorted_by_ascending_order()
    {
        var xml = BwwmWriter.Write(
        [
            new BwwmPartInput("harmony", "Harmony", null, 5, Harmony),
            new BwwmPartInput("melody", "Melody", "Lead pipes", 2, Melody),
        ]);

        var doc = BwwmReader.Read(xml);
        Assert.Equal(new[] { "melody", "harmony" }, doc.Parts.Select(p => p.Id));
        Assert.Equal("Lead pipes", doc.Parts[0].Description);
        Assert.Null(doc.Parts[1].Description);
        Assert.Equal(Melody, doc.ExportPart("melody"));
        Assert.Equal(Harmony, doc.ExportPart("harmony"));
    }

    [Fact]
    public void Preserves_cdata_close_sequences_and_carriage_returns()
    {
        const string tricky = "& 2_4 LA_4 ]]>\r\nB_4 ]]>]]> !t";
        var xml = BwwmWriter.Write([new BwwmPartInput("p1", "Part 1", "", 1, tricky)]);

        var doc = BwwmReader.Read(xml);
        Assert.Equal("", doc.Parts[0].Description);
        Assert.Equal(tricky, doc.ExportPart("p1"));
    }

    [Fact]
    public void Round_trips_bwwm_document_directly()
    {
        var original = BwwmReader.Read(BwwmWriter.Write(
        [
            new BwwmPartInput("melody", "Melody", "Lead", 1, Melody),
            new BwwmPartInput("seconds", "Seconds", null, 2, Harmony),
        ]));

        var rewritten = BwwmReader.Read(BwwmWriter.Write(original));
        Assert.Equal(original.Parts.Select(p => (p.Id, p.Name, p.Description, p.Order, p.Bww)),
            rewritten.Parts.Select(p => (p.Id, p.Name, p.Description, p.Order, p.Bww)));
    }

    [Fact]
    public void Rejects_empty_or_invalid_inputs()
    {
        Assert.Throws<ArgumentException>(() => BwwmWriter.Write(Array.Empty<BwwmPartInput>()));
        Assert.Throws<ArgumentException>(() => BwwmWriter.Write([new BwwmPartInput(" ", "A", null, 1, Melody)]));
        Assert.Throws<ArgumentException>(() => BwwmWriter.Write([new BwwmPartInput("a", " ", null, 1, Melody)]));
        Assert.Throws<ArgumentException>(() => BwwmWriter.Write([new BwwmPartInput("a", "A", null, 0, Melody)]));
        Assert.Throws<ArgumentException>(() => BwwmWriter.Write([new BwwmPartInput("a", "A", null, 1, "  ")]));
        Assert.Throws<ArgumentException>(() => BwwmWriter.Write([
            new BwwmPartInput("a", "A", null, 1, Melody),
            new BwwmPartInput("a", "B", null, 2, Harmony),
        ]));
        Assert.Throws<ArgumentException>(() => BwwmWriter.Write([
            new BwwmPartInput("a", "A", null, 1, Melody),
            new BwwmPartInput("b", "B", null, 1, Harmony),
        ]));
    }
}
