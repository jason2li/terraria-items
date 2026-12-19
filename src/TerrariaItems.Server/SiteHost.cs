using System.IO.Compression;
using TerrariaItems.Sync.Export;
using TerrariaItems.Sync.Model;

namespace TerrariaItems.Server;

/// <summary>A website file held in memory, pre-compressed so a 5 MB data.js costs nothing to serve repeatedly.</summary>
public sealed class ServedAsset
{
    public required string Name { get; init; }
    public required string ContentType { get; init; }
    public required string Hash { get; init; }
    public required byte[] Raw { get; init; }
    public byte[]? Gzip { get; init; }
    public byte[]? Brotli { get; init; }

    public static ServedAsset From(SiteAsset asset)
    {
        var compressible = asset.ContentType.StartsWith("text/") || asset.ContentType.StartsWith("application/json");
        return new ServedAsset
        {
            Name = asset.Name,
            ContentType = asset.ContentType,
            Hash = asset.Hash,
            Raw = asset.Content,
            Gzip = compressible ? Compress(asset.Content, s => new GZipStream(s, CompressionLevel.SmallestSize)) : null,
            Brotli = compressible ? Compress(asset.Content, s => new BrotliStream(s, CompressionLevel.Optimal)) : null,
        };
    }

    private static byte[] Compress(byte[] data, Func<Stream, Stream> wrap)
    {
        using var output = new MemoryStream();
        using (var z = wrap(output)) z.Write(data);
        return output.ToArray();
    }
}

/// <summary>The site currently being served. Replaced as a whole after each sync, so a visitor never sees a mix.</summary>
public sealed record PublishedSite(
    IReadOnlyDictionary<string, ServedAsset> Assets,
    DateTimeOffset GeneratedAt,
    int Items,
    int Recipes,
    string DataVersion);

public sealed record SyncStatus(
    string State,
    DateTimeOffset? LastSync,
    int? Items,
    int? Recipes,
    string? DataVersion,
    DateTimeOffset? NextSync,
    DateTimeOffset? LastFailure,
    string? LastError);

/// <summary>Holds the published site and the sync status; shared by the web endpoints and the sync service.</summary>
public sealed class SiteHost
{
    private volatile PublishedSite? _current;
    private readonly Lock _lock = new();

    public PublishedSite? Current => _current;
    public bool Syncing { get; private set; }
    public DateTimeOffset? NextSync { get; private set; }
    public DateTimeOffset? LastFailure { get; private set; }
    public string? LastError { get; private set; }

    public void Publish(Dataset dataset)
    {
        var assets = SiteAssets.Build(dataset).Select(ServedAsset.From).ToDictionary(a => a.Name, StringComparer.OrdinalIgnoreCase);
        _current = new PublishedSite(assets, dataset.GeneratedAt, dataset.Items.Count, dataset.Recipes.Count,
            assets[SiteAssets.DataJs].Hash);
    }

    public void SyncStarted() { lock (_lock) Syncing = true; }

    public void SyncSucceeded()
    {
        lock (_lock) { Syncing = false; LastError = null; LastFailure = null; }
    }

    public void SyncFailed(string error)
    {
        lock (_lock) { Syncing = false; LastError = error; LastFailure = DateTimeOffset.UtcNow; }
    }

    public void ScheduleNext(DateTimeOffset? next) { lock (_lock) NextSync = next; }

    public SyncStatus Status()
    {
        var site = _current;
        lock (_lock)
        {
            var state = Syncing ? "syncing" : site == null ? (LastError != null ? "failed" : "waiting") : "idle";
            return new SyncStatus(state, site?.GeneratedAt, site?.Items, site?.Recipes, site?.DataVersion,
                NextSync, LastFailure, LastError);
        }
    }
}
