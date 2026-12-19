using System.Collections.Concurrent;
using System.Text.Json;
using TerrariaItems.Sync.Model;
using TerrariaItems.Sync.Wiki;

namespace TerrariaItems.Sync.Import;

/// <summary>
/// Downloads item sprites to data/icons/&lt;id&gt;.&lt;ext&gt; and mob images to data/icons/npc-&lt;name&gt;.&lt;ext&gt;,
/// skipping files whose sha1 is unchanged.
/// </summary>
public static class IconDownloader
{
    private sealed record ManifestEntry(string File, string Sha1);

    /// <summary>Something that needs an image: a key (file name stem), the wiki file, and where to store the result.</summary>
    private sealed record Target(string Key, string Label, string? ImageFile, Action<string?> SetIcon, Func<string?> GetIcon);

    public static async Task DownloadAsync(WikiClient wiki, List<Item> items, List<Npc> npcs, string iconsDir, bool force, CancellationToken ct)
    {
        Directory.CreateDirectory(iconsDir);
        var manifestPath = Path.Combine(iconsDir, "manifest.json");
        var manifest = File.Exists(manifestPath) && !force
            ? JsonSerializer.Deserialize<Dictionary<string, ManifestEntry>>(await File.ReadAllTextAsync(manifestPath, ct)) ?? []
            : [];

        var targets = items.Select(i => new Target(i.Id.ToString(), i.Name, i.ImageFile, v => i.Icon = v, () => i.Icon))
            .Concat(npcs.Select(n => new Target(n.IconKey, n.Name, n.ImageFile, v => n.Icon = v, () => n.Icon)))
            .ToList();
        var info = await wiki.ImageInfoAsync(targets.Select(t => t.ImageFile).OfType<string>(), ct);

        var todo = new List<(Target Target, string Url, string Sha1, string File)>();
        foreach (var t in targets)
        {
            if (t.ImageFile == null || !info.TryGetValue(t.ImageFile, out var img)) continue;
            var ext = Path.GetExtension(new Uri(img.Url).AbsolutePath).ToLowerInvariant();
            if (ext is not (".png" or ".gif" or ".jpg" or ".webp")) ext = ".png";
            var file = t.Key + ext;
            t.SetIcon("icons/" + file);
            if (manifest.TryGetValue(t.Key, out var m) && m.Sha1 == img.Sha1 && m.File == file &&
                File.Exists(Path.Combine(iconsDir, file)))
                continue;
            todo.Add((t, img.Url, img.Sha1, file));
        }

        Console.WriteLine($"  icons: {targets.Count(t => t.GetIcon() != null)} known, {todo.Count} to download");

        // Several items can share one sprite; download each URL once.
        var bytesByUrl = new ConcurrentDictionary<string, Task<byte[]>>();
        var done = 0;
        var failed = 0;
        var progress = new ConsoleProgress();
        var updated = new ConcurrentDictionary<string, ManifestEntry>(manifest);
        await Parallel.ForEachAsync(todo, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct }, async (t, token) =>
        {
            try
            {
                var bytes = await bytesByUrl.GetOrAdd(t.Url, u => wiki.DownloadAsync(u, token));
                await File.WriteAllBytesAsync(Path.Combine(iconsDir, t.File), bytes, token);
                updated[t.Target.Key] = new ManifestEntry(t.File, t.Sha1);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Interlocked.Increment(ref failed);
                Console.WriteLine($"\n  ! icon for {t.Target.Label} failed: {ex.Message}");
            }
            var n = Interlocked.Increment(ref done);
            if (n % 25 == 0 || n == todo.Count) progress.Report($"  icons: {n}/{todo.Count}");

            // Save progress periodically so an interrupted run resumes where it left off.
            if (n % 500 == 0) await SaveManifestAsync(manifestPath, updated, token);
        });
        progress.Done();
        await SaveManifestAsync(manifestPath, updated, ct);
        if (failed > 0) Console.WriteLine($"  ! {failed} icons failed to download (re-run sync to retry)");

        // Anything whose image could not be fetched should not point at a missing file.
        foreach (var t in targets)
            if (t.GetIcon() is { } icon && !File.Exists(Path.Combine(iconsDir, icon["icons/".Length..])))
                t.SetIcon(null);
    }

    private static readonly SemaphoreSlim ManifestLock = new(1, 1);

    private static async Task SaveManifestAsync(string path, ConcurrentDictionary<string, ManifestEntry> manifest, CancellationToken ct)
    {
        await ManifestLock.WaitAsync(ct);
        try
        {
            // Numeric keys (items) first in id order, then npc-… keys.
            var sorted = manifest.OrderBy(kv => int.TryParse(kv.Key, out var id) ? id : int.MaxValue)
                .ThenBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary();
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(sorted, new JsonSerializerOptions { WriteIndented = true }), ct);
        }
        finally
        {
            ManifestLock.Release();
        }
    }
}
