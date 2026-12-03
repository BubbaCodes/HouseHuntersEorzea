using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Command;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace HouseHuntersEorzea;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/househunters";
    private const int MaxLinkedMatches = 5;
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MinRefreshGap = TimeSpan.FromSeconds(20);

    [PluginService] private static IDalamudPluginInterface Interface { get; set; } = null!;
    [PluginService] private static ICommandManager Commands { get; set; } = null!;
    [PluginService] private static IFramework Framework { get; set; } = null!;
    [PluginService] private static IClientState ClientState { get; set; } = null!;
    [PluginService] private static IObjectTable Objects { get; set; } = null!;
    [PluginService] private static IChatGui Chat { get; set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly Configuration config;
    private readonly PaissaClient client;
    private readonly WindowSystem windows = new("HouseHuntersEorzea");
    private readonly MainWindow mainWindow;
    private readonly PlotWindow plotWindow;
    private readonly CancellationTokenSource cancellation = new();
    private readonly ConcurrentDictionary<int, DateTimeOffset> lastAttempt = new();
    private readonly List<DalamudLinkPayload> links = new();
    private volatile bool pendingLogin;
    private uint nextLinkId = 1;

    internal Configuration Config => config;
    internal PaissaClient Client => client;
    internal PlotWindow PlotDetails => plotWindow;

    public Plugin()
    {
        config = Interface.GetPluginConfig() as Configuration ?? new Configuration();
        client = new PaissaClient(typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "0");
        plotWindow = new PlotWindow(this);
        mainWindow = new MainWindow(this);
        windows.AddWindow(mainWindow);
        windows.AddWindow(plotWindow);

        Commands.AddHandler(Command, new CommandInfo((_, _) => mainWindow.Toggle())
        {
            HelpMessage = "Open House Hunters - Eorzea.",
        });
        ClientState.Login += OnLogin;
        Framework.Update += Update;
        Interface.UiBuilder.Draw += windows.Draw;
        Interface.UiBuilder.OpenMainUi += mainWindow.Toggle;
        Interface.UiBuilder.OpenConfigUi += mainWindow.Toggle;
        pendingLogin = ClientState.IsLoggedIn;
        _ = Task.Run(() => client.LoadWorldsAsync(cancellation.Token));
    }

    internal int HomeWorldId => (int)(Objects.LocalPlayer?.HomeWorld.RowId ?? 0);
    internal int ActiveWorldId => config.SelectedWorldId != 0 ? config.SelectedWorldId : HomeWorldId;

    internal string WorldName(int worldId) =>
        client.Worlds.FirstOrDefault(world => world.Id == worldId)?.Name ?? client.Snapshot(worldId)?.WorldName ?? $"World {worldId}";

    internal void Save() => Interface.SavePluginConfig(config);

    internal void RequestRefresh(int worldId, bool force)
    {
        if (worldId <= 0)
            return;
        var now = DateTimeOffset.UtcNow;
        if (lastAttempt.TryGetValue(worldId, out var last) && now - last < MinRefreshGap)
            return;
        var snapshot = client.Snapshot(worldId);
        if (!force && snapshot != null && now - snapshot.FetchedAt < StaleAfter)
            return;
        lastAttempt[worldId] = now;
        _ = Task.Run(() => client.RefreshWorldAsync(worldId, cancellation.Token));
    }

    private void OnLogin() => pendingLogin = true;

    private void Update(IFramework framework)
    {
        if (!pendingLogin || Objects.LocalPlayer == null)
            return;
        pendingLogin = false;
        if (!config.NotifyOnLogin && !config.ShowBiddingStatusOnLogin)
            return;
        var home = HomeWorldId;
        var active = ActiveWorldId;
        var tracked = config.Tracked.Select(rule => rule.WorldId);
        var worldIds = tracked.Append(home).Append(active).Where(id => id > 0).Distinct().ToList();
        _ = Task.Run(() => LoginCheckAsync(home, active, worldIds));
    }

    private async Task LoginCheckAsync(int home, int active, List<int> worldIds)
    {
        try
        {
            var token = cancellation.Token;
            if (client.Worlds.Count == 0)
                await client.LoadWorldsAsync(token).ConfigureAwait(false);
            foreach (var worldId in worldIds)
            {
                lastAttempt[worldId] = DateTimeOffset.UtcNow;
                await client.RefreshWorldAsync(worldId, token).ConfigureAwait(false);
                await Task.Delay(500, token).ConfigureAwait(false);
            }
            await Framework.RunOnFrameworkThread(() => PrintLoginMessages(home, active, worldIds)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Login house check failed");
        }
    }

    private void PrintLoginMessages(int home, int active, List<int> worldIds)
    {
        var now = DateTimeOffset.UtcNow;
        ClearLinks();
        if (client.LastError != null && worldIds.All(id => client.Snapshot(id) == null))
        {
            Chat.PrintError($"[House Hunters] {client.LastError}");
            return;
        }

        if (config.ShowBiddingStatusOnLogin && (client.Snapshot(home) ?? client.Snapshot(active)) is { } biddingSource)
            Chat.Print(BiddingMessage(biddingSource, now));

        if (!config.NotifyOnLogin)
            return;
        var matches = worldIds
            .Select(id => (WorldId: id, Snapshot: client.Snapshot(id)))
            .Where(item => item.Snapshot != null)
            .SelectMany(item => Matcher.FindMatches(item.Snapshot!.Plots, config, active, now))
            .Where(match => match.Availability.IsActionable)
            .ToList();
        if (matches.Count == 0)
            return;

        var builder = new SeStringBuilder().AddText($"[House Hunters] {matches.Count} matching plot{(matches.Count == 1 ? "" : "s")} found: ");
        foreach (var match in matches.Take(MaxLinkedMatches))
        {
            var plot = match.Plot;
            var world = WorldName(plot.WorldId);
            var link = Chat.AddChatLinkHandler(nextLinkId++, (_, _) => ShowPlot(plot, world));
            links.Add(link);
            var tag = match.Kind == MatchKind.NonPreferred ? " (other district)" : match.Kind == MatchKind.Tracked ? " (tracked)" : "";
            builder.Add(link).AddUiForeground(500)
                .AddText($"[{Housing.DistrictName(plot.DistrictId)} W{plot.WardNumber} P{plot.PlotNumber} {Housing.SizeName(plot.Size)}{tag}]")
                .AddUiForegroundOff().Add(RawPayload.LinkTerminator).AddText(" ");
        }
        if (matches.Count > MaxLinkedMatches)
            builder.AddText($"and {matches.Count - MaxLinkedMatches} more (type {Command}).");
        Chat.Print(builder.Build());
    }

    private string BiddingMessage(WorldSnapshot snapshot, DateTimeOffset now)
    {
        var summary = Bidding.Summarize(snapshot.Plots, now);
        var world = snapshot.WorldName;
        return summary.State switch
        {
            BiddingState.Open =>
                $"[House Hunters] Bidding on {world} is OPEN. It began about {Format(summary.EstimatedStart!.Value)} (estimated) and " +
                $"closes {Format(summary.End!.Value)} (in {Housing.FormatRemaining(summary.End.Value - now)}).",
            BiddingState.Closed =>
                $"[House Hunters] Bidding on {world} is closed. The next round is expected to begin about {Format(summary.NextStart!.Value)} " +
                $"(in {Housing.FormatRemaining(summary.NextStart.Value - now)}).",
            _ => $"[House Hunters] The bidding schedule for {world} is unknown; the community data may be out of date.",
        };
    }

    internal static string Format(DateTimeOffset time) => time.ToLocalTime().ToString("ddd MMM d, h:mm tt");

    internal void ShowPlot(Plot plot, string worldName) => plotWindow.Show(plot, worldName);

    private void ClearLinks()
    {
        if (links.Count == 0)
            return;
        Chat.RemoveChatLinkHandler();
        links.Clear();
    }

    public void Dispose()
    {
        cancellation.Cancel();
        ClientState.Login -= OnLogin;
        Framework.Update -= Update;
        Interface.UiBuilder.Draw -= windows.Draw;
        Interface.UiBuilder.OpenMainUi -= mainWindow.Toggle;
        Interface.UiBuilder.OpenConfigUi -= mainWindow.Toggle;
        Commands.RemoveHandler(Command);
        Chat.RemoveChatLinkHandler();
        windows.RemoveAllWindows();
        client.Dispose();
        cancellation.Dispose();
    }
}
