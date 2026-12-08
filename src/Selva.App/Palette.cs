using Avalonia.Media.Immutable;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;

namespace Selva.App;

/// <summary>
/// Colour tokens of the "Selva" theme. Every token can be overridden in
/// %AppData%\SelvaTermica\theme.json; the file is created with the defaults on first run.
/// </summary>
public static class Palette
{
    public static readonly Dictionary<string, string> Defaults = new()
    {
        ["Basalto"] = "#110E0D", ["Ceniza"] = "#1B1716", ["Ceniza2"] = "#25201E", ["Linea"] = "#3B3330",
        ["Texto"] = "#EEE8E1", ["Tenue"] = "#ADA39A", ["Lava"] = "#D63C1C", ["Brasa"] = "#FF7040",
        ["Musgo"] = "#0F3424", ["Coigue"] = "#1D5A3A", ["Nalca"] = "#3E8E4E", ["Helecho"] = "#7CBC5A",
        ["Liquen"] = "#C3DD92", ["Pcb"] = "#123A28",
    };

    /// <summary>Temperature scale thresholds in °C: below the first is fern, then lichen, ember, lava.</summary>
    public static double[] Thresholds { get; private set; } = { 50, 65, 80 };

    public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SelvaTermica", "theme.json");

    public static event Action? Changed;

    static readonly Dictionary<string, Color> Current = Defaults.ToDictionary(k => k.Key, k => Color.Parse(k.Value));

    public static Color C(string token) => Current.TryGetValue(token, out var c) ? c : Colors.Magenta;

    public static IBrush B(string token) => new ImmutableSolidColorBrush(C(token));

    public static Color TempColor(double? t) =>
        t is null ? C("Tenue") : t < Thresholds[0] ? C("Helecho") : t < Thresholds[1] ? C("Liquen") : t < Thresholds[2] ? C("Brasa") : C("Lava");

    public sealed class ThemeFile
    {
        public Dictionary<string, string> Colors { get; set; } = new(Defaults);
        public double[] TempThresholds { get; set; } = { 50, 65, 80 };
    }

    public static string Load()
    {
        string msg;
        var tf = new ThemeFile();
        try
        {
            if (File.Exists(FilePath))
            {
                tf = JsonSerializer.Deserialize<ThemeFile>(File.ReadAllText(FilePath), Selva.Core.Json.Options) ?? tf;
                msg = "Tema cargado desde " + FilePath;
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(tf, Selva.Core.Json.Pretty));
                msg = "Tema por defecto guardado en " + FilePath;
            }
        }
        catch (Exception ex) { msg = "No se pudo leer el tema: " + ex.Message; }

        foreach (var (k, v) in tf.Colors)
            if (Defaults.ContainsKey(k) && Color.TryParse(v, out var c)) Current[k] = c;
        if (tf.TempThresholds is { Length: 3 }) Thresholds = tf.TempThresholds.OrderBy(x => x).ToArray();

        if (Application.Current is { } app)
            foreach (var (k, c) in Current)
                app.Resources[k] = new SolidColorBrush(c);
        Changed?.Invoke();
        return msg;
    }
}
