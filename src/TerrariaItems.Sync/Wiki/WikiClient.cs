using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TerrariaItems.Sync.Model;

namespace TerrariaItems.Sync.Wiki;

/// <summary>
/// Polite client for the terraria.wiki.gg MediaWiki API.
/// Serializes requests with a minimum interval, retries transient failures, and caches API responses on disk.
/// </summary>
public sealed class WikiClient : IDisposable
{
    private const int MaxAttempts = 8;

    // Minimum gap between request starts. Grows when the wiki answers 429 (rate limited) and slowly recovers.
    private TimeSpan _apiInterval = TimeSpan.FromMilliseconds(700);
    private TimeSpan _fileInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MaxInterval = TimeSpan.FromSeconds(4);
    private DateTime _pauseUntil = DateTime.MinValue;

    private readonly HttpClient _http;
    private readonly string? _cacheDir;
    private readonly TimeSpan _cacheTtl;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _lastRequest = DateTime.MinValue;

    public int RequestCount { get; private set; }
    public int CacheHits { get; private set; }

    public WikiClient(string? cacheDir, TimeSpan cacheTtl)
    {
        _cacheDir = cacheDir;
        _cacheTtl = cacheTtl;
        if (_cacheDir != null) Directory.CreateDirectory(_cacheDir);

        _http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        { Timeout = TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("TerrariaItemsSync/1.0 (personal item-database tool; low request rate)");
    }

    /// <summary>Calls api.php with the given parameters (format/formatversion are added) and returns the parsed JSON.</summary>
    public async Task<JsonNode> ApiAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default)
    {
        var query = new SortedDictionary<string, string>(parameters.ToDictionary(), StringComparer.Ordinal)
        {
            ["format"] = "json",
            ["formatversion"] = "2",
            ["maxlag"] = "5",
        };
        var url = WikiConstants.BaseUrl + "/api.php?" +
                  string.Join("&", query.Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value)));

        var cachePath = _cacheDir == null ? null : Path.Combine(_cacheDir, Sha1(url) + ".json");
        if (cachePath != null && File.Exists(cachePath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath) < _cacheTtl)
        {
            CacheHits++;
            return JsonNode.Parse(await File.ReadAllTextAsync(cachePath, ct))!;
        }

        for (var attempt = 1; ; attempt++)
        {
            string body;
            try
            {
                using var response = await SendThrottledAsync(url, isFile: false, ct);
                ThrowIfTransient(response);
                response.EnsureSuccessStatusCode();
                body = await response.Content.ReadAsStringAsync(ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested && attempt < MaxAttempts)
            {
                await BackoffAsync(attempt, ex, ct);
                continue;
            }

            var json = JsonNode.Parse(body)!;
            if (json["error"] is JsonNode error)
            {
                var code = error["code"]?.GetValue<string>() ?? "";
                if (attempt < MaxAttempts && (code == "maxlag" || code.Contains("internal_api_error") || code == "ratelimited"))
                {
                    await BackoffAsync(attempt, new HttpRequestException(code), ct);
                    continue;
                }
                throw new InvalidOperationException($"Wiki API error '{code}': {error["info"]} ({url})");
            }

            if (cachePath != null) await File.WriteAllTextAsync(cachePath, body, ct);
            return json;
        }
    }

    /// <summary>Runs a Cargo query, paging through all rows. Field aliases become the dictionary keys.</summary>
    public async Task<List<Dictionary<string, string>>> CargoQueryAsync(
        string table, string fields, string? where = null, CancellationToken ct = default)
    {
        const int pageSize = 500;
        var rows = new List<Dictionary<string, string>>();
        var progress = new ConsoleProgress();
        for (var offset = 0; ; offset += pageSize)
        {
            var p = new Dictionary<string, string>
            {
                ["action"] = "cargoquery",
                ["tables"] = table,
                ["fields"] = fields,
                ["order_by"] = "_ID",
                ["limit"] = pageSize.ToString(),
                ["offset"] = offset.ToString(),
            };
            if (!string.IsNullOrEmpty(where)) p["where"] = where;

            var json = await ApiAsync(p, ct);
            var page = json["cargoquery"]?.AsArray() ?? [];
            foreach (var entry in page)
            {
                var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (entry?["title"] is JsonObject obj)
                    foreach (var (key, value) in obj)
                        row[key] = value is JsonValue v ? v.ToString() : value?.ToJsonString() ?? "";
                rows.Add(row);
            }
            progress.Report($"  {table}: {rows.Count} rows");
            if (page.Count < pageSize) break;
        }
        progress.Done();
        return rows;
    }

    /// <summary>Returns the rendered HTML of a page (action=parse).</summary>
    public async Task<string?> ParseHtmlAsync(string page, CancellationToken ct = default)
    {
        var json = await ApiAsync(new Dictionary<string, string>
        {
            ["action"] = "parse", ["page"] = page, ["prop"] = "text", ["disablelimitreport"] = "1",
        }, ct);
        return json["parse"]?["text"]?.GetValue<string>();
    }

    /// <summary>Returns the raw wikitext of a page.</summary>
    public async Task<string?> WikitextAsync(string page, CancellationToken ct = default)
    {
        var json = await ApiAsync(new Dictionary<string, string>
        {
            ["action"] = "parse", ["page"] = page, ["prop"] = "wikitext",
        }, ct);
        return json["parse"]?["wikitext"]?.GetValue<string>();
    }

    /// <summary>Lists all page titles in a category (follows continuation).</summary>
    public async Task<List<string>> CategoryMembersAsync(string category, int? ns = null, CancellationToken ct = default)
    {
        var titles = new List<string>();
        string? cont = null;
        do
        {
            var p = new Dictionary<string, string>
            {
                ["action"] = "query", ["list"] = "categorymembers", ["cmtitle"] = category, ["cmlimit"] = "500",
            };
            if (ns != null) p["cmnamespace"] = ns.Value.ToString();
            if (cont != null) p["cmcontinue"] = cont;
            var json = await ApiAsync(p, ct);
            foreach (var m in json["query"]?["categorymembers"]?.AsArray() ?? [])
                titles.Add(m!["title"]!.GetValue<string>());
            cont = json["continue"]?["cmcontinue"]?.GetValue<string>();
        } while (cont != null);
        return titles;
    }

    /// <summary>Lists the pages that transclude a template (follows continuation).</summary>
    public async Task<List<string>> EmbeddedInAsync(string template, int ns = 0, CancellationToken ct = default)
    {
        var titles = new List<string>();
        string? cont = null;
        do
        {
            var p = new Dictionary<string, string>
            {
                ["action"] = "query", ["list"] = "embeddedin", ["eititle"] = template,
                ["einamespace"] = ns.ToString(), ["eilimit"] = "500",
            };
            if (cont != null) p["eicontinue"] = cont;
            var json = await ApiAsync(p, ct);
            foreach (var m in json["query"]?["embeddedin"]?.AsArray() ?? [])
                titles.Add(m!["title"]!.GetValue<string>());
            cont = json["continue"]?["eicontinue"]?.GetValue<string>();
        } while (cont != null);
        return titles;
    }

    /// <summary>Returns the current wikitext of many pages, 50 per request. Missing pages are left out.</summary>
    public async Task<Dictionary<string, string>> PageWikitextsAsync(IEnumerable<string> titles, CancellationToken ct = default)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var list = titles.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
        var progress = new ConsoleProgress();
        for (var i = 0; i < list.Count; i += 50)
        {
            var json = await ApiAsync(new Dictionary<string, string>
            {
                ["action"] = "query", ["prop"] = "revisions", ["rvprop"] = "content", ["rvslots"] = "main",
                ["titles"] = string.Join("|", list.Skip(i).Take(50)),
            }, ct);
            foreach (var page in json["query"]?["pages"]?.AsArray() ?? [])
            {
                var content = page?["revisions"]?[0]?["slots"]?["main"]?["content"]?.GetValue<string>();
                if (content != null) result[page!["title"]!.GetValue<string>()] = content;
            }
            progress.Report($"  page sources: {Math.Min(i + 50, list.Count)}/{list.Count}");
        }
        progress.Done();
        return result;
    }

    /// <summary>Looks up image URLs and sha1 hashes for files (without "File:" prefix), 50 per request.</summary>
    public async Task<Dictionary<string, (string Url, string Sha1)>> ImageInfoAsync(
        IEnumerable<string> fileNames, CancellationToken ct = default)
    {
        var result = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        var distinct = fileNames.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var progress = new ConsoleProgress();
        for (var i = 0; i < distinct.Count; i += 50)
        {
            var batch = distinct.Skip(i).Take(50).ToList();
            var json = await ApiAsync(new Dictionary<string, string>
            {
                ["action"] = "query", ["prop"] = "imageinfo", ["iiprop"] = "url|sha1",
                ["titles"] = string.Join("|", batch.Select(f => "File:" + f)),
            }, ct);

            // Map normalized titles back to the names we asked for.
            var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in json["query"]?["normalized"]?.AsArray() ?? [])
                normalized[n!["to"]!.GetValue<string>()] = n["from"]!.GetValue<string>();

            foreach (var page in json["query"]?["pages"]?.AsArray() ?? [])
            {
                var info = page?["imageinfo"]?.AsArray().FirstOrDefault();
                if (info == null) continue;
                var title = page!["title"]!.GetValue<string>();
                var asked = normalized.GetValueOrDefault(title, title);
                var name = asked.StartsWith("File:", StringComparison.OrdinalIgnoreCase) ? asked[5..] : asked;
                result[name] = (info["url"]!.GetValue<string>(), info["sha1"]?.GetValue<string>() ?? "");
                // Also register the normalized form, which differs only in underscores/capitalization.
                result[title.StartsWith("File:") ? title[5..] : title] = result[name];
            }
            progress.Report($"  image info: {Math.Min(i + 50, distinct.Count)}/{distinct.Count}");
        }
        progress.Done();
        return result;
    }

    /// <summary>Downloads a binary file (e.g. an icon). Not cached; the caller decides whether a download is needed.</summary>
    public async Task<byte[]> DownloadAsync(string url, CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await SendThrottledAsync(url, isFile: true, ct);
                ThrowIfTransient(response);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsByteArrayAsync(ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested
                                       && attempt < MaxAttempts && (ex as HttpRequestException)?.StatusCode != HttpStatusCode.NotFound)
            {
                await BackoffAsync(attempt, ex, ct);
            }
        }
    }

    private async Task<HttpResponseMessage> SendThrottledAsync(string url, bool isFile, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var now = DateTime.UtcNow;
            var next = _lastRequest + (isFile ? _fileInterval : _apiInterval);
            if (_pauseUntil > next) next = _pauseUntil;
            if (next > now) await Task.Delay(next - now, ct);
            _lastRequest = DateTime.UtcNow;
            RequestCount++;
        }
        finally
        {
            _gate.Release();
        }
        var response = await _http.GetAsync(url, ct);
        if (response.IsSuccessStatusCode) Recover();
        return response;
    }

    /// <summary>Turns 429 and 5xx responses into exceptions carrying the server's Retry-After hint.</summary>
    private static void ThrowIfTransient(HttpResponseMessage response)
    {
        var code = (int)response.StatusCode;
        if (code != 429 && code < 500) return;
        var ex = new HttpRequestException($"HTTP {code}", null, response.StatusCode);
        var retryAfter = response.Headers.RetryAfter;
        var delay = retryAfter?.Delta ?? (retryAfter?.Date is { } d ? d - DateTimeOffset.UtcNow : (TimeSpan?)null);
        if (delay is { } dl && dl > TimeSpan.Zero) ex.Data["RetryAfter"] = dl;
        throw ex;
    }

    private async Task BackoffAsync(int attempt, Exception ex, CancellationToken ct)
    {
        var rateLimited = ex is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests };
        var delay = ex.Data["RetryAfter"] is TimeSpan ra
            ? ra
            : TimeSpan.FromSeconds(Math.Min(rateLimited ? 15 * Math.Pow(2, attempt - 1) : Math.Pow(2, attempt), 300));

        Interlocked.Exchange(ref _successStreak, 0);
        lock (_gate)
        {
            if (rateLimited)
            {
                // Slow down for every later request too, not just this one.
                _apiInterval = TimeSpan.FromTicks(Math.Min(_apiInterval.Ticks * 2, MaxInterval.Ticks));
                _fileInterval = TimeSpan.FromTicks(Math.Min(_fileInterval.Ticks * 2, MaxInterval.Ticks));
            }
            var until = DateTime.UtcNow + delay;
            if (until > _pauseUntil) _pauseUntil = until;
        }
        Console.WriteLine($"\n  ! {ex.Message} — pausing {delay.TotalSeconds:0}s (attempt {attempt}/{MaxAttempts})");
        await Task.Delay(delay, ct);
    }

    private int _successStreak;

    /// <summary>After a run of successes, gradually return toward the normal request rate.</summary>
    private void Recover()
    {
        if (Interlocked.Increment(ref _successStreak) % 50 != 0) return;
        lock (_gate)
        {
            _apiInterval = TimeSpan.FromTicks(Math.Max(_apiInterval.Ticks * 3 / 4, TimeSpan.FromMilliseconds(700).Ticks));
            _fileInterval = TimeSpan.FromTicks(Math.Max(_fileInterval.Ticks * 3 / 4, TimeSpan.FromMilliseconds(250).Ticks));
        }
    }

    private static string Sha1(string s) => Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(s)));

    public void Dispose()
    {
        _http.Dispose();
        _gate.Dispose();
    }
}
