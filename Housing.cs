using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace HouseHuntersEorzea;

internal sealed record Plot(
    int WorldId, int DistrictId, int WardNumber, int PlotNumber, int Size, long Price,
    double LastUpdatedTime, int PurchaseSystem, int? LottoEntries, int? LottoPhase, long? LottoPhaseUntil)
{
    public string Key => $"{WorldId}:{DistrictId}:{WardNumber}:{PlotNumber}";
}

internal sealed record WorldInfo(int Id, string Name, int DatacenterId, string DatacenterName);

internal sealed record WorldDetail(int Id, string Name, List<DistrictDetail> Districts);

internal sealed record DistrictDetail(int Id, string Name, List<Plot> OpenPlots);

internal enum OwnerFilter
{
    Any = 0,
    Private = 1,
    FreeCompany = 2,
}

internal enum AvailabilityKind
{
    FirstComeFirstServed,
    AcceptingEntries,
    ResultsPeriod,
    NotAccepting,
    Unknown,
}

internal readonly record struct Availability(AvailabilityKind Kind, DateTimeOffset? Until)
{
    public bool IsActionable => Kind is AvailabilityKind.AcceptingEntries or AvailabilityKind.FirstComeFirstServed;
}

internal static class Housing
{
    public const int LotteryFlag = 1;
    public const int FreeCompanyFlag = 2;
    public const int PrivateFlag = 4;
    public const int EntryDays = 5;
    public const int ResultsDays = 4;

    public static readonly IReadOnlyDictionary<int, string> Districts = new Dictionary<int, string>
    {
        [339] = "Mist",
        [340] = "The Lavender Beds",
        [341] = "The Goblet",
        [641] = "Shirogane",
        [979] = "Empyreum",
    };

    public static string DistrictName(int id) => Districts.TryGetValue(id, out var name) ? name : $"District {id}";

    public static string SizeName(int size) => size switch { 0 => "Small", 1 => "Medium", 2 => "Large", _ => "Unknown" };

    public static string OwnerLabel(int purchaseSystem) => (purchaseSystem & (FreeCompanyFlag | PrivateFlag)) switch
    {
        PrivateFlag => "Private only",
        FreeCompanyFlag => "Free Company only",
        FreeCompanyFlag | PrivateFlag => "Private or Free Company",
        _ => "Unknown",
    };

    public static string Location(Plot plot) =>
        $"{DistrictName(plot.DistrictId)}, Ward {plot.WardNumber}, Plot {plot.PlotNumber}";

    public static Availability GetAvailability(Plot plot, DateTimeOffset now)
    {
        if ((plot.PurchaseSystem & LotteryFlag) == 0)
            return new Availability(AvailabilityKind.FirstComeFirstServed, null);
        if (plot.LottoPhase is not (1 or 2 or 3) || plot.LottoPhaseUntil is not { } until)
            return new Availability(AvailabilityKind.Unknown, null);
        var end = DateTimeOffset.FromUnixTimeSeconds(until);
        if (end <= now)
            return new Availability(AvailabilityKind.Unknown, null);
        var kind = plot.LottoPhase switch
        {
            1 => AvailabilityKind.AcceptingEntries,
            2 => AvailabilityKind.ResultsPeriod,
            _ => AvailabilityKind.NotAccepting,
        };
        return new Availability(kind, end);
    }

    public static string DescribeAvailability(Availability availability) => availability.Kind switch
    {
        AvailabilityKind.FirstComeFirstServed => "Available now (first come, first served)",
        AvailabilityKind.AcceptingEntries => "Accepting entries",
        AvailabilityKind.ResultsPeriod => "Results period (not accepting entries)",
        AvailabilityKind.NotAccepting => "Not accepting entries",
        _ => "Unknown (data may be out of date)",
    };

    public static string FormatRemaining(TimeSpan span)
    {
        if (span <= TimeSpan.Zero)
            return "now";
        if (span.TotalDays >= 1)
            return $"{(int)span.TotalDays}d {span.Hours}h";
        if (span.TotalHours >= 1)
            return $"{(int)span.TotalHours}h {span.Minutes}m";
        return $"{Math.Max(1, (int)span.TotalMinutes)}m";
    }

    public static IReadOnlyList<WorldInfo> ParseWorlds(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateArray()
            .Select(item => new WorldInfo(item.GetProperty("id").GetInt32(), item.GetProperty("name").GetString() ?? "",
                item.GetProperty("datacenter_id").GetInt32(), item.GetProperty("datacenter_name").GetString() ?? ""))
            .ToList();
    }

    public static WorldDetail ParseWorldDetail(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var districts = root.GetProperty("districts").EnumerateArray().Select(district =>
            new DistrictDetail(district.GetProperty("id").GetInt32(), district.GetProperty("name").GetString() ?? "",
                district.GetProperty("open_plots").EnumerateArray().Select(ParsePlot).ToList())).ToList();
        return new WorldDetail(root.GetProperty("id").GetInt32(), root.GetProperty("name").GetString() ?? "", districts);
    }

    // PaissaDB's ward and plot IDs are zero-indexed; the game numbers both from one.
    private static Plot ParsePlot(JsonElement plot) => new(
        plot.GetProperty("world_id").GetInt32(), plot.GetProperty("district_id").GetInt32(),
        plot.GetProperty("ward_number").GetInt32() + 1, plot.GetProperty("plot_number").GetInt32() + 1,
        plot.GetProperty("size").GetInt32(), plot.GetProperty("price").GetInt64(),
        plot.GetProperty("last_updated_time").GetDouble(), plot.GetProperty("purchase_system").GetInt32(),
        OptionalInt(plot, "lotto_entries"), OptionalInt(plot, "lotto_phase"), OptionalLong(plot, "lotto_phase_until"));

    private static int? OptionalInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;

    private static long? OptionalLong(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt64() : null;
}

internal sealed class PlotFilter
{
    public HashSet<int> Sizes { get; } = [];
    public HashSet<int> Districts { get; } = [];
    public int Ward { get; set; }
    public OwnerFilter Owner { get; set; }
    public bool OnlyActionable { get; set; }

    public bool Matches(Plot plot, DateTimeOffset now) =>
        (Sizes.Count == 0 || Sizes.Contains(plot.Size)) &&
        (Districts.Count == 0 || Districts.Contains(plot.DistrictId)) &&
        (Ward == 0 || plot.WardNumber == Ward) &&
        OwnerMatches(Owner, plot) &&
        (!OnlyActionable || Housing.GetAvailability(plot, now).IsActionable);

    public static bool OwnerMatches(OwnerFilter owner, Plot plot) => owner switch
    {
        OwnerFilter.Private => (plot.PurchaseSystem & Housing.PrivateFlag) != 0,
        OwnerFilter.FreeCompany => (plot.PurchaseSystem & Housing.FreeCompanyFlag) != 0,
        _ => true,
    };
}

internal enum MatchKind
{
    Tracked,
    Preferred,
    NonPreferred,
}

internal sealed record PlotMatch(Plot Plot, MatchKind Kind, Availability Availability);

internal static class Matcher
{
    public static List<PlotMatch> FindMatches(IEnumerable<Plot> plots, Configuration config, int lookingForWorldId, DateTimeOffset now)
    {
        var matches = new List<PlotMatch>();
        foreach (var plot in plots)
        {
            var kind = Classify(plot, config, lookingForWorldId);
            if (kind != null)
                matches.Add(new PlotMatch(plot, kind.Value, Housing.GetAvailability(plot, now)));
        }
        return matches
            .OrderBy(match => match.Kind)
            .ThenBy(match => match.Plot.DistrictId)
            .ThenBy(match => match.Plot.WardNumber)
            .ThenBy(match => match.Plot.PlotNumber)
            .ToList();
    }

    public static MatchKind? Classify(Plot plot, Configuration config, int lookingForWorldId)
    {
        if (config.Tracked.Any(rule => rule.Matches(plot)))
            return MatchKind.Tracked;
        var look = config.LookingFor;
        if (!look.Enabled || plot.WorldId != lookingForWorldId)
            return null;
        if (look.Sizes.Count > 0 && !look.Sizes.Contains(plot.Size))
            return null;
        if (!PlotFilter.OwnerMatches(look.Owner, plot))
            return null;
        if (look.Districts.Count == 0 || look.Districts.Contains(plot.DistrictId))
            return MatchKind.Preferred;
        return look.ShowNonPreferredDistricts ? MatchKind.NonPreferred : null;
    }
}

internal enum BiddingState
{
    Open,
    Closed,
    Unknown,
}

internal sealed record BiddingSummary(BiddingState State, DateTimeOffset? EstimatedStart, DateTimeOffset? End, DateTimeOffset? NextStart);

internal static class Bidding
{
    public static BiddingSummary Summarize(IEnumerable<Plot> plots, DateTimeOffset now)
    {
        var current = plots
            .Where(plot => (plot.PurchaseSystem & Housing.LotteryFlag) != 0 && plot.LottoPhase is 1 or 2 or 3 && plot.LottoPhaseUntil.HasValue)
            .Select(plot => (Phase: plot.LottoPhase!.Value, Until: DateTimeOffset.FromUnixTimeSeconds(plot.LottoPhaseUntil!.Value)))
            .Where(item => item.Until > now)
            .ToList();

        var open = MostCommon(current.Where(item => item.Phase == 1).Select(item => item.Until));
        if (open != null)
            return new BiddingSummary(BiddingState.Open, open.Value.AddDays(-Housing.EntryDays), open, open.Value.AddDays(Housing.ResultsDays));

        var closed = MostCommon(current.Where(item => item.Phase is 2 or 3).Select(item => item.Until));
        if (closed != null)
            return new BiddingSummary(BiddingState.Closed, null, null, closed);

        return new BiddingSummary(BiddingState.Unknown, null, null, null);
    }

    private static DateTimeOffset? MostCommon(IEnumerable<DateTimeOffset> values)
    {
        var groups = values.GroupBy(value => value).OrderByDescending(group => group.Count()).ThenBy(group => group.Key).ToList();
        return groups.Count == 0 ? null : groups[0].Key;
    }
}
