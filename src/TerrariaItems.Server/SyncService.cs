using TerrariaItems.Sync;

namespace TerrariaItems.Server;

/// <summary>
/// Publishes the existing dataset at startup, then syncs from the wiki on a schedule. A sync that fails or
/// looks broken (see DatasetGuard) leaves the current site in place and is retried later.
/// </summary>
public sealed class SyncService(SiteHost site, ServerOptions options, ILogger<SyncService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield(); // let the web server start first
        Directory.CreateDirectory(options.DataDir);
        Directory.CreateDirectory(DataPaths.Icons(options.DataDir));

        var existing = await SyncRunner.TryLoadAsync(DataPaths.Json(options.DataDir), ct);
        if (existing != null)
        {
            site.Publish(existing);
            log.LogInformation("Serving {Items} items synced {Synced:yyyy-MM-dd HH:mm}", existing.Items.Count, existing.GeneratedAt.ToLocalTime());
        }
        else log.LogInformation("No data yet in {Dir}; starting the first sync (takes about half an hour)", Path.GetFullPath(options.DataDir));

        if (options.Interval <= TimeSpan.Zero) log.LogInformation("Automatic sync is off (SYNC_INTERVAL_HOURS=0)");

        while (!ct.IsCancellationRequested)
        {
            var current = site.Current;
            var next = Schedule.Next(DateTimeOffset.UtcNow, current?.GeneratedAt, site.LastFailure, options.Interval, options.Retry);
            if (next != null && current != null && site.LastFailure == null && next > DateTimeOffset.UtcNow)
                next += TimeSpan.FromSeconds(Random.Shared.NextDouble() * options.MaxJitter.TotalSeconds);
            site.ScheduleNext(next);

            if (next == null)
            {
                await Task.Delay(Timeout.Infinite, ct);
                return;
            }
            if (next > DateTimeOffset.UtcNow)
            {
                log.LogInformation("Next sync at {Next:yyyy-MM-dd HH:mm}", next.Value.ToLocalTime());
                await DelayUntil(next.Value, ct);
            }
            await SyncOnce(ct);
        }
    }

    private async Task SyncOnce(CancellationToken ct)
    {
        site.SyncStarted();
        site.ScheduleNext(null);
        log.LogInformation("Sync started");
        try
        {
            var dataset = await SyncRunner.RunAsync(new SyncOptions(options.DataDir, options.CacheHours,
                MaxDropPercent: options.MaxDropPercent), ct);
            site.Publish(dataset);
            site.SyncSucceeded();
            log.LogInformation("Sync finished: now serving {Items} items, {Recipes} recipes", dataset.Items.Count, dataset.Recipes.Count);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            site.SyncFailed("Stopped while syncing.");
            throw;
        }
        catch (SyncRejectedException ex)
        {
            site.SyncFailed(ex.Message);
            log.LogWarning("Sync rejected, still serving the previous data: {Problems}", string.Join("; ", ex.Problems));
        }
        catch (Exception ex)
        {
            site.SyncFailed(ex.Message);
            log.LogError(ex, "Sync failed; will retry in {Retry}", options.Retry);
        }
    }

    /// <summary>Task.Delay can't wait more than ~24 days, so wait in steps.</summary>
    private static async Task DelayUntil(DateTimeOffset when, CancellationToken ct)
    {
        TimeSpan left;
        while ((left = when - DateTimeOffset.UtcNow) > TimeSpan.Zero)
            await Task.Delay(left < TimeSpan.FromDays(1) ? left : TimeSpan.FromDays(1), ct);
    }
}

public static class Schedule
{
    /// <summary>When the next sync should start, or null for never.</summary>
    /// <param name="lastSuccess">When the data being served was generated; null when there is none.</param>
    /// <param name="lastFailure">When the last sync failed, if it failed after <paramref name="lastSuccess"/>.</param>
    public static DateTimeOffset? Next(DateTimeOffset now, DateTimeOffset? lastSuccess, DateTimeOffset? lastFailure,
        TimeSpan interval, TimeSpan retry)
    {
        static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

        // No data yet: sync now, and keep retrying until it works, even if automatic sync is off.
        if (lastSuccess == null) return lastFailure == null ? now : Max(now, lastFailure.Value + retry);
        if (interval <= TimeSpan.Zero) return null;
        if (lastFailure != null && lastFailure > lastSuccess) return Max(now, lastFailure.Value + retry);
        return Max(now, lastSuccess.Value + interval);
    }
}
