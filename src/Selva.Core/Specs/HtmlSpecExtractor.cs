using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Selva.Core.Specs;

/// <summary>
/// Pulls (label, value) pairs out of a product page: JSON-LD additionalProperty, table rows
/// (with group headings such as "Fan Support" prefixed to short labels like "Front"),
/// definition lists, label/value div pairs and "Label: value" list items.
/// </summary>
public static partial class HtmlSpecExtractor
{
    public static List<(string Label, string Value)> Extract(string html)
    {
        var pairs = new List<(string, string)>();
        JsonLd(html, pairs);

        var body = ScriptStyle().Replace(html, " ");
        body = Br().Replace(body, "; ");

        string group = "";
        foreach (Match row in Row().Matches(body))
        {
            var cells = Cell().Matches(row.Groups[1].Value).Select(c => Text(c.Groups[1].Value)).Where(c => c.Length > 0).ToList();
            if (cells.Count == 1 && cells[0].Length < 40) { group = cells[0]; continue; }
            if (cells.Count >= 2) Add(pairs, cells[0].Length < 14 && group.Length > 0 ? group + " " + cells[0] : cells[0], cells[1]);
        }
        foreach (Match m in DtDd().Matches(body)) Add(pairs, Text(m.Groups[1].Value), Text(m.Groups[2].Value));
        foreach (Match m in ClassPair().Matches(body)) Add(pairs, Text(m.Groups[1].Value), Text(m.Groups[2].Value));
        foreach (Match m in Li().Matches(body))
        {
            var t = Text(m.Groups[1].Value);
            var i = t.IndexOf(':');
            if (i > 1 && i < 45) Add(pairs, t[..i], t[(i + 1)..]);
        }
        return pairs;
    }

    static void Add(List<(string, string)> pairs, string label, string value)
    {
        label = label.Trim().TrimEnd(':').Trim();
        value = value.Trim().Trim(';').Trim();
        if (label.Length is > 0 and < 80 && value.Length is > 0 and < 300) pairs.Add((label, value));
    }

    static void JsonLd(string html, List<(string, string)> pairs)
    {
        foreach (Match m in LdJson().Matches(html))
        {
            try
            {
                using var doc = JsonDocument.Parse(m.Groups[1].Value);
                Walk(doc.RootElement, pairs);
            }
            catch (JsonException) { }
        }
    }

    static void Walk(JsonElement e, List<(string, string)> pairs)
    {
        if (e.ValueKind == JsonValueKind.Array) { foreach (var x in e.EnumerateArray()) Walk(x, pairs); return; }
        if (e.ValueKind != JsonValueKind.Object) return;
        if (e.TryGetProperty("additionalProperty", out var ap) && ap.ValueKind == JsonValueKind.Array)
            foreach (var p in ap.EnumerateArray())
                if (p.TryGetProperty("name", out var n) && p.TryGetProperty("value", out var v))
                    Add(pairs, n.ToString(), v.ToString());
        foreach (var prop in e.EnumerateObject())
            if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array && prop.Name != "additionalProperty") Walk(prop.Value, pairs);
    }

    static string Text(string html) => Space().Replace(WebUtility.HtmlDecode(Tag().Replace(html, " ")), " ").Trim();

    [GeneratedRegex(@"<(script|style|noscript)\b[^>]*>.*?</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex ScriptStyle();
    [GeneratedRegex(@"<script[^>]*type=""application/ld\+json""[^>]*>(.*?)</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex LdJson();
    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)] private static partial Regex Br();
    [GeneratedRegex(@"<tr\b[^>]*>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex Row();
    [GeneratedRegex(@"<t[hd]\b[^>]*>(.*?)</t[hd]>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex Cell();
    [GeneratedRegex(@"<dt\b[^>]*>(.*?)</dt>\s*<dd\b[^>]*>(.*?)</dd>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex DtDd();
    [GeneratedRegex(@"<(?:div|span|p)\b[^>]*class=""[^""]*(?:label|name|key|title)[^""]*""[^>]*>(.*?)</(?:div|span|p)>\s*<(?:div|span|p)\b[^>]*class=""[^""]*(?:value|data|desc|content)[^""]*""[^>]*>(.*?)</(?:div|span|p)>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex ClassPair();
    [GeneratedRegex(@"<li\b[^>]*>(.*?)</li>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex Li();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Tag();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
}
