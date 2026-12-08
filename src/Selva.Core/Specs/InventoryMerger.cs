using System.Text.RegularExpressions;

namespace Selva.Core.Specs;

/// <summary>
/// Folds the components the PC reports about itself into the user's list. A detected part fills
/// the component it matches ("gtx 970" matches "NVIDIA GeForce GTX 970") or is added; what the user
/// typed by hand always wins. Cases, coolers and fans are not detectable and are left alone.
/// </summary>
public static class InventoryMerger
{
    public const string Source = "Detectado en este PC";

    public sealed record Result(int Added, int Updated, int Fields);

    static readonly string[] Single = { "cpu", "motherboard" };

    public static Result Merge(List<ComponentSpec> components, IEnumerable<DetectedPart> detected, SpecCatalog? catalog = null)
    {
        int added = 0, updated = 0, fields = 0;
        var claimed = new HashSet<ComponentSpec>(ReferenceEqualityComparer.Instance);
        foreach (var part in detected)
        {
            if (string.IsNullOrWhiteSpace(part.Model)) continue;
            var same = components.Where(c => c.Kind == part.Kind && !claimed.Contains(c)).ToList();
            var spec = same.FirstOrDefault(c => Matches(c, part.Model))
                       ?? (Single.Contains(part.Kind) ? same.FirstOrDefault() : null);
            if (spec is null)
            {
                spec = catalog?.Find(part.Model, part.Kind) ?? new ComponentSpec { Kind = part.Kind };
                spec.Model = part.Model;
                spec.EnsureSchema();
                components.Add(spec);
                added++;
            }
            else
            {
                if (spec.Model != part.Model)
                {
                    if (!string.IsNullOrWhiteSpace(spec.Model) && !spec.Aliases.Contains(spec.Model)) spec.Aliases.Add(spec.Model);
                    spec.Model = part.Model;
                }
                if (catalog?.Find(part.Model, part.Kind) is { } hit)
                    foreach (var g in hit.Fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)).GroupBy(f => f.Source ?? "catálogo"))
                        SpecMerger.Merge(spec, g.Select(f => new KeyValuePair<string, string>(f.Key, f.Value!)), g.Key, g.First().SourceUrl, Math.Max(SpecPriority.Catalog, g.First().Priority));
                updated++;
            }
            claimed.Add(spec);
            var r = SpecMerger.Merge(spec, part.Fields, Source, null, SpecPriority.Detected);
            fields += r.Added;
        }
        return new Result(added, updated, fields);
    }

    /// <summary>Every word the user typed appears in the detected name, so "gtx 970" is the GTX 970.</summary>
    static bool Matches(ComponentSpec c, string detected)
    {
        var d = Tokens(detected);
        return c.Aliases.Prepend(c.Model).Any(name => Tokens(name) is { Count: > 0 } t && t.All(d.Contains));
    }

    static HashSet<string> Tokens(string s) =>
        Regex.Split(s.ToLowerInvariant(), @"[^a-z0-9]+").Where(x => x.Length > 0).ToHashSet();
}
