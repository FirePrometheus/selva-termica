using Selva.Core;

namespace Selva.App.ViewModels;

public sealed record ChannelOption(string? Id, string Label)
{
    public override string ToString() => Label;
}

public sealed record SourceOption(string? Id, string Label)
{
    public override string ToString() => Label;
}

public sealed record RoleOption(FanRole Role, string Label)
{
    public override string ToString() => Label;

    public static readonly RoleOption[] All =
    {
        new(FanRole.Front, "Frontal"), new(FanRole.Rear, "Trasero"), new(FanRole.Top, "Superior"),
        new(FanRole.RadiatorFan, "Ventilador de radiador"), new(FanRole.Pump, "Bomba AIO"),
        new(FanRole.CpuCooler, "Disipador CPU"), new(FanRole.Gpu, "GPU"), new(FanRole.Other, "Otro"),
    };

    public static string LabelOf(FanRole r) => All.FirstOrDefault(x => x.Role == r)?.Label ?? r.ToString();
}

public sealed record KindOption(string Kind, string Label)
{
    public override string ToString() => Label;
}

public sealed record LinkOption(string Label, string Url);
