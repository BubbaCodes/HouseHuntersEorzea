using System;
using System.Collections.Generic;
using System.Linq;
using HouseHuntersEorzea;
using Xunit;

namespace Dalamud.Configuration
{
    public interface IPluginConfiguration
    {
        int Version { get; set; }
    }
}

public class HousingTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_796_000_000);

    private static Plot MakePlot(int district = 339, int ward = 1, int number = 1, int size = 0, int system = 5,
        int? phase = 1, long? until = 1_796_310_000, int world = 404, int? entries = 3) =>
        new(world, district, ward, number, size, 3_000_000, 1_796_000_000, system, entries, phase, until);

    [Fact]
    public void ParsesWorldDetailConvertingZeroIndexedCoordinates()
    {
        const string json = """
            {"id":404,"name":"Marilith","num_open_plots":2,"oldest_plot_time":1.0,"districts":[
              {"id":339,"name":"Mist","num_open_plots":2,"oldest_plot_time":1.0,"open_plots":[
                {"world_id":404,"district_id":339,"ward_number":20,"plot_number":44,"size":0,"price":3750000,
                 "last_updated_time":1796008343.23,"first_seen_time":1.0,"est_time_open_min":0.0,"est_time_open_max":0.0,
                 "purchase_system":7,"lotto_entries":0,"lotto_phase":3,"lotto_phase_until":1796655600},
                {"world_id":404,"district_id":339,"ward_number":11,"plot_number":8,"size":1,"price":9000000,
                 "last_updated_time":1.0,"first_seen_time":1.0,"est_time_open_min":0.0,"est_time_open_max":0.0,
                 "purchase_system":4,"lotto_entries":null,"lotto_phase":null,"lotto_phase_until":null}]}]}
            """;
        var detail = Housing.ParseWorldDetail(json);
        var plots = detail.Districts.Single().OpenPlots;
        Assert.Equal("Marilith", detail.Name);
        Assert.Equal(21, plots[0].WardNumber);
        Assert.Equal(45, plots[0].PlotNumber);
        Assert.Equal("Mist, Ward 21, Plot 45", Housing.Location(plots[0]));
        Assert.Equal(3, plots[0].LottoPhase);
        Assert.Equal(1_796_655_600, plots[0].LottoPhaseUntil);
        Assert.Equal(12, plots[1].WardNumber);
        Assert.Equal(9, plots[1].PlotNumber);
        Assert.Null(plots[1].LottoPhase);
        Assert.Null(plots[1].LottoEntries);
    }

    [Theory]
    [InlineData(5, "Private only")]
    [InlineData(3, "Free Company only")]
    [InlineData(7, "Private or Free Company")]
    public void DescribesWhoCanBuy(int system, string expected) => Assert.Equal(expected, Housing.OwnerLabel(system));

    [Fact]
    public void AvailabilityIgnoresExpiredLotteryData()
    {
        Assert.Equal(AvailabilityKind.AcceptingEntries, Housing.GetAvailability(MakePlot(), Now).Kind);
        Assert.Equal(AvailabilityKind.Unknown, Housing.GetAvailability(MakePlot(until: 1_795_000_000), Now).Kind);
        Assert.Equal(AvailabilityKind.NotAccepting, Housing.GetAvailability(MakePlot(phase: 3), Now).Kind);
        Assert.Equal(AvailabilityKind.FirstComeFirstServed, Housing.GetAvailability(MakePlot(system: 4, phase: null, until: null), Now).Kind);
        Assert.False(Housing.GetAvailability(MakePlot(phase: 2), Now).IsActionable);
    }

    [Fact]
    public void LookingForSeparatesPreferredAndNonPreferredDistricts()
    {
        var config = new Configuration();
        config.LookingFor.Enabled = true;
        config.LookingFor.Sizes.Add(0);
        config.LookingFor.Districts.Add(339);
        var plots = new[] { MakePlot(339), MakePlot(341), MakePlot(339, size: 2) };

        var matches = Matcher.FindMatches(plots, config, 404, Now);
        Assert.Single(matches);
        Assert.Equal(MatchKind.Preferred, matches[0].Kind);

        config.LookingFor.ShowNonPreferredDistricts = true;
        matches = Matcher.FindMatches(plots, config, 404, Now);
        Assert.Equal(new[] { MatchKind.Preferred, MatchKind.NonPreferred }, matches.Select(m => m.Kind));
        Assert.Empty(Matcher.FindMatches(plots, config, 22, Now));
    }

    [Fact]
    public void LookingForRespectsBuyerType()
    {
        var config = new Configuration();
        config.LookingFor.Enabled = true;
        config.LookingFor.OwnerValue = (int)OwnerFilter.FreeCompany;
        Assert.Empty(Matcher.FindMatches([MakePlot(system: 5)], config, 404, Now));
        Assert.Single(Matcher.FindMatches([MakePlot(system: 7)], config, 404, Now));
    }

    [Fact]
    public void TrackedRulesMatchSpecificPlotsOrWildcardsOnTheirOwnWorld()
    {
        var config = new Configuration();
        config.Tracked.Add(new TrackedPlot { WorldId = 404, District = 341, Ward = 0, PlotNumber = 12, Size = -1 });
        var plots = new[] { MakePlot(341, ward: 9, number: 12), MakePlot(341, number: 13), MakePlot(341, number: 12, world: 22) };
        var matches = Matcher.FindMatches(plots, config, 22, Now);
        Assert.Single(matches);
        Assert.All(matches, m => Assert.Equal(MatchKind.Tracked, m.Kind));
        Assert.Equal(9, matches[0].Plot.WardNumber);
    }

    [Fact]
    public void BiddingSummaryUsesTheMostCommonFreshEndTime()
    {
        var plots = new[]
        {
            MakePlot(until: 1_796_310_000), MakePlot(until: 1_796_310_000), MakePlot(until: 1_796_320_000),
            MakePlot(until: 1_795_000_000), MakePlot(phase: 3, until: 1_796_655_600),
        };
        var summary = Bidding.Summarize(plots, Now);
        Assert.Equal(BiddingState.Open, summary.State);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_796_310_000), summary.End);
        Assert.Equal(summary.End!.Value.AddDays(-5), summary.EstimatedStart);
        Assert.Equal(summary.End.Value.AddDays(4), summary.NextStart);
    }

    [Fact]
    public void BiddingSummaryReportsClosedAndUnknown()
    {
        var closed = Bidding.Summarize([MakePlot(phase: 3, until: 1_796_655_600)], Now);
        Assert.Equal(BiddingState.Closed, closed.State);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_796_655_600), closed.NextStart);
        Assert.Equal(BiddingState.Unknown, Bidding.Summarize([MakePlot(until: 1_795_000_000)], Now).State);
        Assert.Equal(BiddingState.Unknown, Bidding.Summarize([], Now).State);
    }
}
