using System.Text.RegularExpressions;

namespace Selva.Core.Specs;

/// <summary>
/// Reads the part list a user exports from their own PCPartPicker build (Markdown, Reddit,
/// BBCode or plain text). Only category and product name are taken; specs are then looked up
/// in the catalog and on the manufacturer's site. PCPartPicker pages are never fetched.
/// </summary>
public static partial class PcPartPickerImport
{
    public sealed record Part(string Kind, string Category, string Name, string Model);

    static readonly Dictionary<string, string> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CPU"] = "cpu", ["CPU Cooler"] = "cooler", ["Motherboard"] = "motherboard", ["Memory"] = "memory",
        ["Storage"] = "storage", ["Video Card"] = "gpu", ["Case"] = "case", ["Power Supply"] = "psu", ["Case Fan"] = "fan",
        ["Procesador"] = "cpu", ["Placa base"] = "motherboard", ["Memoria"] = "memory", ["Almacenamiento"] = "storage",
        ["Tarjeta de video"] = "gpu", ["Caja"] = "case", ["Gabinete"] = "case", ["Fuente de poder"] = "psu",
    };

    public static List<Part> Parse(string text)
    {
        var parts = new List<Part>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            string? cat = null, name = null;
            Match m;
            if ((m = Markdown().Match(line)).Success) { cat = m.Groups[1].Value; name = m.Groups[2].Value; }
            else if ((m = BbCode().Match(line)).Success) { cat = m.Groups[1].Value; name = m.Groups[2].Value; }
            else if ((m = Plain().Match(line)).Success) { cat = m.Groups[1].Value; name = m.Groups[2].Value; }
            if (cat is null || name is null) continue;
            cat = cat.Trim().TrimEnd(':').Trim();
            if (!Categories.TryGetValue(cat, out var kind)) continue;
            name = PriceTail().Replace(name, "").Trim();
            parts.Add(new Part(kind, cat, name, CleanModel(kind, name)));
        }
        return parts;
    }

    /// <summary>"Thermaltake H200 TG RGB ATX Mid Tower Case" → "Thermaltake H200 TG RGB".</summary>
    public static string CleanModel(string kind, string name)
    {
        var tails = kind switch
        {
            "case" => new[] { @"\b(E-?ATX|ATX|Micro ATX|MicroATX|Mini ITX|Mini-ITX)\b.*$", @"\b(Mid|Full|Mini) Tower\b.*$", @"\bCase$" },
            "cooler" => new[] { @"\d+(\.\d+)? CFM.*$", @"\b(Liquid )?CPU Cooler$" },
            "gpu" => new[] { @"\bVideo Card$" },
            "fan" => new[] { @"\d+(\.\d+)? CFM.*$", @"\b\d+ ?mm Fans?$" },
            "psu" => new[] { @"\b\d+ ?W\b.*$" },
            _ => Array.Empty<string>()
        };
        foreach (var t in tails) name = Regex.Replace(name, t, "", RegexOptions.IgnoreCase).Trim();
        return name.Trim(' ', '-', ',');
    }

    [GeneratedRegex(@"^\*\*(.+?)\*\*\s*\|\s*\[(.+?)\]\(")] private static partial Regex Markdown();
    [GeneratedRegex(@"^\[b\](.+?)\[/b\]\s*\[url=[^\]]*\](.+?)\[/url\]", RegexOptions.IgnoreCase)] private static partial Regex BbCode();
    [GeneratedRegex(@"^([A-Za-zÁÉÍÓÚáéíóú ]{3,20}):\s+(.+)$")] private static partial Regex Plain();
    [GeneratedRegex(@"\s*\(\s*(\$|€|£|CLP|Purchased).*\)\s*$", RegexOptions.IgnoreCase)] private static partial Regex PriceTail();
}
