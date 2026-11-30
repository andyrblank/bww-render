using System.Text;

namespace BwwRender;

/// <summary>Turns the bytes of a .bww file into text. BMW Gold often saves Windows-1252, not UTF-8.</summary>
public static class BwwText
{
    public const string Windows1252Note = "The file wasn't UTF-8, so it was read as Windows-1252 (the usual encoding of Bagpipe Music Writer files). Check the title for odd characters.";

    private static readonly Encoding Fallback = FindFallback();

    private static Encoding FindFallback()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1252);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Encoding.Latin1; // the same for every character except 0x80 to 0x9F
        }
    }

    /// <summary>
    /// Text, or null when the bytes are not a text file: a NUL byte anywhere, or (when the bytes are not UTF-8) any
    /// other control byte except tab, line breaks and the DOS end-of-file mark. A BOM is dropped.
    /// <paramref name="note"/> says when the Windows-1252 fallback was used.
    /// </summary>
    public static string? Decode(ReadOnlySpan<byte> bytes, out string? note)
    {
        note = null;
        if (bytes.Contains((byte)0)) return null;
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            foreach (var b in bytes)
            {
                if (b < 0x20 && b is not ((byte)'\t' or (byte)'\n' or (byte)'\r' or 0x1A)) return null;
            }

            note = Windows1252Note;
            return Fallback.GetString(bytes);
        }
    }
}
