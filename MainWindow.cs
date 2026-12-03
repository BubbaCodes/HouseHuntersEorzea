using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace HouseHuntersEorzea;

internal sealed class MainWindow : Window
{
    private static readonly string[] SortNames = ["Location", "Price", "Size", "Bids", "Time left"];
    private static readonly string[] OwnerNames = ["Anyone", "Private (individual)", "Free Company"];
    private readonly Plugin plugin;
    private readonly PlotFilter filter = new() { OnlyActionable = false };
    private int sort;
    private bool onlyMatches;
    private int newDistrict;
    private int newSize = -1;
    private int newWard;
    private int newPlot;

    public MainWindow(Plugin plugin) : base("House Hunters - Eorzea###HouseHunters")
    {
        this.plugin = plugin;
        Size = new Vector2(820, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var worldId = plugin.ActiveWorldId;
        DrawWorldSelector(worldId);
        if (worldId <= 0)
        {
            ImGui.TextWrapped("Log in to a character or choose a world to see houses for sale.");
            return;
        }

        plugin.RequestRefresh(worldId, false);
        DrawStatus(worldId);
        if (ImGui.BeginTabBar("tabs"))
        {
            if (ImGui.BeginTabItem("Houses for sale"))
            {
                DrawListings(worldId);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Looking for"))
            {
                DrawLookingFor();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Tracked plots"))
            {
                DrawTracked(worldId);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Help and settings"))
            {
                DrawHelp();
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
    }

    private void DrawWorldSelector(int worldId)
    {
        var home = plugin.HomeWorldId;
        var preview = plugin.Config.SelectedWorldId == 0
            ? (home > 0 ? $"Home world ({plugin.WorldName(home)})" : "Home world")
            : plugin.WorldName(plugin.Config.SelectedWorldId);
        ImGui.SetNextItemWidth(260);
        if (ImGui.BeginCombo("World", preview))
        {
            if (ImGui.Selectable("Home world", plugin.Config.SelectedWorldId == 0))
                SelectWorld(0);
            foreach (var group in plugin.Client.Worlds.GroupBy(world => world.DatacenterName))
            {
                ImGui.TextDisabled(group.Key);
                foreach (var world in group)
                {
                    if (ImGui.Selectable($"  {world.Name}", plugin.Config.SelectedWorldId == world.Id))
                        SelectWorld(world.Id);
                }
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if (ImGui.Button("Refresh") && worldId > 0)
            plugin.RequestRefresh(worldId, true);
    }

    private void SelectWorld(int worldId)
    {
        plugin.Config.SelectedWorldId = worldId;
        plugin.Save();
        plugin.RequestRefresh(plugin.ActiveWorldId, false);
    }

    private void DrawStatus(int worldId)
    {
        var snapshot = plugin.Client.Snapshot(worldId);
        if (plugin.Client.IsBusy)
            ImGui.TextUnformatted("Loading house listings...");
        else if (snapshot != null)
            ImGui.TextUnformatted($"{plugin.WorldName(worldId)}: {snapshot.Plots.Count} open plots. Updated {Housing.FormatRemaining(DateTimeOffset.UtcNow - snapshot.FetchedAt)} ago.");
        if (plugin.Client.LastError != null)
            ImGui.TextColored(new Vector4(1f, 0.45f, 0.4f, 1f), plugin.Client.LastError);
        if (snapshot != null)
            DrawBidding(snapshot);
    }

    private static void DrawBidding(WorldSnapshot snapshot)
    {
        var now = DateTimeOffset.UtcNow;
        var summary = Bidding.Summarize(snapshot.Plots, now);
        switch (summary.State)
        {
            case BiddingState.Open:
                ImGui.TextWrapped($"Bidding is OPEN: began about {Plugin.Format(summary.EstimatedStart!.Value)} (estimated), closes {Plugin.Format(summary.End!.Value)} (in {Housing.FormatRemaining(summary.End.Value - now)}). Next round about {Plugin.Format(summary.NextStart!.Value)}.");
                break;
            case BiddingState.Closed:
                ImGui.TextWrapped($"Bidding is closed. Next round expected about {Plugin.Format(summary.NextStart!.Value)} (in {Housing.FormatRemaining(summary.NextStart.Value - now)}).");
                break;
            default:
                ImGui.TextWrapped("The bidding schedule is unknown; the community data may be out of date.");
                break;
        }
    }

    private void DrawListings(int worldId)
    {
        var snapshot = plugin.Client.Snapshot(worldId);
        if (snapshot == null)
        {
            ImGui.TextUnformatted("No listings loaded yet.");
            return;
        }

        DrawFilters();
        var now = DateTimeOffset.UtcNow;
        var matchKinds = snapshot.Plots.ToDictionary(plot => plot.Key, plot => Matcher.Classify(plot, plugin.Config, worldId));
        var rows = snapshot.Plots
            .Where(plot => filter.Matches(plot, now) && (!onlyMatches || matchKinds[plot.Key] != null))
            .ToList();
        rows = Sort(rows, now);
        ImGui.TextUnformatted($"{rows.Count} plots shown. Click a row for details.");
        if (!ImGui.BeginTable("plots", 7, ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY | ImGuiTableFlags.RowBg))
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Location");
        ImGui.TableSetupColumn("Size");
        ImGui.TableSetupColumn("Price");
        ImGui.TableSetupColumn("Buyer");
        ImGui.TableSetupColumn("Status");
        ImGui.TableSetupColumn("Bids");
        ImGui.TableSetupColumn("Time left");
        ImGui.TableHeadersRow();
        foreach (var plot in rows)
        {
            var availability = Housing.GetAvailability(plot, now);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var label = $"{Housing.DistrictName(plot.DistrictId)} W{plot.WardNumber} P{plot.PlotNumber}";
            var kind = matchKinds[plot.Key];
            if (kind != null)
                label = kind == MatchKind.NonPreferred ? $"~ {label}" : $"* {label}";
            if (ImGui.Selectable($"{label}###{plot.Key}", false, ImGuiSelectableFlags.SpanAllColumns))
                plugin.ShowPlot(plot, snapshot.WorldName);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Housing.SizeName(plot.Size));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{plot.Price:N0}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Housing.OwnerLabel(plot.PurchaseSystem));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Housing.DescribeAvailability(availability));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(plot.LottoEntries is { } entries && (plot.PurchaseSystem & Housing.LotteryFlag) != 0 ? $"{entries}" : "-");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(availability.Until is { } until ? Housing.FormatRemaining(until - now) : "-");
        }
        ImGui.EndTable();
    }

    private List<Plot> Sort(List<Plot> rows, DateTimeOffset now) => sort switch
    {
        1 => rows.OrderBy(plot => plot.Price).ToList(),
        2 => rows.OrderByDescending(plot => plot.Size).ThenBy(plot => plot.Price).ToList(),
        3 => rows.OrderByDescending(plot => plot.LottoEntries ?? -1).ToList(),
        4 => rows.OrderBy(plot => Housing.GetAvailability(plot, now).Until ?? DateTimeOffset.MaxValue).ToList(),
        _ => rows.OrderBy(plot => plot.DistrictId).ThenBy(plot => plot.WardNumber).ThenBy(plot => plot.PlotNumber).ToList(),
    };

    private void DrawFilters()
    {
        if (!ImGui.CollapsingHeader("Filters", ImGuiTreeNodeFlags.DefaultOpen))
            return;
        ImGui.TextUnformatted("Size:");
        for (var size = 0; size <= 2; size++)
        {
            ImGui.SameLine();
            Toggle(filter.Sizes, size, Housing.SizeName(size));
        }
        ImGui.TextUnformatted("District:");
        foreach (var district in Housing.Districts)
        {
            ImGui.SameLine();
            Toggle(filter.Districts, district.Key, district.Value);
        }
        var ward = filter.Ward;
        ImGui.SetNextItemWidth(90);
        if (ImGui.InputInt("Ward (0 = any)", ref ward))
            filter.Ward = Math.Clamp(ward, 0, 30);
        ImGui.SameLine();
        var owner = (int)filter.Owner;
        ImGui.SetNextItemWidth(170);
        if (ImGui.Combo("Buyer", ref owner, OwnerNames, OwnerNames.Length))
            filter.Owner = (OwnerFilter)owner;
        var onlyActionable = filter.OnlyActionable;
        if (ImGui.Checkbox("Only plots I can enter or buy now", ref onlyActionable))
            filter.OnlyActionable = onlyActionable;
        ImGui.SameLine();
        ImGui.Checkbox("Only my matches (* tracked/preferred, ~ other district)", ref onlyMatches);
        ImGui.SetNextItemWidth(140);
        ImGui.Combo("Sort by", ref sort, SortNames, SortNames.Length);
    }

    private static void Toggle(HashSet<int> set, int value, string label)
    {
        var enabled = set.Contains(value);
        if (ImGui.Checkbox(label, ref enabled))
        {
            if (enabled)
                set.Add(value);
            else
                set.Remove(value);
        }
    }

    private void DrawLookingFor()
    {
        var look = plugin.Config.LookingFor;
        ImGui.TextWrapped("Tell House Hunters what you want. When you log in, matching plots are announced in chat with a link to their details.");
        var enabled = look.Enabled;
        if (ImGui.Checkbox("I am looking for a house", ref enabled))
        {
            look.Enabled = enabled;
            plugin.Save();
        }
        ImGui.TextUnformatted("Preferred size (none selected = any):");
        for (var size = 0; size <= 2; size++)
        {
            ImGui.SameLine();
            ToggleSaved(look.Sizes, size, Housing.SizeName(size));
        }
        ImGui.TextUnformatted("Preferred districts (none selected = any):");
        foreach (var district in Housing.Districts)
        {
            ImGui.SameLine();
            ToggleSaved(look.Districts, district.Key, district.Value);
        }
        var nonPreferred = look.ShowNonPreferredDistricts;
        if (ImGui.Checkbox("Also show non-preferred districts (marked ~ so you can decide whether to bid)", ref nonPreferred))
        {
            look.ShowNonPreferredDistricts = nonPreferred;
            plugin.Save();
        }
        var owner = look.OwnerValue;
        ImGui.SetNextItemWidth(190);
        if (ImGui.Combo("Who can buy it", ref owner, OwnerNames, OwnerNames.Length))
        {
            look.OwnerValue = owner;
            plugin.Save();
        }
        ImGui.TextWrapped("The search runs on the world selected at the top of this window (your home world by default).");
    }

    private void ToggleSaved(List<int> list, int value, string label)
    {
        var enabled = list.Contains(value);
        if (!ImGui.Checkbox(label, ref enabled))
            return;
        if (enabled)
            list.Add(value);
        else
            list.Remove(value);
        plugin.Save();
    }

    private void DrawTracked(int worldId)
    {
        ImGui.TextWrapped("Track a specific plot, or a ward/district/size combination. Tracked plots are announced at login when they are open for entries or purchase. Use 0 for any ward or plot.");
        ImGui.SetNextItemWidth(180);
        if (ImGui.BeginCombo("District", newDistrict == 0 ? "Any district" : Housing.DistrictName(newDistrict)))
        {
            if (ImGui.Selectable("Any district", newDistrict == 0))
                newDistrict = 0;
            foreach (var district in Housing.Districts)
                if (ImGui.Selectable(district.Value, newDistrict == district.Key))
                    newDistrict = district.Key;
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(130);
        if (ImGui.BeginCombo("Size", newSize < 0 ? "Any size" : Housing.SizeName(newSize)))
        {
            if (ImGui.Selectable("Any size", newSize < 0))
                newSize = -1;
            for (var size = 0; size <= 2; size++)
                if (ImGui.Selectable(Housing.SizeName(size), newSize == size))
                    newSize = size;
            ImGui.EndCombo();
        }
        ImGui.SetNextItemWidth(90);
        ImGui.InputInt("Ward", ref newWard);
        newWard = Math.Clamp(newWard, 0, 30);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90);
        ImGui.InputInt("Plot", ref newPlot);
        newPlot = Math.Clamp(newPlot, 0, 60);
        ImGui.SameLine();
        if (ImGui.Button("Track on this world"))
        {
            plugin.Config.Tracked.Add(new TrackedPlot { WorldId = worldId, District = newDistrict, Ward = newWard, PlotNumber = newPlot, Size = newSize });
            plugin.Save();
        }

        ImGui.Separator();
        if (plugin.Config.Tracked.Count == 0)
            ImGui.TextUnformatted("Nothing tracked yet.");
        for (var i = 0; i < plugin.Config.Tracked.Count; i++)
        {
            var rule = plugin.Config.Tracked[i];
            ImGui.PushID(i);
            if (ImGui.Button("Remove"))
            {
                plugin.Config.Tracked.RemoveAt(i);
                plugin.Save();
                ImGui.PopID();
                break;
            }
            ImGui.SameLine();
            ImGui.TextUnformatted($"{plugin.WorldName(rule.WorldId)}: {rule.Describe()}");
            ImGui.PopID();
        }
    }

    private void DrawHelp()
    {
        var login = plugin.Config.NotifyOnLogin;
        if (ImGui.Checkbox("Announce matching plots in chat at login", ref login))
        {
            plugin.Config.NotifyOnLogin = login;
            plugin.Save();
        }
        var bidding = plugin.Config.ShowBiddingStatusOnLogin;
        if (ImGui.Checkbox("Announce when bidding starts and ends at login", ref bidding))
        {
            plugin.Config.ShowBiddingStatusOnLogin = bidding;
            plugin.Save();
        }
        ImGui.Separator();
        ImGui.TextWrapped("Listings come from PaissaDB, a community service filled by players' game clients. They can be incomplete or out of date; the plot details window shows when each listing was last updated.");
        ImGui.TextWrapped("Bidding start times are estimated from the end of the current round using the usual round length; the end time comes straight from the community data.");
        ImGui.TextWrapped("House Hunters only reads listings. It sends no character names or account information, and you always bid at the in-game placard.");
    }
}
