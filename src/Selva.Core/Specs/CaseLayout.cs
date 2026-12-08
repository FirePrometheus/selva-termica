using System.Text.RegularExpressions;

namespace Selva.Core.Specs;

/// <summary>Fan mounting positions of a case, read from its spec ("3 × 120 mm o 2 × 140 mm" → 3 slots of 120 mm).</summary>
public sealed record CaseLayout(int FrontSlots, int FrontSize, int TopSlots, int TopSize, int RearSlots, int RearSize, string Name)
{
    public static CaseLayout Default { get; } = new(3, 120, 2, 120, 1, 120, "Caja genérica");

    public static CaseLayout FromSpec(ComponentSpec? spec)
    {
        if (spec is null || spec.Kind != "case") return Default;
        var (fs, fz) = Parse(spec.Get("fans_frente"), 3);
        var (ts, tz) = Parse(spec.Get("fans_arriba"), 2);
        var (rs, rz) = Parse(spec.Get("fans_atras"), 1);
        return new(fs, fz, ts, tz, rs, rz, spec.Model);
    }

    /// <summary>Takes the first "N × S mm" option; the most slots is what gets drawn.</summary>
    static (int count, int size) Parse(string? text, int fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return (fallback, 120);
        var m = Regex.Match(text, @"(\d+)\s*[x×]\s*(\d{2,3})");
        if (m.Success) return (Math.Clamp(int.Parse(m.Groups[1].Value), 0, 4), int.Parse(m.Groups[2].Value));
        m = Regex.Match(text, @"(\d{2,3})\s*mm");
        return m.Success ? (1, int.Parse(m.Groups[1].Value)) : (fallback, 120);
    }
}
