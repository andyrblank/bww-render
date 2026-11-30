using System.Text;
using BwwRender;

namespace BwwRender.Tests;

public class BwwTextTests
{
    [Fact]
    public void Utf8_is_decoded_without_a_note_and_the_bom_is_dropped()
    {
        var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes("\"Café\",(T,L,0)")).ToArray();

        var text = BwwText.Decode(bytes, out var note);

        Assert.Equal("\"Café\",(T,L,0)", text);
        Assert.Null(note);
    }

    [Fact]
    public void Windows_1252_is_the_fallback_and_says_so()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bytes = Encoding.GetEncoding(1252).GetBytes("\"Café – Ceòl\",(T,L,0)");

        var text = BwwText.Decode(bytes, out var note);

        Assert.Equal("\"Café – Ceòl\",(T,L,0)", text);
        Assert.Equal(BwwText.Windows1252Note, note);
    }

    [Fact]
    public void Binary_content_is_not_text()
    {
        Assert.Null(BwwText.Decode([0x41, 0x00, 0x42], out _)); // a NUL byte
        Assert.Null(BwwText.Decode([0x41, 0xE9, 0x01], out _)); // not UTF-8, and a control byte
    }
}
