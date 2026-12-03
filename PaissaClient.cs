using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace HouseHuntersEorzea;

internal sealed record WorldSnapshot(DateTimeOffset FetchedAt, IReadOnlyList<Plot> Plots, string WorldName);

internal sealed class PaissaClient : IDisposable
{
    private static readonly Uri BaseUri = new("https://paissadb.zhu.codes/");
    private readonly HttpClient http;
    private readonly ConcurrentDictionary<int, WorldSnapshot> snapshots = new();
    private readonly SemaphoreSlim gate = new(1, 1);

    public PaissaClient(string version)
    {
        http = new HttpClient { BaseAddress = BaseUri, Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"HouseHuntersEorzea/{version}");
    }

    public IReadOnlyList<WorldInfo> Worlds { get; private set; } = [];
    public string? LastError { get; private set; }
    public bool IsBusy => Volatile.Read(ref busy) > 0;
    private int busy;

    public WorldSnapshot? Snapshot(int worldId) => snapshots.TryGetValue(worldId, out var snapshot) ? snapshot : null;

    public async Task<bool> LoadWorldsAsync(CancellationToken token)
    {
        try
        {
            Interlocked.Increment(ref busy);
            var json = await http.GetStringAsync("worlds", token).ConfigureAwait(false);
            Worlds = Housing.ParseWorlds(json).OrderBy(world => world.DatacenterName).ThenBy(world => world.Name).ToList();
            LastError = null;
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (!token.IsCancellationRequested)
                LastError = $"Could not load the world list: {ex.Message}";
            return false;
        }
        finally
        {
            Interlocked.Decrement(ref busy);
        }
    }

    public async Task<WorldSnapshot?> RefreshWorldAsync(int worldId, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Interlocked.Increment(ref busy);
            var json = await http.GetStringAsync($"worlds/{worldId}", token).ConfigureAwait(false);
            var detail = Housing.ParseWorldDetail(json);
            var snapshot = new WorldSnapshot(DateTimeOffset.UtcNow, detail.Districts.SelectMany(district => district.OpenPlots).ToList(), detail.Name);
            snapshots[worldId] = snapshot;
            LastError = null;
            return snapshot;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (!token.IsCancellationRequested)
                LastError = $"Could not load house listings: {ex.Message}";
            return null;
        }
        finally
        {
            Interlocked.Decrement(ref busy);
            gate.Release();
        }
    }

    public void Dispose()
    {
        http.Dispose();
        gate.Dispose();
    }
}
