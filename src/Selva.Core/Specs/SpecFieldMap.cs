namespace Selva.Core.Specs;

/// <summary>
/// Maps the labels manufacturers and shops print on spec sheets (English or Spanish) to field keys.
/// Rules are checked in order; each rule needs all of <c>all</c> and at least one of <c>any</c>.
/// </summary>
public static class SpecFieldMap
{
    sealed record Rule(string Key, string[] All, string[] Any);

    static Rule R(string key, string[] all, params string[] any) => new(key, all, any);
    static readonly string[] None = Array.Empty<string>();

    static readonly Dictionary<string, Rule[]> Rules = new()
    {
        ["case"] = new[]
        {
            R("radiador_frente", new[] { "radiator" }, "front", "frente", "frontal"),
            R("radiador_frente", new[] { "radiador" }, "front", "frente", "frontal"),
            R("radiador_arriba", new[] { "radiator" }, "top", "arriba", "superior"),
            R("radiador_arriba", new[] { "radiador" }, "top", "arriba", "superior"),
            R("fans_incluidos", None, "included fan", "fans included", "fan included", "pre-installed", "preinstalled", "ventiladores incluidos", "fan (included)"),
            R("fans_frente", None, "fan support front", "front fan", "front (fan)", "fan front", "ventiladores frente", "ventilador frontal"),
            R("fans_arriba", None, "fan support top", "top fan", "top (fan)", "fan top", "ventiladores arriba", "ventilador superior"),
            R("fans_atras", None, "fan support rear", "rear fan", "rear (fan)", "fan rear", "ventilador trasero"),
            R("altura_disipador_max", new[] { "cooler" }, "height", "clearance", "limitation", "max"),
            R("altura_disipador_max", None, "altura del disipador", "disipador máx"),
            R("largo_gpu_max", None, "vga length", "gpu length", "graphics card length", "vga card length", "video card length", "vga limitation", "gpu limitation", "largo de gpu"),
            R("largo_fuente_max", None, "psu length", "power supply length", "psu limitation", "largo de fuente"),
            R("placa_soportada", None, "motherboard support", "motherboard compatibility", "motherboard form factor", "supported motherboard", "placa base", "motherboard"),
            R("dimensiones", None, "dimension", "dimensiones", "size (h x w x d)"),
            R("formato", None, "case type", "chassis type", "tipo de gabinete", "formato", "form factor", "type"),
            R("material", None, "material"),
        },
        ["cooler"] = new[]
        {
            R("radiador_dimensiones", None, "radiator dimension", "radiator size", "dimensiones del radiador", "radiador"),
            R("velocidad_fan", new[] { "fan" }, "speed", "rpm"),
            R("flujo_aire", None, "airflow", "air flow", "flujo"),
            R("presion_estatica", None, "static pressure", "presión", "presion"),
            R("ruido", None, "noise", "acoustic", "ruido", "sound"),
            R("conector_bomba", new[] { "pump" }, "connector", "power", "conector"),
            R("conector_fan", new[] { "fan" }, "connector", "conector"),
            R("ventiladores", None, "fan dimension", "fan size", "fan(s)", "fans", "ventilador"),
            R("sockets", None, "socket", "compatibility", "compatibilidad"),
            R("tipo", None, "cooler type", "type", "tipo"),
        },
        ["gpu"] = new[]
        {
            R("largo", None, "length", "card length", "largo", "dimension"),
            R("tdp", None, "tdp", "board power", "power consumption", "consumo"),
            R("chip", None, "gpu", "chipset", "chip"),
            R("ventiladores", None, "fan", "cooling"),
            R("temp_max", None, "max temp", "maximum gpu temperature", "temperatura"),
        },
        ["cpu"] = new[]
        {
            R("socket", None, "socket"),
            R("nucleos", None, "cores", "núcleos", "threads"),
            R("tdp", None, "tdp", "default tdp", "thermal design power"),
            R("tjmax", None, "tjmax", "max. operating temperature", "max operating temp", "tcase"),
        },
        ["motherboard"] = new[]
        {
            R("formato", None, "form factor", "formato"),
            R("chipset", None, "chipset"),
            R("socket", None, "socket", "cpu"),
            R("cabezales_fan", None, "fan header", "fan connector", "cooling", "cabezales"),
        },
        ["fan"] = new[]
        {
            R("tamano", None, "fan size", "dimension", "size", "tamaño"),
            R("velocidad", None, "speed", "rpm", "velocidad"),
            R("flujo_aire", None, "airflow", "air flow", "flujo"),
            R("presion_estatica", None, "static pressure", "presión", "presion"),
            R("ruido", None, "noise", "acoustic", "ruido"),
            R("conector", None, "connector", "conector"),
        },
        ["psu"] = new[]
        {
            R("potencia", None, "wattage", "max output", "continuous power", "potencia"),
            R("eficiencia", None, "80 plus", "efficiency", "eficiencia"),
            R("largo", None, "dimension", "length", "largo"),
            R("modular", None, "modular"),
        },
    };

    public static string? Map(string kind, string label)
    {
        if (!Rules.TryGetValue(kind, out var rules)) return null;
        var l = " " + label.ToLowerInvariant().Replace('_', ' ').Trim() + " ";
        foreach (var r in rules)
        {
            if (r.All.Any(a => !Has(l, a))) continue;
            if (r.Any.Length == 0 || r.Any.Any(a => Has(l, a)))
                return r.Key;
        }
        return null;
    }

    /// <summary>Substring match that must start at a word boundary ("type" matches "case type", not "prototype").</summary>
    static bool Has(string text, string term)
    {
        for (int i = text.IndexOf(term, StringComparison.Ordinal); i >= 0; i = text.IndexOf(term, i + 1, StringComparison.Ordinal))
            if (i == 0 || !char.IsLetterOrDigit(text[i - 1])) return true;
        return false;
    }

    /// <summary>Maps raw (label, value) pairs; the first value found for a key wins.</summary>
    public static Dictionary<string, string> MapAll(string kind, IEnumerable<(string Label, string Value)> pairs)
    {
        var d = new Dictionary<string, string>();
        foreach (var (label, value) in pairs)
            if (Map(kind, label) is { } key && !d.ContainsKey(key) && !string.IsNullOrWhiteSpace(value) && value.Length < 300)
                d[key] = value;
        return d;
    }
}
