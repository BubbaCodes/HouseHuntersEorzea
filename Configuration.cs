using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace HouseHuntersEorzea;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public int SelectedWorldId { get; set; }
    public bool NotifyOnLogin { get; set; } = true;
    public bool ShowBiddingStatusOnLogin { get; set; } = true;
    public LookingForSettings LookingFor { get; set; } = new();
    public List<TrackedPlot> Tracked { get; set; } = new();
}

[Serializable]
public sealed class LookingForSettings
{
    public bool Enabled { get; set; }
    public List<int> Sizes { get; set; } = new();
    public List<int> Districts { get; set; } = new();
    public bool ShowNonPreferredDistricts { get; set; }
    internal OwnerFilter Owner { get; set; }
    public int OwnerValue
    {
        get => (int)Owner;
        set => Owner = Enum.IsDefined(typeof(OwnerFilter), value) ? (OwnerFilter)value : OwnerFilter.Any;
    }
}

[Serializable]
public sealed class TrackedPlot
{
    public int WorldId { get; set; }
    public int District { get; set; }
    public int Ward { get; set; }
    public int PlotNumber { get; set; }
    public int Size { get; set; } = -1;

    internal bool Matches(Plot plot) =>
        plot.WorldId == WorldId &&
        (District == 0 || plot.DistrictId == District) &&
        (Ward == 0 || plot.WardNumber == Ward) &&
        (PlotNumber == 0 || plot.PlotNumber == PlotNumber) &&
        (Size < 0 || plot.Size == Size);

    public string Describe() =>
        $"{(District == 0 ? "Any district" : Housing.DistrictName(District))}, " +
        $"{(Ward == 0 ? "any ward" : $"Ward {Ward}")}, " +
        $"{(PlotNumber == 0 ? "any plot" : $"Plot {PlotNumber}")}, " +
        $"{(Size < 0 ? "any size" : Housing.SizeName(Size))}";
}
