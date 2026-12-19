using System.Text;
using TerrariaItems.Sync.Data;
using TerrariaItems.Sync.Export;

namespace TerrariaItems.Sync;

public static class Program
{
    private const string Usage = """
        TerrariaItems.Sync — builds a Terraria item database from terraria.wiki.gg and a static website to browse it.

        Usage: TerrariaItems.Sync <command> [options]

        Commands:
          sync      Download items, recipes, history, navboxes and icons; write the JSON dataset.
          export    Build the static website from the JSON dataset.
          all       sync, then export. (default)

        Options:
          --data <dir>        Data folder (JSON, icons, cache). Default: ./data
          --out <dir>         Website output folder. Default: ./dist
          --cache-hours <n>   Reuse cached wiki API responses younger than n hours. Default: 12. Use 0 to always refetch.
          --skip-icons        Do not download icons.
          --refresh-icons     Re-download every icon.
          --force             Save the sync result even if it looks broken (far fewer items/recipes than before).
        """;

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var command = args.FirstOrDefault(a => !a.StartsWith("--"))?.ToLowerInvariant() ?? "all";
        if (args.Contains("--help") || args.Contains("-h") || command is not ("sync" or "export" or "all"))
        {
            Console.WriteLine(Usage);
            return command is "sync" or "export" or "all" ? 0 : 1;
        }

        var dataDir = Option(args, "--data") ?? "data";
        var outDir = Option(args, "--out") ?? "dist";
        var cacheHours = double.TryParse(Option(args, "--cache-hours"), out var h) ? h : 12;
        var jsonPath = DataPaths.Json(dataDir);
        var iconsDir = DataPaths.Icons(dataDir);

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

        try
        {
            if (command is "sync" or "all")
                await SyncRunner.RunAsync(new SyncOptions(dataDir, cacheHours,
                    SkipIcons: args.Contains("--skip-icons"), RefreshIcons: args.Contains("--refresh-icons"),
                    Force: args.Contains("--force")), cts.Token);

            if (command is "export" or "all")
            {
                if (!File.Exists(jsonPath))
                {
                    Console.Error.WriteLine($"No dataset at {jsonPath}. Run 'sync' first.");
                    return 1;
                }
                Console.WriteLine("Exporting website…");
                await SiteExporter.ExportAsync(await DataStore.LoadAsync(jsonPath, cts.Token), iconsDir, outDir, cts.Token);
                Console.WriteLine($"Open {Path.GetFullPath(Path.Combine(outDir, "index.html"))} in a browser.");
            }
            return 0;
        }
        catch (SyncRejectedException)
        {
            return 2;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("\nCancelled.");
            return 130;
        }
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
