using System.Text;
using System.Xml;

namespace BwwRender;

/// <summary>Characters that XML 1.0 cannot hold (most control characters, lone surrogates, U+FFFE and U+FFFF).</summary>
internal static class XmlText
{
    /// <summary>Index of the first character XML cannot hold, or -1.</summary>
    public static int IndexOfInvalid(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i])) continue;
            if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i]))
            {
                i++;
                continue;
            }

            return i;
        }

        return -1;
    }

    /// <summary>The text without the characters XML cannot hold.</summary>
    public static string Clean(string text)
    {
        if (IndexOfInvalid(text) < 0) return text;
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i])) sb.Append(text[i]);
            else if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i])) sb.Append(text[i]).Append(text[++i]);
        }

        return sb.ToString();
    }
}
