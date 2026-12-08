using Avalonia.Media.Immutable;
using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Selva.Core.Specs;

namespace Selva.App.ViewModels;

public sealed partial class ComponentViewModel : ObservableObject
{
    readonly MainViewModel _owner;
    public ComponentSpec Spec { get; }

    public ComponentViewModel(MainViewModel owner, ComponentSpec spec)
    {
        _owner = owner;
        Spec = spec.EnsureSchema();
        Rebuild();
    }

    public string KindLabel => SpecSchema.KindLabel(Spec.Kind);
    public string Model
    {
        get => Spec.Model;
        set { if (Spec.Model == value) return; Spec.Model = value; OnPropertyChanged(); _owner.ComponentsChanged(); RefreshLinks(); }
    }

    public string Summary
    {
        get
        {
            int missing = Spec.Fields.Count(f => f.IsMissing), conflicts = Spec.Fields.Count(f => f.IsConflict);
            if (conflicts > 0) return $"{conflicts} conflicto{(conflicts > 1 ? "s" : "")} · {missing} por completar";
            return missing == 0 ? "ficha completa" : $"{missing} por completar";
        }
    }

    public ObservableCollection<SpecFieldViewModel> Fields { get; } = new();
    public ObservableCollection<LinkOption> Links { get; } = new();

    [ObservableProperty] private string _url = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _busy;

    void Rebuild()
    {
        Fields.Clear();
        foreach (var f in Spec.Fields) Fields.Add(new SpecFieldViewModel(this, f));
        RefreshLinks();
        OnPropertyChanged(nameof(Summary));
    }

    void RefreshLinks()
    {
        Links.Clear();
        foreach (var (label, url) in SpecFetcher.SearchLinks(Spec.Model)) Links.Add(new LinkOption(label, url));
        if (Spec.ProductUrl is { } p) Links.Insert(0, new LinkOption("Página del producto", p));
    }

    internal void FieldEdited()
    {
        OnPropertyChanged(nameof(Summary));
        _owner.ComponentsChanged();
    }

    internal void Reload() { Rebuild(); _owner.ComponentsChanged(); }

    [RelayCommand]
    void FindInCatalog()
    {
        var hit = _owner.Catalog.Find(Spec.Model, Spec.Kind);
        if (hit is null) { Message = "No está en el catálogo local. Abre la búsqueda en el sitio del fabricante, pega el enlace de la ficha y pulsa «Leer ficha»."; return; }
        var found = hit.Fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)).GroupBy(f => f.Source ?? "catálogo");
        int added = 0, conflicts = 0;
        foreach (var g in found)
        {
            var r = SpecMerger.Merge(Spec, g.Select(f => new KeyValuePair<string, string>(f.Key, f.Value!)), g.Key, g.First().SourceUrl, Math.Max(SpecPriority.Catalog, g.First().Priority));
            added += r.Added; conflicts += r.Conflicts;
        }
        foreach (var f in hit.Fields.Where(f => f.IsConflict))
        {
            var mine = Spec.Field(f.Key);
            if (mine is { Manual: false } && string.IsNullOrWhiteSpace(mine.Value)) { mine.Alternatives = f.Alternatives; conflicts++; }
        }
        Spec.ProductUrl ??= hit.ProductUrl;
        if (Spec.Model != hit.Model && Spec.Aliases.Count == 0) Spec.Aliases.Add(hit.Model);
        Reload();
        Message = $"Catálogo: {added} campos completados" + (conflicts > 0 ? $", {conflicts} con fuentes en desacuerdo para que elijas." : ".");
    }

    [RelayCommand]
    async Task FetchUrl()
    {
        if (string.IsNullOrWhiteSpace(Url)) { Message = "Pega primero el enlace de la ficha del producto."; return; }
        Busy = true; Message = "Leyendo la ficha…";
        try
        {
            var r = await _owner.Fetcher.FetchAsync(Spec.Kind, Url);
            if (!r.Ok) { Message = r.Message; return; }
            var m = SpecMerger.Merge(Spec, r.Fields, r.Source, Url.Trim(), r.Priority);
            Spec.ProductUrl ??= Url.Trim();
            Reload();
            Message = $"{r.Message} {m.Added} nuevos, {m.Confirmed} confirmados" + (m.Conflicts > 0 ? $", {m.Conflicts} en conflicto." : ".") +
                      (r.Priority < SpecPriority.Manufacturer ? " Fuente secundaria: no reemplaza datos del fabricante." : "");
        }
        finally { Busy = false; }
    }

    [RelayCommand] Task Open(string url) => _owner.OpenUrlAsync(url);

    [RelayCommand] void Remove() => _owner.RemoveComponent(this);
}

public sealed partial class SpecFieldViewModel : ObservableObject
{
    readonly ComponentViewModel _owner;
    public SpecField Field { get; }

    public SpecFieldViewModel(ComponentViewModel owner, SpecField f)
    {
        _owner = owner;
        Field = f;
        Alternatives = f.IsConflict
            ? f.Alternatives.Select((a, i) => new AlternativeViewModel(this, i, $"{a.Value} · {a.Source}")).ToList()
            : new List<AlternativeViewModel>();
    }

    public string Label => Field.Label;

    public string Value
    {
        get => Field.Value ?? "";
        set
        {
            if ((Field.Value ?? "") == value) return;
            _owner.Spec.SetManual(Field.Key, value);
            OnPropertyChanged(); OnPropertyChanged(nameof(SourceText)); OnPropertyChanged(nameof(ChipBrush)); OnPropertyChanged(nameof(IsManual));
            OnPropertyChanged(nameof(IsConflict)); OnPropertyChanged(nameof(Watermark));
            _owner.FieldEdited();
        }
    }

    public bool IsManual => Field.Manual;
    public bool IsConflict => Field.IsConflict;
    public bool HasUrl => Field.SourceUrl is not null;
    public string Watermark => Field.IsConflict ? "elige una opción o escribe" : "completar a mano";

    public string SourceText => Field.IsConflict ? "conflicto" : Field.Manual ? (Field.Source?.Contains("elegido") == true ? Field.Source! : "manual")
        : string.IsNullOrWhiteSpace(Field.Value) ? "falta" : Field.Source ?? "";

    public IBrush ChipBrush => Field.IsConflict ? Palette.B("Lava") : Field.Manual ? new ImmutableSolidColorBrush(Color.Parse("#5B6B2A"))
        : string.IsNullOrWhiteSpace(Field.Value) ? new ImmutableSolidColorBrush(Color.Parse("#4A2A1D"))
        : Field.Priority >= SpecPriority.Manufacturer ? Palette.B("Coigue") : new ImmutableSolidColorBrush(Color.Parse("#4A2A1D"));

    public List<AlternativeViewModel> Alternatives { get; }

    internal void Choose(int index)
    {
        _owner.Spec.ChooseAlternative(Field.Key, index);
        _owner.Reload();
    }

    [RelayCommand] Task OpenSource() => Field.SourceUrl is { } u ? _owner.OpenCommand.ExecuteAsync(u) : Task.CompletedTask;
}

public sealed partial class AlternativeViewModel(SpecFieldViewModel owner, int index, string text)
{
    public string Text { get; } = text;
    [RelayCommand] void Choose() => owner.Choose(index);
}
