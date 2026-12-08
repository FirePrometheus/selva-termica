using System.Text.RegularExpressions;

namespace Selva.Core.Specs;

public static class SpecPriority
{
    public const int Other = 1, Catalog = 2, Manufacturer = 3, Detected = 4, Manual = 100;
}

/// <summary>
/// Folds values found by a lookup into a spec. Manual values always win; a more trusted source
/// replaces a less trusted one (keeping the old value as an alternative); two equally trusted
/// sources that disagree become a conflict the user resolves.
/// </summary>
public static class SpecMerger
{
    public sealed record Result(int Added, int Confirmed, int Conflicts, int Kept);

    public static Result Merge(ComponentSpec spec, IEnumerable<KeyValuePair<string, string>> found, string source, string? url, int priority)
    {
        int added = 0, confirmed = 0, conflicts = 0, kept = 0;
        spec.EnsureSchema();
        foreach (var (key, raw) in found)
        {
            var value = raw.Trim();
            if (value.Length == 0) continue;
            var f = spec.Field(key);
            if (f is null) { f = new SpecField { Key = key, Label = key }; spec.Fields.Add(f); }
            var alt = new SpecAlternative { Value = value, Source = source, SourceUrl = url };

            if (f.Value is not null && Same(f.Value, value)) { confirmed++; f.Priority = Math.Max(f.Priority, priority); continue; }
            if (f.Manual)
            {
                AddAlt(f, alt); kept++;
                continue;
            }
            if (f.IsConflict)
            {
                AddAlt(f, alt);
                continue;
            }
            if (string.IsNullOrWhiteSpace(f.Value))
            {
                f.Value = value; f.Source = source; f.SourceUrl = url; f.Priority = priority; added++;
                continue;
            }
            if (priority > f.Priority)
            {
                AddAlt(f, new SpecAlternative { Value = f.Value, Source = f.Source ?? "", SourceUrl = f.SourceUrl });
                f.Value = value; f.Source = source; f.SourceUrl = url; f.Priority = priority; added++;
            }
            else if (priority < f.Priority) { AddAlt(f, alt); kept++; }
            else
            {
                AddAlt(f, new SpecAlternative { Value = f.Value, Source = f.Source ?? "", SourceUrl = f.SourceUrl });
                AddAlt(f, alt);
                f.Value = null; f.Source = null; f.SourceUrl = null; conflicts++;
            }
        }
        return new Result(added, confirmed, conflicts, kept);
    }

    static void AddAlt(SpecField f, SpecAlternative a)
    {
        if (!f.Alternatives.Any(x => Same(x.Value, a.Value) && x.Source == a.Source)) f.Alternatives.Add(a);
    }

    /// <summary>"240mm" equals "240 mm", "3 x 120 mm" equals "3 × 120mm".</summary>
    public static bool Same(string a, string b) => Norm(a) == Norm(b);

    static string Norm(string s) => Regex.Replace(s.ToLowerInvariant().Replace('×', 'x').Replace(',', '.'), @"\s+", "");
}
