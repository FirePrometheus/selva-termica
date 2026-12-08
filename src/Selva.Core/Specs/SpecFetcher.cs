using System.Net;

namespace Selva.Core.Specs;

/// <summary>
/// Downloads one product page the user chose and maps its spec table. Pages from manufacturers
/// count as trusted; anything else (shops, reviews) as a secondary source.
/// </summary>
public sealed class SpecFetcher
{
    static readonly string[] Manufacturers =
    {
        "thermaltake", "corsair", "lian-li", "lianli", "nzxt", "noctua", "bequiet", "be-quiet", "coolermaster", "fractal-design",
        "fractal", "phanteks", "arctic", "deepcool", "asus", "msi", "gigabyte", "asrock", "nvidia", "amd", "intel", "evga",
        "zotac", "sapphiretech", "seasonic", "cougar", "montechpc", "kingston", "crucial", "samsung", "westerndigital", "seagate",
    };

    /// <summary>Sites whose terms forbid automated collection of their listings.</summary>
    static readonly string[] Refused = { "pcpartpicker.com" };

    readonly HttpClient _http;

    public SpecFetcher(HttpClient? http = null)
    {
        _http = http ?? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) SelvaTermica/0.1");
    }

    public sealed record FetchResult(bool Ok, string Message, string Source, int Priority, Dictionary<string, string> Fields, int RawPairs);

    public static bool IsRefused(Uri url) => Refused.Any(r => url.Host.Equals(r, StringComparison.OrdinalIgnoreCase) || url.Host.EndsWith("." + r, StringComparison.OrdinalIgnoreCase));

    public static (string Source, int Priority) Classify(Uri url)
    {
        var host = url.Host.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
        var isMaker = Manufacturers.Any(m => host.Split('.').Any(part => part == m) || host.StartsWith(m + "."));
        return (host, isMaker ? SpecPriority.Manufacturer : SpecPriority.Other);
    }

    public async Task<FetchResult> FetchAsync(string kind, string urlText, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(urlText.Trim(), UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            return new(false, "La dirección no es un enlace web válido.", "", 0, new(), 0);
        if (IsRefused(url))
            return new(false, "PCPartPicker no permite la recolección automática de sus fichas. Importa tu lista exportada o completa a mano.", url.Host, 0, new(), 0);
        var (source, priority) = Classify(url);
        try
        {
            using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) return new(false, $"El sitio respondió {(int)resp.StatusCode}.", source, priority, new(), 0);
            var html = await ReadCapped(resp, 4 * 1024 * 1024, ct);
            return FromHtml(kind, html, source, priority);
        }
        catch (TaskCanceledException) { return new(false, "El sitio tardó demasiado en responder.", source, priority, new(), 0); }
        catch (HttpRequestException ex) { return new(false, "No se pudo descargar la página: " + ex.Message, source, priority, new(), 0); }
    }

    public static FetchResult FromHtml(string kind, string html, string source, int priority)
    {
        var pairs = HtmlSpecExtractor.Extract(html);
        var fields = SpecFieldMap.MapAll(kind, pairs);
        var msg = fields.Count == 0
            ? $"Se leyeron {pairs.Count} datos, pero ninguno coincide con los campos de este componente."
            : $"{fields.Count} campos encontrados en {source}.";
        return new(fields.Count > 0, msg, source, priority, fields, pairs.Count);
    }

    static async Task<string> ReadCapped(HttpResponseMessage resp, int max, CancellationToken ct)
    {
        await using var s = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = await s.ReadAsync(buf, ct)) > 0 && ms.Length < max) ms.Write(buf, 0, n);
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>Pages to open in the browser so the user can find the product page.</summary>
    public static List<(string Label, string Url)> SearchLinks(string model)
    {
        var q = Uri.EscapeDataString(model);
        var brand = model.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant() ?? "";
        var links = new List<(string, string)>();
        var maker = brand switch
        {
            "thermaltake" => "https://www.thermaltake.com/catalogsearch/result/?q=" + q,
            "corsair" => "https://www.corsair.com/us/en/search?query=" + q,
            "nzxt" => "https://nzxt.com/search?q=" + q,
            "noctua" => "https://noctua.at/en/search?q=" + q,
            "lian" or "lian-li" => "https://lian-li.com/?s=" + q,
            "cooler" or "coolermaster" => "https://www.coolermaster.com/en-global/search/?keyword=" + q,
            "asus" => "https://www.asus.com/searchresult?searchType=products&searchKey=" + q,
            "msi" => "https://www.msi.com/search/" + q,
            "gigabyte" => "https://www.gigabyte.com/Search?kw=" + q,
            _ => null
        };
        if (maker is not null) links.Add(("Sitio del fabricante", maker));
        links.Add(("Búsqueda web", "https://duckduckgo.com/?q=" + Uri.EscapeDataString(model + " specifications")));
        links.Add(("Ficha en PCPartPicker (para leer tú)", "https://pcpartpicker.com/search/?q=" + q));
        return links;
    }
}
