using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TerrariaItems.Sync.Data;
using TerrariaItems.Sync.Model;

namespace TerrariaItems.Sync.Export;

/// <summary>One file of the website (everything except icons).</summary>
public sealed record SiteAsset(string Name, byte[] Content, string ContentType)
{
    public string Hash { get; } = SiteAssets.Hash(Content);
}

/// <summary>
/// Builds the website files: the embedded template (index.html, app.js, styles.css) plus data.js.
/// index.html references the other files with a content hash (data.js?v=…), so browsers fetch the new
/// data after a sync instead of reusing a cached copy.
/// </summary>
public static class SiteAssets
{
    public const string Index = "index.html";
    public const string DataJs = "data.js";

    public static List<SiteAsset> Build(Dataset dataset)
    {
        var assets = Template().ToDictionary(a => a.Name);
        var json = JsonSerializer.Serialize(dataset, DataStore.Options(indented: false));
        // data.js is a classic script so the page also works from file://, where fetch() of local JSON is blocked.
        assets[DataJs] = new SiteAsset(DataJs, Encoding.UTF8.GetBytes("window.TERRARIA_DATA=" + json + ";\n"), ContentType(DataJs));

        var html = Encoding.UTF8.GetString(assets[Index].Content);
        foreach (var asset in assets.Values.Where(a => a.Name != Index))
            html = html.Replace($"=\"{asset.Name}\"", $"=\"{asset.Name}?v={asset.Hash}\"");
        assets[Index] = new SiteAsset(Index, Encoding.UTF8.GetBytes(html), ContentType(Index));

        // index.html last: when written to disk in this order, the page never points at files that aren't there yet.
        return assets.Values.OrderBy(a => a.Name == Index).ThenBy(a => a.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>The website template files embedded in this assembly.</summary>
    public static IEnumerable<SiteAsset> Template()
    {
        var assembly = typeof(SiteAssets).Assembly;
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith("site/")))
        {
            using var input = assembly.GetManifestResourceStream(resource)!;
            using var buffer = new MemoryStream();
            input.CopyTo(buffer);
            var name = resource["site/".Length..];
            yield return new SiteAsset(name, buffer.ToArray(), ContentType(name));
        }
    }

    public static string Hash(ReadOnlySpan<byte> content) =>
        Convert.ToHexString(SHA256.HashData(content))[..12].ToLowerInvariant();

    public static string ContentType(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".png" => "image/png",
        ".svg" => "image/svg+xml",
        _ => "application/octet-stream",
    };
}
