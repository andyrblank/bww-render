using System.Collections;
using System.Globalization;
using System.Text;

namespace BwwRender.Cli;

/// <summary>A JSON object that keeps the order its keys were added in.</summary>
internal sealed class JsonObject : IEnumerable<KeyValuePair<string, object?>>
{
    private readonly List<KeyValuePair<string, object?>> _items = [];

    public void Add(string key, object? value) => _items.Add(new(key, value));

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// Writes JSON the way Python's <c>json.dumps(value, indent=2, ensure_ascii=False)</c> does (two-space indent, one item
/// per line, <c>"key": value</c>, empty containers as <c>[]</c> and <c>{}</c>, non-ASCII text as it is), so the token
/// tables stay byte-identical to the file the spec repository publishes. Values: <see cref="JsonObject"/>, lists,
/// strings, booleans, integers and null.
/// </summary>
internal static class PrettyJson
{
    public static string Write(object? value)
    {
        var sb = new StringBuilder();
        Append(sb, value, 0);
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, object? value, int depth)
    {
        switch (value)
        {
            case null:
                sb.Append("null");
                break;
            case string s:
                AppendString(sb, s);
                break;
            case bool b:
                sb.Append(b ? "true" : "false");
                break;
            case int or long:
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                break;
            case JsonObject o:
                var members = o.ToList();
                if (members.Count == 0)
                {
                    sb.Append("{}");
                    break;
                }

                sb.Append("{\n");
                for (var i = 0; i < members.Count; i++)
                {
                    sb.Append(' ', (depth + 1) * 2);
                    AppendString(sb, members[i].Key);
                    sb.Append(": ");
                    Append(sb, members[i].Value, depth + 1);
                    sb.Append(i < members.Count - 1 ? ",\n" : "\n");
                }

                sb.Append(' ', depth * 2).Append('}');
                break;
            case IEnumerable list:
                var items = list.Cast<object?>().ToList();
                if (items.Count == 0)
                {
                    sb.Append("[]");
                    break;
                }

                sb.Append("[\n");
                for (var i = 0; i < items.Count; i++)
                {
                    sb.Append(' ', (depth + 1) * 2);
                    Append(sb, items[i], depth + 1);
                    sb.Append(i < items.Count - 1 ? ",\n" : "\n");
                }

                sb.Append(' ', depth * 2).Append(']');
                break;
            default:
                throw new NotSupportedException($"Cannot write a {value.GetType().Name} as JSON.");
        }
    }

    private static void AppendString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case < ' ': sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); break;
                default: sb.Append(c); break;
            }
        }

        sb.Append('"');
    }
}
