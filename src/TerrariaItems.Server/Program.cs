using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using TerrariaItems.Sync;
using TerrariaItems.Sync.Export;

namespace TerrariaItems.Server;

/// <summary>
/// Serves the Terraria Items website and keeps it up to date by syncing from the wiki on a schedule.
/// The site is the same static SPA as the zip export; it is held in memory and swapped after each sync.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Contains("--healthcheck")) return await HealthCheckAsync();

        var builder = WebApplication.CreateSlimBuilder(args);
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o =>
        {
            o.SingleLine = true;
            o.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
        });
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);

        var options = ServerOptions.From(builder.Configuration);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<SiteHost>();
        builder.Services.AddHostedService<SyncService>();
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(8));

        var app = builder.Build();
        var site = app.Services.GetRequiredService<SiteHost>();
        var iconsDir = Path.GetFullPath(DataPaths.Icons(options.DataDir));
        Directory.CreateDirectory(iconsDir);

        app.Use(async (ctx, next) =>
        {
            var h = ctx.Response.Headers;
            h.XContentTypeOptions = "nosniff";
            h["Referrer-Policy"] = "no-referrer";
            h.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'self'";
            await next();
        });

        // Icons straight from the data folder (images only; the folder also holds manifest.json).
        var imageTypes = new FileExtensionContentTypeProvider(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = "image/png", [".gif"] = "image/gif", [".jpg"] = "image/jpeg", [".webp"] = "image/webp",
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            RequestPath = "/icons",
            FileProvider = new PhysicalFileProvider(iconsDir),
            ContentTypeProvider = imageTypes,
            OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "public, max-age=86400",
        });

        app.MapGet("/healthz", () => Results.Text("ok"));
        app.MapGet("/api/status", () => Results.Json(site.Status(), JsonOptions));
        app.MapMethods("/", ["GET", "HEAD"], (HttpContext ctx) => ServeAsync(ctx, site, SiteAssets.Index));
        app.MapMethods("/{file}", ["GET", "HEAD"], (HttpContext ctx, string file) => ServeAsync(ctx, site, file));

        await app.RunAsync();
        return 0;
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static async Task ServeAsync(HttpContext ctx, SiteHost site, string file)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        var current = site.Current;

        if (current == null)
        {
            if (file is SiteAssets.Index) await WriteStatusPageAsync(ctx, site.Status());
            else res.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }
        if (!current.Assets.TryGetValue(file, out var asset))
        {
            res.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        // index.html links to the other files with ?v=<hash>; those URLs never change content, so cache them for good.
        res.Headers.CacheControl = file != SiteAssets.Index && req.Query.ContainsKey("v")
            ? "public, max-age=31536000, immutable"
            : "no-cache";
        res.Headers.Vary = "Accept-Encoding";

        var accept = req.Headers.AcceptEncoding.ToString();
        var (body, encoding) =
            asset.Brotli != null && Accepts(accept, "br") ? (asset.Brotli, "br") :
            asset.Gzip != null && Accepts(accept, "gzip") ? (asset.Gzip, "gzip") :
            (asset.Raw, (string?)null);

        var etag = $"\"{asset.Hash}{(encoding == null ? "" : "-" + encoding)}\"";
        res.Headers.ETag = etag;
        if (req.Headers.IfNoneMatch.ToString().Contains(etag))
        {
            res.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        res.ContentType = asset.ContentType;
        if (encoding != null) res.Headers.ContentEncoding = encoding;
        res.ContentLength = body.Length;
        if (HttpMethods.IsHead(req.Method)) return;
        await res.Body.WriteAsync(body, ctx.RequestAborted);
    }

    /// <summary>True if the Accept-Encoding header allows the encoding (and doesn't give it q=0).</summary>
    internal static bool Accepts(string acceptEncoding, string encoding)
    {
        foreach (var part in acceptEncoding.Split(','))
        {
            var pieces = part.Split(';');
            if (!pieces[0].Trim().Equals(encoding, StringComparison.OrdinalIgnoreCase)) continue;
            var q = pieces.Skip(1).Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("q="));
            return q == null || !double.TryParse(q[2..], System.Globalization.CultureInfo.InvariantCulture, out var v) || v > 0;
        }
        return false;
    }

    /// <summary>Shown instead of the site until the first sync has finished.</summary>
    private static async Task WriteStatusPageAsync(HttpContext ctx, SyncStatus status)
    {
        var message = status.State switch
        {
            "syncing" => "The first sync from the Terraria wiki is running. It downloads about 6,000 items and icons and takes roughly half an hour.",
            "failed" => $"The first sync failed: {WebUtility.HtmlEncode(status.LastError)}. It will be retried"
                        + (status.NextSync is { } n ? $" at {n.ToLocalTime():HH:mm}" : "") + ". Check the container log for details.",
            _ => "Waiting for the first sync to start.",
        };
        ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers.RetryAfter = "30";
        ctx.Response.ContentType = "text/html; charset=utf-8";
        await ctx.Response.WriteAsync($$"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><meta http-equiv="refresh" content="30">
            <meta name="viewport" content="width=device-width, initial-scale=1"><title>Terraria Items — syncing</title>
            <style>body{font:16px/1.5 system-ui,sans-serif;background:#14161f;color:#e6e6ef;display:grid;place-items:center;min-height:90vh;margin:0}
            main{max-width:34rem;padding:2rem}h1{font-size:1.4rem}p{color:#b8bccc}</style></head>
            <body><main><h1>Terraria Items is getting ready</h1><p>{{message}}</p>
            <p>This page refreshes by itself every 30 seconds.</p></main></body></html>
            """);
    }

    private static async Task<int> HealthCheckAsync()
    {
        var ports = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS");
        var port = ports?.Split(';', ',')[0].Trim() is { Length: > 0 } p ? p : "8080";
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        try
        {
            using var response = await http.GetAsync($"http://127.0.0.1:{port}/healthz");
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch
        {
            return 1;
        }
    }
}
