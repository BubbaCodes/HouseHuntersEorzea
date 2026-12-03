using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace HouseHuntersEorzea;

internal sealed class PlotWindow : Window
{
    private readonly Plugin plugin;
    private Plot? plot;
    private string worldName = "";

    public PlotWindow(Plugin plugin) : base("Plot details###HouseHuntersPlot")
    {
        this.plugin = plugin;
        Size = new Vector2(430, 330);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Show(Plot value, string world)
    {
        plot = value;
        worldName = world;
        IsOpen = true;
    }

    public override void Draw()
    {
        if (plot == null)
        {
            ImGui.TextUnformatted("Select a plot to see its details.");
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var availability = Housing.GetAvailability(plot, now);
        ImGui.TextUnformatted(Housing.Location(plot));
        ImGui.Separator();
        Row("World", worldName);
        Row("Size", Housing.SizeName(plot.Size));
        Row("Cost", $"{plot.Price:N0} gil");
        Row("Can be bought by", Housing.OwnerLabel(plot.PurchaseSystem));
        Row("Availability", Housing.DescribeAvailability(availability));
        if ((plot.PurchaseSystem & Housing.LotteryFlag) != 0)
        {
            Row("Bids (entries)", plot.LottoEntries is { } entries ? $"{entries:N0}" : "Unknown");
            if (availability.Until is { } until)
            {
                var label = availability.Kind == AvailabilityKind.AcceptingEntries ? "Time left to bid" : "Phase ends in";
                Row(label, $"{Housing.FormatRemaining(until - now)} ({Plugin.Format(until)})");
            }
        }
        var updated = DateTimeOffset.FromUnixTimeSeconds((long)plot.LastUpdatedTime);
        Row("Data last updated", $"{Housing.FormatRemaining(now - updated)} ago");
        if (now - updated > TimeSpan.FromDays(1))
            ImGui.TextColored(new Vector4(1f, 0.7f, 0.3f, 1f), "This listing is more than a day old and may have changed.");
        ImGui.Spacing();
        DrawTrackButton();
        ImGui.TextWrapped("Use the in-game placard for this plot to place a bid; House Hunters only reports community data.");
    }

    private void DrawTrackButton()
    {
        var existing = plugin.Config.Tracked.FirstOrDefault(rule => rule.WorldId == plot!.WorldId && rule.District == plot.DistrictId &&
            rule.Ward == plot.WardNumber && rule.PlotNumber == plot.PlotNumber);
        if (existing != null)
        {
            if (ImGui.Button("Stop tracking this plot"))
            {
                plugin.Config.Tracked.Remove(existing);
                plugin.Save();
            }
        }
        else if (ImGui.Button("Track this plot"))
        {
            plugin.Config.Tracked.Add(new TrackedPlot
            {
                WorldId = plot!.WorldId, District = plot.DistrictId, Ward = plot.WardNumber,
                PlotNumber = plot.PlotNumber, Size = plot.Size,
            });
            plugin.Save();
        }
    }

    private static void Row(string label, string value)
    {
        ImGui.TextDisabled(label + ":");
        ImGui.SameLine();
        ImGui.TextWrapped(value);
    }
}
