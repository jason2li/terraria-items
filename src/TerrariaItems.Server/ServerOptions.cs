using TerrariaItems.Sync;

namespace TerrariaItems.Server;

/// <summary>Settings, read from environment variables (or any other ASP.NET configuration source).</summary>
public sealed record ServerOptions
{
    /// <summary>DATA_DIR: dataset JSON, icons, wiki cache and sync report. Mount this as a volume.</summary>
    public required string DataDir { get; init; }

    /// <summary>SYNC_INTERVAL_HOURS: hours between automatic syncs. 0 = only sync when there is no data yet.</summary>
    public required TimeSpan Interval { get; init; }

    /// <summary>How soon to try again after a failed sync.</summary>
    public required TimeSpan Retry { get; init; }

    /// <summary>A random delay added to each scheduled sync, so many installs don't all hit the wiki at once.</summary>
    public required TimeSpan MaxJitter { get; init; }

    /// <summary>How long raw wiki responses are reused. Short, so a retry after a failure resumes cheaply.</summary>
    public required double CacheHours { get; init; }

    /// <summary>SYNC_MAX_DROP_PERCENT: reject a sync whose item/recipe counts fall more than this versus the last one.</summary>
    public required double MaxDropPercent { get; init; }

    public static ServerOptions From(IConfiguration config)
    {
        var intervalHours = Math.Max(0, Number(config["SYNC_INTERVAL_HOURS"], 24));
        if (intervalHours is > 0 and < 1) intervalHours = 1; // be kind to the wiki
        var interval = TimeSpan.FromHours(intervalHours);
        return new ServerOptions
        {
            DataDir = config["DATA_DIR"] is { Length: > 0 } dir ? dir : "data",
            Interval = interval,
            Retry = interval > TimeSpan.Zero && interval < TimeSpan.FromHours(1) ? interval : TimeSpan.FromHours(1),
            MaxJitter = TimeSpan.FromMinutes(Math.Max(0, Number(config["SYNC_JITTER_MINUTES"], 15))),
            CacheHours = interval > TimeSpan.Zero ? Math.Min(6, intervalHours / 2) : 6,
            MaxDropPercent = Number(config["SYNC_MAX_DROP_PERCENT"], DatasetGuard.DefaultMaxDropPercent),
        };
    }

    private static double Number(string? value, double fallback) =>
        double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
}
