namespace Selva.Core.Specs;

public sealed class SpecAlternative
{
    public string Value { get; set; } = "";
    public string Source { get; set; } = "";
    public string? SourceUrl { get; set; }
}

public sealed class SpecField
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string? Value { get; set; }
    public string? Source { get; set; }
    public string? SourceUrl { get; set; }
    /// <summary>Entered by the user. Never overwritten by a lookup.</summary>
    public bool Manual { get; set; }
    /// <summary>Trust of the current value's source: 1 retailer/other, 2 catalog, 3 manufacturer, 100 manual.</summary>
    public int Priority { get; set; }
    public List<SpecAlternative> Alternatives { get; set; } = new();

    public bool IsConflict => string.IsNullOrWhiteSpace(Value) && Alternatives.Count > 1;
    public bool IsMissing => string.IsNullOrWhiteSpace(Value) && !IsConflict;
}

public sealed class ComponentSpec
{
    public string Kind { get; set; } = "";
    public string Model { get; set; } = "";
    public List<string> Aliases { get; set; } = new();
    public string? ProductUrl { get; set; }
    public List<SpecField> Fields { get; set; } = new();

    public SpecField? Field(string key) => Fields.FirstOrDefault(f => f.Key == key);
    public string? Get(string key) => Field(key)?.Value;

    /// <summary>Adds every field the schema expects for this kind, so missing ones show up as blanks to fill.</summary>
    public ComponentSpec EnsureSchema()
    {
        foreach (var (key, label) in SpecSchema.For(Kind))
            if (Field(key) is null) Fields.Add(new SpecField { Key = key, Label = label });
            else Field(key)!.Label = label;
        var order = SpecSchema.For(Kind).Select((x, i) => (x.Key, i)).ToDictionary(x => x.Key, x => x.i);
        Fields = Fields.OrderBy(f => order.TryGetValue(f.Key, out var i) ? i : 999).ToList();
        return this;
    }

    public void SetManual(string key, string? value)
    {
        var f = Field(key) ?? AddField(key);
        if (string.IsNullOrWhiteSpace(value)) { f.Value = null; f.Manual = false; f.Priority = 0; f.Source = null; return; }
        f.Value = value.Trim(); f.Manual = true; f.Priority = 100; f.Source = "manual"; f.SourceUrl = null;
    }

    public void ChooseAlternative(string key, int index)
    {
        var f = Field(key);
        if (f is null || index < 0 || index >= f.Alternatives.Count) return;
        var a = f.Alternatives[index];
        f.Value = a.Value; f.Source = a.Source + " (elegido)"; f.SourceUrl = a.SourceUrl; f.Manual = true; f.Priority = 100;
    }

    SpecField AddField(string key)
    {
        var label = SpecSchema.For(Kind).FirstOrDefault(x => x.Key == key).Label ?? key;
        var f = new SpecField { Key = key, Label = label };
        Fields.Add(f);
        return f;
    }

    public ComponentSpec Clone() => Json.Clone(this);
}

public static class SpecSchema
{
    public static readonly (string Kind, string Label)[] Kinds =
    {
        ("case", "Caja"), ("cooler", "Refrigeración CPU"), ("gpu", "Tarjeta de video"), ("cpu", "Procesador"),
        ("motherboard", "Placa base"), ("fan", "Ventilador"), ("psu", "Fuente de poder"), ("memory", "Memoria"), ("storage", "Almacenamiento"),
    };

    public static string KindLabel(string kind) => Kinds.FirstOrDefault(k => k.Kind == kind).Label ?? kind;

    public static IReadOnlyList<(string Key, string Label)> For(string kind) => kind switch
    {
        "case" => new[]
        {
            ("formato", "Formato"), ("dimensiones", "Dimensiones"), ("material", "Material"), ("placa_soportada", "Placas base"),
            ("fans_frente", "Ventiladores frente"), ("fans_arriba", "Ventiladores arriba"), ("fans_atras", "Ventilador trasero"),
            ("fans_incluidos", "Ventiladores incluidos"), ("radiador_frente", "Radiador frente"), ("radiador_arriba", "Radiador arriba"),
            ("altura_disipador_max", "Disipador máx."), ("largo_gpu_max", "GPU máx."), ("largo_fuente_max", "Fuente máx."),
        },
        "cooler" => new[]
        {
            ("tipo", "Tipo"), ("radiador_dimensiones", "Radiador"), ("ventiladores", "Ventiladores"), ("velocidad_fan", "Velocidad fan"),
            ("flujo_aire", "Flujo de aire"), ("presion_estatica", "Presión estática"), ("ruido", "Ruido"),
            ("conector_fan", "Conector fan"), ("conector_bomba", "Conector bomba"), ("sockets", "Sockets"), ("nota", "Nota"),
        },
        "gpu" => new[] { ("chip", "Chip"), ("memoria", "Memoria de video"), ("largo", "Largo"), ("ventiladores", "Ventiladores"), ("tdp", "Consumo (TDP)"), ("temp_max", "Temperatura máx."), ("driver", "Driver") },
        "cpu" => new[] { ("socket", "Socket"), ("nucleos", "Núcleos / hilos"), ("frecuencia", "Frecuencia"), ("tdp", "TDP"), ("tjmax", "Temperatura máx. (TjMax)") },
        "motherboard" => new[] { ("fabricante", "Fabricante"), ("formato", "Formato"), ("chipset", "Chipset"), ("socket", "Socket"), ("cabezales_fan", "Cabezales de ventilador"), ("super_io", "Chip Super I/O"), ("bios", "BIOS") },
        "memory" => new[] { ("capacidad", "Capacidad"), ("tipo", "Tipo"), ("velocidad", "Velocidad"), ("modulos", "Módulos") },
        "storage" => new[] { ("capacidad", "Capacidad"), ("tipo", "Tipo"), ("interfaz", "Interfaz"), ("unidades", "Unidades") },
        "fan" => new[] { ("tamano", "Tamaño"), ("velocidad", "Velocidad"), ("flujo_aire", "Flujo de aire"), ("presion_estatica", "Presión estática"), ("ruido", "Ruido"), ("conector", "Conector") },
        "psu" => new[] { ("potencia", "Potencia"), ("eficiencia", "Eficiencia"), ("largo", "Largo"), ("modular", "Modular") },
        _ => Array.Empty<(string, string)>(),
    };
}
