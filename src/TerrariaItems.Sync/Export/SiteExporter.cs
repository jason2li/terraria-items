using TerrariaItems.Sync.Model;

namespace TerrariaItems.Sync.Export;

/// <summary>
/// Writes the static site to a folder: index.html, app.js, styles.css, data.js and icons/.
/// The result opens straight from disk (file://) with no server.
/// Files are written so a browser that has the folder open never sees a half-finished site: new icons first,
/// then each file atomically (temp file + rename), index.html last, and stale icons removed at the end.
/// </summary>
public static class SiteExporter
{
    public static async Task ExportAsync(Dataset dataset, string iconsDir, string outDir, CancellationToken ct = default)
    {
        Directory.CreateDirectory(outDir);

        // Icons: copy new or changed files.
        var outIcons = Path.Combine(outDir, "icons");
        Directory.CreateDirectory(outIcons);
        var wanted = dataset.Items.Select(i => i.Icon).Concat(dataset.Npcs.Select(n => n.Icon))
            .OfType<string>().Select(i => i["icons/".Length..])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var copied = 0;
        foreach (var file in wanted)
        {
            var src = Path.Combine(iconsDir, file);
            var dst = Path.Combine(outIcons, file);
            if (!File.Exists(src)) continue;
            if (!File.Exists(dst) || new FileInfo(dst).Length != new FileInfo(src).Length || File.GetLastWriteTimeUtc(src) > File.GetLastWriteTimeUtc(dst))
            {
                File.Copy(src, dst + ".tmp", overwrite: true);
                File.Move(dst + ".tmp", dst, overwrite: true);
                copied++;
            }
        }

        var assets = SiteAssets.Build(dataset);
        foreach (var asset in assets)
        {
            var target = Path.Combine(outDir, asset.Name);
            await File.WriteAllBytesAsync(target + ".tmp", asset.Content, ct);
            File.Move(target + ".tmp", target, overwrite: true);
        }

        foreach (var stale in Directory.EnumerateFiles(outIcons).Where(f => !wanted.Contains(Path.GetFileName(f))))
            File.Delete(stale);

        var dataKb = assets.First(a => a.Name == SiteAssets.DataJs).Content.Length / 1024;
        Console.WriteLine($"  site written to {Path.GetFullPath(outDir)} (data.js {dataKb} KB, {wanted.Count} icons, {copied} updated)");
    }
}
