using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Selva.App.Controls;
using Selva.Core;
using Selva.Core.Config;
using Selva.Core.Hardware;
using Selva.Core.Ipc;
using Selva.Core.Specs;

namespace Selva.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IAsyncDisposable
{
    IEngineLink? _link;
    DispatcherTimer? _applyTimer;
    DateTime _lastLocalEdit = DateTime.MinValue;
    readonly Dictionary<string, SensorTileViewModel> _tiles = new();
    CancellationTokenSource? _reconnect;

    public SpecCatalog Catalog { get; } = SpecCatalog.WithUserFolder();
    public SpecFetcher Fetcher { get; } = new();
    public Func<Uri, Task<bool>>? UriLauncher { get; set; }

    public SelvaConfig Config { get; private set; } = DefaultBuild.Create();
    public MachineInfo Machine { get; private set; } = new();

    public ObservableCollection<SensorTileViewModel> Temps { get; } = new();
    public ObservableCollection<SensorTileViewModel> Others { get; } = new();
    public ObservableCollection<FanViewModel> Fans { get; } = new();
    public ObservableCollection<ComponentViewModel> Components { get; } = new();
    public ObservableCollection<string> Notes { get; } = new();
    public ObservableCollection<ChannelRowViewModel> ChannelRows { get; } = new();
    Dictionary<string, double?> _channelRpm = new();
    public List<ChannelOption> ChannelOptions { get; private set; } = new() { new(null, "Sin asignar") };
    public List<SourceOption> SourceOptions { get; private set; } = SensorAlias.All.Select(a => new SourceOption(a, SensorAlias.Label(a))).ToList();
    public List<SourceOption> SourceOptionsWithNone { get; private set; } = new();
    public RoleOption[] Roles => RoleOption.All;
    public List<KindOption> Kinds { get; } = SpecSchema.Kinds.Select(k => new KindOption(k.Kind, k.Label)).ToList();
    public List<string> ProfileNames => Config.Profiles.Select(p => p.Name).ToList();

    [ObservableProperty] private FanViewModel? _selectedFan;
    [ObservableProperty] private ComponentViewModel? _selectedComponent;
    [ObservableProperty] private DiagramModel? _diagram;
    [ObservableProperty] private string _connection = "Conectando…";
    [ObservableProperty] private bool _isDemo;
    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private string _usage = "";
    [ObservableProperty] private string _alertText = "";
    [ObservableProperty] private bool _hasAlerts;
    [ObservableProperty] private string _toastText = "";
    [ObservableProperty] private bool _showAllSensors;
    [ObservableProperty] private string _buildSummary = "";
    [ObservableProperty] private string _importText = "";
    [ObservableProperty] private string _importMessage = "";
    [ObservableProperty] private KindOption? _newKind;
    [ObservableProperty] private string _newModel = "";
    [ObservableProperty] private string _themeMessage = "";
    [ObservableProperty] private bool _simulatedLoad;
    [ObservableProperty] private string _addMessage = "";
    [ObservableProperty] private bool _showDemoBanner;
    [ObservableProperty] private bool _canUndoReassign;
    [ObservableProperty] private string _localWarnings = "";
    [ObservableProperty] private string _detectMessage = "";

    public MainViewModel()
    {
        NewKind = Kinds[0];
        SourceOptionsWithNone = new List<SourceOption> { new(null, "—") }.Concat(SourceOptions).ToList();
        ApplyConfig(Config);
    }

    // ---------- connection ----------

    public async Task ConnectAsync(bool forceDemo = false)
    {
        await DisposeLinkAsync();
        IEngineLink? link = forceDemo ? null : await PipeEngineLink.TryConnectAsync(1500);
        if (link is null)
        {
            var cfg = ConfigStore.Load(ConfigStore.DemoPath);
            link = await Task.Run(() => (IEngineLink)new LocalEngineLink(new SimulatedBackend(), cfg, ConfigStore.DemoPath));
            IsDemo = true;
            ShowDemoBanner = !forceDemo;
            Connection = forceDemo ? "Modo demostración" : "Servicio no encontrado · modo demostración";
            // Opened before the service was ready (e.g. at logon): keep trying and switch over by itself.
            if (!forceDemo) StartReconnectLoop();
        }
        else
        {
            IsDemo = false;
            ShowDemoBanner = false;
            Connection = "Conectado al servicio";
            link.Disconnected += () => Dispatcher.UIThread.Post(OnDisconnected);
        }
        _link = link;
        IsConnected = true;
        Machine = link.Machine;
        Notes.Clear();
        foreach (var n in Machine.Notes) Notes.Add(n);
        if (!IsDemo && Machine.Notes.Count == 0) Notes.Add($"Leyendo hardware real con {Machine.Backend}: {Machine.Sensors.Count} sensores, {Machine.Channels.Count} canales de ventilador.");
        BuildOptions();
        BuildTiles();
        ApplyConfig(link.Config);
        SafeMode = link.SafeMode;
        link.Snapshot += s => Dispatcher.UIThread.Post(() => OnSnapshot(s));
        link.MachineChanged += m => Dispatcher.UIThread.Post(() => { if (ReferenceEquals(_link, link)) Machine = m; });
        link.ConfigChanged += c => Dispatcher.UIThread.Post(() =>
        {
            if ((DateTime.UtcNow - _lastLocalEdit).TotalSeconds > 2) ApplyConfig(c);
        });
    }

    void OnDisconnected()
    {
        IsConnected = false;
        Connection = "Servicio desconectado · reintentando…";
        StartReconnectLoop();
    }

    void StartReconnectLoop()
    {
        _reconnect?.Cancel();
        _reconnect = new CancellationTokenSource();
        var ct = _reconnect.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(3000, ct);
                var link = await PipeEngineLink.TryConnectAsync(1500);
                if (link is not null) { await link.DisposeAsync(); await Dispatcher.UIThread.InvokeAsync(() => ConnectAsync()); return; }
            }
        }, ct);
    }

    [RelayCommand] Task RetryService() => ConnectAsync();

    public string ChannelName(string id) => Machine.Channels.FirstOrDefault(c => c.Id == id) is { } c ? $"{c.Name} · {Short(c.Hardware)}" : "canal no encontrado";
    static string Short(string s) => s.Length > 24 ? s[..23] + "…" : s;

    void BuildOptions()
    {
        ChannelOptions = new List<ChannelOption> { new(null, "Sin asignar") }
            .Concat(Machine.Channels.Select(c => new ChannelOption(c.Id, $"{c.Name} · {Short(c.Hardware)}"))).ToList();
        SourceOptions = SensorAlias.All.Select(a => new SourceOption(a, SensorAlias.Label(a)))
            .Concat(Machine.Sensors.Where(s => s.Kind == SensorKind.Temperature).Select(s => new SourceOption(s.Id, SensorTileViewModel.GroupOf(s) + " · " + s.Name)))
            .ToList();
        SourceOptionsWithNone = new List<SourceOption> { new(null, "—") }.Concat(SourceOptions).ToList();
        ChannelRows.Clear();
        foreach (var c in Machine.Channels) ChannelRows.Add(new ChannelRowViewModel(c));
        OnPropertyChanged(nameof(ChannelOptions)); OnPropertyChanged(nameof(SourceOptions)); OnPropertyChanged(nameof(SourceOptionsWithNone));
    }

    static readonly Regex Detail = new(@"^(CPU Core #\d+|Core #\d+|Core \(Tctl/Tdie\) #\d+|Distance to TjMax|CCD\d+ \(Tdie\)|Temperature #\d+)$|Core #\d+ Distance", RegexOptions.Compiled);

    void BuildTiles()
    {
        _tiles.Clear(); Temps.Clear(); Others.Clear();
        foreach (var s in Machine.Sensors)
        {
            if (s.Kind == SensorKind.Temperature)
            {
                if (!ShowAllSensors && Detail.IsMatch(s.Name)) continue;
                var t = new SensorTileViewModel(s); _tiles[s.Id] = t; Temps.Add(t);
            }
            else if (s.Kind is SensorKind.Load or SensorKind.Power)
            {
                var t = new SensorTileViewModel(s); _tiles[s.Id] = t; Others.Add(t);
            }
        }
    }

    partial void OnShowAllSensorsChanged(bool value) { BuildTiles(); }

    void OnSnapshot(Snapshot s)
    {
        foreach (var v in s.Sensors) if (_tiles.TryGetValue(v.Id, out var t)) t.Update(v);
        foreach (var f in s.Fans) Fans.FirstOrDefault(x => x.Position == f.Position)?.Update(f);
        _channelRpm = s.ChannelRpm;
        foreach (var row in ChannelRows)
            row.Update(s.ChannelRpm.TryGetValue(row.Id, out var r) ? r : null, Fans.FirstOrDefault(f => f.Config.ChannelId == row.Id)?.Name);
        var alerts = s.Alerts.ToList();
        // A case fan header spinning like a pump: probably the pump, and a curve could slow it down.
        foreach (var f in Fans.Where(f => f.State is { Rpm: > ChannelMatcher.PumpLikeRpm } && f.Config.Role is not (FanRole.Pump or FanRole.Gpu)))
            alerts.Add($"{f.Name} gira a {f.State!.Rpm:0} rpm, más que un ventilador de caja: ¿es la bomba? Pulsa «Identificar» y, si es la bomba, asígnale ese canal a «Bomba H55».");
        HasAlerts = alerts.Count > 0;
        AlertText = string.Join("   ·   ", alerts);
        if (s.SafeMode != SafeMode) { _safeMode = s.SafeMode; OnPropertyChanged(nameof(SafeMode)); }
        Usage = s.Simulated
            ? $"muestreo {Config.Sampling.FastMs / 1000.0:0.#} s · datos simulados"
            : $"muestreo {Config.Sampling.FastMs / 1000.0:0.#} s · servicio {s.SelfCpuPercent:0.0} % CPU · {s.SelfMemoryMb:0} MB";
        Diagram = DiagramModel.From(Config, Machine, s);
    }

    // ---------- config ----------

    void ApplyConfig(SelvaConfig cfg)
    {
        var selFan = SelectedFan?.Position;
        var selComp = SelectedComponent is { } sc ? Components.IndexOf(sc) : 0;
        Config = cfg;
        Fans.Clear();
        foreach (var f in cfg.Fans) Fans.Add(new FanViewModel(this, f));
        SelectedFan = Fans.FirstOrDefault(f => f.Position == selFan) ?? Fans.FirstOrDefault();
        Components.Clear();
        foreach (var c in cfg.Components) Components.Add(new ComponentViewModel(this, c));
        SelectedComponent = Components.ElementAtOrDefault(Math.Max(0, selComp)) ?? Components.FirstOrDefault();
        OnPropertyChanged(nameof(ProfileNames));
        _activeProfile = cfg.ActiveProfile; OnPropertyChanged(nameof(ActiveProfile));
        OnPropertyChanged(nameof(CriticalCpu)); OnPropertyChanged(nameof(CriticalGpu)); OnPropertyChanged(nameof(SampleSeconds)); OnPropertyChanged(nameof(Animations));
        UpdateBuildSummary();
        CanUndoReassign = cfg.PreviousChannels is not null;
    }

    void UpdateBuildSummary()
    {
        var parts = Config.Components.Where(c => c.Kind is "case" or "cooler" or "gpu" or "cpu").Select(c => c.Model).ToList();
        BuildSummary = string.Join(" · ", parts);
    }

    /// <summary>Edits are pushed to the engine after a short pause, so dragging a curve point sends one update.</summary>
    public void ScheduleApply()
    {
        _lastLocalEdit = DateTime.UtcNow;
        _applyTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, async (_, _) =>
        {
            _applyTimer!.Stop();
            if (_link is not null) await _link.SetConfigAsync(Config.Clone());
            _lastLocalEdit = DateTime.UtcNow;
        });
        _applyTimer.Stop();
        _applyTimer.Start();
    }

    public void ComponentsChanged() { UpdateBuildSummary(); ScheduleApply(); }

    public double CriticalCpu { get => Config.Safety.CriticalCpu; set { Config.Safety.CriticalCpu = Math.Clamp(Math.Round(value), 60, 105); ScheduleApply(); OnPropertyChanged(); } }
    public double CriticalGpu { get => Config.Safety.CriticalGpu; set { Config.Safety.CriticalGpu = Math.Clamp(Math.Round(value), 60, 100); ScheduleApply(); OnPropertyChanged(); } }
    public double SampleSeconds
    {
        get => Config.Sampling.FastMs / 1000.0;
        set { Config.Sampling.FastMs = (int)Math.Clamp(value * 1000, 250, 5000); ScheduleApply(); OnPropertyChanged(); }
    }
    public bool Animations { get => Config.Animations; set { Config.Animations = value; ScheduleApply(); OnPropertyChanged(); } }

    string? _activeProfile;
    public string? ActiveProfile
    {
        get => _activeProfile;
        set
        {
            if (value is null || value == _activeProfile) return;
            _activeProfile = value;
            DefaultBuild.ApplyProfile(Config, value);
            foreach (var f in Fans) { f.RefreshAll(); f.CurveVersion++; }
            ScheduleApply();
            OnPropertyChanged();
            Toast($"Perfil «{value}» aplicado.");
        }
    }

    bool _safeMode;
    public bool SafeMode
    {
        get => _safeMode;
        set { if (_safeMode == value) return; _safeMode = value; OnPropertyChanged(); _ = _link?.SetSafeAsync(value); }
    }

    public Task IdentifyAsync(string channelId)
    {
        Toast("Identificando: el ventilador que suene más fuerte durante 6 s es este canal. El resto baja al 20 %.");
        return _link?.IdentifyAsync(channelId) ?? Task.CompletedTask;
    }

    /// <summary>Moves fans whose header reads 0 rpm to headers that do spin.</summary>
    [RelayCommand]
    void ReassignByRpm()
    {
        if (_channelRpm.Count == 0 || _channelRpm.Values.All(v => v is null)) { Toast("Todavía no hay lecturas de rpm de los cabezales; espera un segundo."); return; }
        var changes = ChannelMatcher.Reassign(Config, Machine.Channels, _channelRpm);
        foreach (var f in Fans) f.RefreshAll();
        if (changes.Count == 0)
        {
            Config.PreviousChannels = null;
            var free = ChannelRows.Where(r => r.Rpm is > 0 && !Fans.Any(f => f.Config.ChannelId == r.Id)).Select(r => r.Name).ToList();
            Toast(free.Count == 0 ? "No hay cabezales libres girando: los ventiladores en 0 rpm pueden estar conectados a un hub, a la fuente o desconectados."
                                  : "No cambió nada. Cabezales libres que giran: " + string.Join(", ", free) + ". Asígnalos a mano y confírmalos con «Identificar».");
            return;
        }
        CanUndoReassign = true;
        ScheduleApply();
        Toast("Reasignado: " + string.Join(" · ", changes.Select(c => $"{c.Fan.Name} → {(c.To is null ? "sin canal" : ChannelName(c.To))}")) +
              ". Confirma cada uno con «Identificar»: el orden entre ventiladores parecidos es una suposición.");
    }

    [RelayCommand]
    void UndoReassign()
    {
        if (!ChannelMatcher.Undo(Config)) return;
        foreach (var f in Fans) f.RefreshAll();
        CanUndoReassign = false;
        ScheduleApply();
        Toast("Se restauraron los canales que había antes de la última reasignación.");
    }

    [RelayCommand]
    void DetectComponents()
    {
        if (Machine.Detected.Count == 0)
        {
            DetectMessage = IsDemo ? "Estás en modo demostración: no hay hardware real que detectar. Abre la app cuando el servicio esté en marcha."
                                   : "El servicio todavía está leyendo el hardware (tarda unos segundos al arrancar). Vuelve a pulsar en un momento.";
            return;
        }
        var r = InventoryMerger.Merge(Config.Components, Machine.Detected, Catalog);
        var sel = SelectedComponent?.Spec;
        Components.Clear();
        foreach (var c in Config.Components) Components.Add(new ComponentViewModel(this, c));
        SelectedComponent = Components.FirstOrDefault(c => c.Spec == sel) ?? Components.FirstOrDefault();
        ComponentsChanged();
        DetectMessage = $"{Machine.Detected.Count} componentes detectados: {r.Added} nuevos, {r.Updated} ya estaban, {r.Fields} datos completados. La caja, el AIO y los ventiladores se agregan a mano.";
    }

    partial void OnSimulatedLoadChanged(bool value)
    {
        if (_link is LocalEngineLink { Simulation: { } sim }) sim.ForcedLoad = value ? 0.95 : null;
    }

    // ---------- components ----------

    [RelayCommand]
    void AddComponent()
    {
        if (NewKind is null || string.IsNullOrWhiteSpace(NewModel)) { Toast("Elige el tipo y escribe el modelo."); return; }
        var model = NewModel.Trim();
        var found = Catalog.Find(model, NewKind.Kind);
        var spec = found ?? new ComponentSpec { Kind = NewKind.Kind, Model = model }.EnsureSchema();
        if (spec.Model != model) spec.Aliases.Add(model);
        var already = Components.FirstOrDefault(c => c.Spec.Kind == spec.Kind && (c.Spec.Model == spec.Model || c.Spec.Aliases.Contains(model)));
        if (already is not null)
        {
            SelectedComponent = already;
            AddMessage = $"«{already.Model}» ya está en tu PC; lo seleccioné a la derecha.";
            NewModel = "";
            return;
        }
        var replaced = spec.Kind is "case" or "cooler" or "motherboard" or "cpu" or "psu" ? Config.Components.FirstOrDefault(c => c.Kind == spec.Kind)?.Model : null;
        AddOrReplace(spec);
        AddMessage = (found is not null ? $"Agregado «{spec.Model}» con su ficha del catálogo." : $"Agregado «{spec.Model}». No está en el catálogo: completa la ficha con «Leer ficha» o a mano.")
                     + (replaced is not null ? $" Reemplaza a «{replaced}» (sólo hay uno de este tipo por PC)." : "");
        NewModel = "";
    }

    void AddOrReplace(ComponentSpec spec)
    {
        // One case and one CPU cooler per PC: a new one replaces the old.
        if (spec.Kind is "case" or "cooler" or "motherboard" or "cpu" or "psu")
        {
            var old = Config.Components.FirstOrDefault(c => c.Kind == spec.Kind);
            if (old is not null) Config.Components.Remove(old);
        }
        Config.Components.Add(spec);
        var vm = new ComponentViewModel(this, spec);
        var existing = Components.FirstOrDefault(c => !Config.Components.Contains(c.Spec));
        if (existing is not null) Components.Remove(existing);
        Components.Add(vm);
        SelectedComponent = vm;
        ComponentsChanged();
    }

    public void RemoveComponent(ComponentViewModel vm)
    {
        Config.Components.Remove(vm.Spec);
        Components.Remove(vm);
        SelectedComponent = Components.FirstOrDefault();
        ComponentsChanged();
    }

    [RelayCommand]
    void ImportPartList()
    {
        var parts = PcPartPickerImport.Parse(ImportText);
        if (parts.Count == 0) { ImportMessage = "No se reconoció ninguna pieza. En PCPartPicker usa «Markup» y copia el formato Markdown o texto."; return; }
        int fromCatalog = 0, added = 0;
        foreach (var p in parts.Where(p => p.Kind is not ("memory" or "storage")))
        {
            if (Config.Components.Any(c => c.Kind == p.Kind && (c.Model == p.Model || c.Aliases.Contains(p.Model)))) continue;
            var spec = Catalog.Find(p.Model, p.Kind);
            if (spec is not null) { fromCatalog++; if (!spec.Aliases.Contains(p.Model)) spec.Aliases.Add(p.Model); }
            else spec = new ComponentSpec { Kind = p.Kind, Model = p.Model }.EnsureSchema();
            AddOrReplace(spec);
            added++;
        }
        ImportMessage = $"{parts.Count} piezas leídas, {added} agregadas ({fromCatalog} con ficha del catálogo). Las demás se completan con «Leer ficha» o a mano.";
    }

    // ---------- misc ----------

    public async Task OpenUrlAsync(string url)
    {
        if (UriLauncher is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) { Toast(url); return; }
        if (!await UriLauncher(uri)) Toast("No se pudo abrir el navegador: " + url);
    }

    [RelayCommand]
    void ReloadTheme() => ThemeMessage = Palette.Load();

    [RelayCommand]
    Task OpenThemeFolder() => OpenUrlAsync(new Uri(Path.GetDirectoryName(Palette.FilePath)!).AbsoluteUri);

    DispatcherTimer? _toastTimer;
    public void Toast(string text)
    {
        ToastText = text;
        _toastTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(7), DispatcherPriority.Background, (_, _) => { ToastText = ""; _toastTimer!.Stop(); });
        _toastTimer.Stop(); _toastTimer.Start();
    }

    async Task DisposeLinkAsync()
    {
        _reconnect?.Cancel();
        if (_link is { } l) { _link = null; await l.DisposeAsync(); }
    }

    public async ValueTask DisposeAsync() => await DisposeLinkAsync();
}
