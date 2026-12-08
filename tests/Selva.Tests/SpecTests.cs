using Selva.Core.Config;
using Selva.Core.Specs;
using Xunit;

namespace Selva.Tests;

public class SpecTests
{
    [Fact]
    public void Catalog_has_the_users_case_and_cooler()
    {
        var h200 = SpecCatalog.Builtin.Find("Thermaltake H200 TG RGB ATX Mid Tower Case");
        Assert.NotNull(h200);
        Assert.Equal("case", h200!.Kind);
        Assert.Equal("320 mm", h200.Get("largo_gpu_max"));
        Assert.True(h200.Field("radiador_arriba")!.IsConflict);

        Assert.Equal("Corsair Hydro Series H55", SpecCatalog.Builtin.Find("Corsair H55")!.Model);
        Assert.Equal("Thermaltake H200 TG RGB", SpecCatalog.Builtin.Find("H200 TG RGB")!.Model);
        Assert.Null(SpecCatalog.Builtin.Find("Lian Li O11 Dynamic"));
    }

    [Fact]
    public void Case_layout_is_read_from_the_spec()
    {
        var l = CaseLayout.FromSpec(SpecCatalog.Builtin.Find("Thermaltake H200 TG RGB"));
        Assert.Equal((3, 120, 2, 120, 1, 120), (l.FrontSlots, l.FrontSize, l.TopSlots, l.TopSize, l.RearSlots, l.RearSize));
    }

    [Fact]
    public void Merge_respects_manual_priority_and_flags_conflicts()
    {
        var spec = new ComponentSpec { Kind = "case", Model = "X" }.EnsureSchema();
        spec.SetManual("material", "Acero");
        SpecMerger.Merge(spec, new Dictionary<string, string> { ["material"] = "SPCC", ["largo_gpu_max"] = "320 mm" }, "tienda", null, SpecPriority.Other);
        Assert.Equal("Acero", spec.Get("material"));
        Assert.Equal("320 mm", spec.Get("largo_gpu_max"));

        // A manufacturer outranks a shop; the shop value stays as an alternative.
        SpecMerger.Merge(spec, new Dictionary<string, string> { ["largo_gpu_max"] = "310 mm" }, "fabricante", null, SpecPriority.Manufacturer);
        Assert.Equal("310 mm", spec.Get("largo_gpu_max"));
        Assert.Single(spec.Field("largo_gpu_max")!.Alternatives);

        // Two equally trusted sources that disagree become a conflict.
        SpecMerger.Merge(spec, new Dictionary<string, string> { ["largo_gpu_max"] = "300 mm" }, "fabricante 2", null, SpecPriority.Manufacturer);
        Assert.True(spec.Field("largo_gpu_max")!.IsConflict);

        // Same value written differently is a confirmation, not a conflict.
        var r = SpecMerger.Merge(spec, new Dictionary<string, string> { ["material"] = "acero " }, "otra", null, SpecPriority.Manufacturer);
        Assert.Equal(1, r.Confirmed);

        spec.ChooseAlternative("largo_gpu_max", spec.Field("largo_gpu_max")!.Alternatives.FindIndex(a => a.Value == "300 mm"));
        Assert.Equal("300 mm", spec.Get("largo_gpu_max"));
        Assert.True(spec.Field("largo_gpu_max")!.Manual);
    }

    [Theory]
    [InlineData("case", "Fan Support Front", "fans_frente")]
    [InlineData("case", "Radiator Support Top", "radiador_arriba")]
    [InlineData("case", "VGA Length", "largo_gpu_max")]
    [InlineData("case", "CPU Cooler Height Limitation", "altura_disipador_max")]
    [InlineData("case", "Dimension (H x W x D)", "dimensiones")]
    [InlineData("case", "Case Type", "formato")]
    [InlineData("case", "Prototype", null)]
    [InlineData("cooler", "Radiator Dimensions", "radiador_dimensiones")]
    [InlineData("cooler", "Fan Speed", "velocidad_fan")]
    [InlineData("cooler", "Fan Airflow", "flujo_aire")]
    public void Field_map(string kind, string label, string? key) => Assert.Equal(key, SpecFieldMap.Map(kind, label));

    const string ThermaltakeLikePage = """
        <html><head><script type="application/ld+json">
        {"@type":"Product","name":"H200 TG RGB","additionalProperty":[{"@type":"PropertyValue","name":"Material","value":"SPCC"}]}
        </script><style>.x{}</style></head><body>
        <table>
          <tr><th colspan="2">Fan Support</th></tr>
          <tr><td>Front</td><td>3 x 120mm,<br>2 x 140mm</td></tr>
          <tr><td>Top</td><td>2 x 120mm</td></tr>
          <tr><td>Rear</td><td>1 x 120mm</td></tr>
          <tr><th>Radiator Support</th></tr>
          <tr><td>Front</td><td>1 x 240mm, 1 x 280mm</td></tr>
          <tr><td>VGA length</td><td>320mm</td></tr>
        </table>
        <dl><dt>CPU cooler height limitation</dt><dd>180mm</dd></dl>
        <ul><li><b>PSU length:</b> 220 mm</li></ul>
        </body></html>
        """;

    [Fact]
    public void Extracts_a_manufacturer_spec_table()
    {
        var r = SpecFetcher.FromHtml("case", ThermaltakeLikePage, "thermaltake.com", SpecPriority.Manufacturer);
        Assert.True(r.Ok);
        Assert.Equal("3 x 120mm,; 2 x 140mm", r.Fields["fans_frente"]);
        Assert.Equal("2 x 120mm", r.Fields["fans_arriba"]);
        Assert.Equal("1 x 120mm", r.Fields["fans_atras"]);
        Assert.Equal("1 x 240mm, 1 x 280mm", r.Fields["radiador_frente"]);
        Assert.Equal("320mm", r.Fields["largo_gpu_max"]);
        Assert.Equal("180mm", r.Fields["altura_disipador_max"]);
        Assert.Equal("220 mm", r.Fields["largo_fuente_max"]);
        Assert.Equal("SPCC", r.Fields["material"]);
    }

    [Fact]
    public void Imports_a_pcpartpicker_export_without_fetching_it()
    {
        var md = """
            [PCPartPicker Part List](https://pcpartpicker.com/list/abc)

            Type|Item|Price
            :----|:----|:----
            **CPU** | [AMD Ryzen 5 5600X 3.7 GHz 6-Core Processor](https://pcpartpicker.com/product/x) | $150.00 @ Amazon
            **CPU Cooler** | [Corsair H55 57 CFM Liquid CPU Cooler](https://pcpartpicker.com/product/y) | Purchased For $60.00
            **Case** | [Thermaltake H200 TG RGB ATX Mid Tower Case](https://pcpartpicker.com/product/z) | -
            **Video Card** | [Asus GeForce GTX 970 4 GB STRIX Video Card](https://pcpartpicker.com/product/w) | -
            """;
        var parts = PcPartPickerImport.Parse(md);
        Assert.Equal(4, parts.Count);
        Assert.Equal("Thermaltake H200 TG RGB", parts.Single(p => p.Kind == "case").Model);
        Assert.Equal("Corsair H55", parts.Single(p => p.Kind == "cooler").Model);
        Assert.Equal("Asus GeForce GTX 970 4 GB STRIX", parts.Single(p => p.Kind == "gpu").Model);

        var plain = PcPartPickerImport.Parse("Case: Thermaltake H200 TG RGB ATX Mid Tower Case  ($59.99 @ Newegg)\nTotal: $59.99");
        Assert.Equal("Thermaltake H200 TG RGB", Assert.Single(plain).Model);
    }

    [Fact]
    public async Task Refuses_to_scrape_pcpartpicker()
    {
        var r = await new SpecFetcher(new HttpClient(new NoNetwork())).FetchAsync("case", "https://pcpartpicker.com/product/abc");
        Assert.False(r.Ok);
        Assert.Contains("PCPartPicker", r.Message);
    }

    [Fact]
    public void Classifies_sources()
    {
        Assert.Equal(SpecPriority.Manufacturer, SpecFetcher.Classify(new Uri("https://www.thermaltake.com/h200.html")).Priority);
        Assert.Equal(SpecPriority.Manufacturer, SpecFetcher.Classify(new Uri("https://latam.thermaltake.com/h200.html")).Priority);
        Assert.Equal(SpecPriority.Other, SpecFetcher.Classify(new Uri("https://www.newegg.com/p/1")).Priority);
    }

    [Fact]
    public void Default_build_matches_the_users_pc()
    {
        var cfg = DefaultBuild.Create().Sanitize();
        // Radiator fan in the upper front slot, one front intake below, two roof exhausts, no rear fan.
        Assert.Single(cfg.Fans, f => f.Role == Selva.Core.FanRole.Front && f.Position == "front-3");
        Assert.Equal(2, cfg.Fans.Count(f => f.Role == Selva.Core.FanRole.Top));
        Assert.DoesNotContain(cfg.Fans, f => f.Role == Selva.Core.FanRole.Rear);
        Assert.Single(cfg.Fans, f => f.Role == Selva.Core.FanRole.RadiatorFan && f.Position == "front-1");
        Assert.Single(cfg.Fans, f => f.Role == Selva.Core.FanRole.Pump);
        Assert.Contains(cfg.Components, c => c.Model == "Thermaltake H200 TG RGB");
        Assert.Contains(cfg.Components, c => c.Model == "Corsair Hydro Series H55");
    }

    sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => throw new InvalidOperationException("network used");
    }
}
