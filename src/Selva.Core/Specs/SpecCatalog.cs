using System.Text.Json;
using System.Text.RegularExpressions;

namespace Selva.Core.Specs;

/// <summary>
/// Component sheets that need no network: the bundled catalog plus any JSON files the user
/// drops in %AppData%\SelvaTermica\catalog. Matching ignores case, punctuation and word order.
/// </summary>
public sealed class SpecCatalog
{
    readonly List<ComponentSpec> _items = new();
    public IReadOnlyList<ComponentSpec> Items => _items;

    public static SpecCatalog Builtin { get; } = LoadBuiltin();

    public static string UserFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SelvaTermica", "catalog");

    static SpecCatalog LoadBuiltin()
    {
        var c = new SpecCatalog();
        using var s = typeof(SpecCatalog).Assembly.GetManifestResourceStream("Selva.Core.catalog.json")!;
        c._items.AddRange(JsonSerializer.Deserialize<List<ComponentSpec>>(s, Json.Options)!);
        return c;
    }

    public static SpecCatalog WithUserFolder(string? folder = null)
    {
        var c = new SpecCatalog();
        c._items.AddRange(Builtin._items);
        folder ??= UserFolder;
        if (Directory.Exists(folder))
            foreach (var f in Directory.EnumerateFiles(folder, "*.json"))
            {
                try
                {
                    var txt = File.ReadAllText(f).TrimStart();
                    if (txt.StartsWith('[')) c._items.AddRange(JsonSerializer.Deserialize<List<ComponentSpec>>(txt, Json.Options)!);
                    else c._items.Add(JsonSerializer.Deserialize<ComponentSpec>(txt, Json.Options)!);
                }
                catch (JsonException) { }
            }
        return c;
    }

    /// <summary>Returns a copy of the best match, or null. All tokens of the catalog name (or an alias) must appear in the query.</summary>
    public ComponentSpec? Find(string query, string? kind = null)
    {
        var q = Tokens(query);
        ComponentSpec? best = null; int bestScore = 0;
        foreach (var item in _items)
        {
            if (kind is not null && item.Kind != kind) continue;
            foreach (var name in item.Aliases.Prepend(item.Model))
            {
                var t = Tokens(name);
                if (t.Count == 0) continue;
                int hit = t.Count(q.Contains);
                // Allow the query to omit brand words ("H200 TG RGB" finds "Thermaltake H200 TG RGB").
                bool ok = hit == t.Count || (hit >= Math.Max(2, t.Count - 1) && t.Skip(1).All(q.Contains));
                if (ok && hit > bestScore) { best = item; bestScore = hit; }
            }
        }
        return best?.Clone().EnsureSchema();
    }

    static HashSet<string> Tokens(string s) =>
        Regex.Split(s.ToLowerInvariant(), @"[^a-z0-9]+").Where(x => x.Length > 0).ToHashSet();
}
