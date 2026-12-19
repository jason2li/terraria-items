using System.Diagnostics;
using System.Text;
using TerrariaItems.Sync.Data;
using TerrariaItems.Sync.Import;
using TerrariaItems.Sync.Linking;
using TerrariaItems.Sync.Model;
using TerrariaItems.Sync.Wiki;

namespace TerrariaItems.Sync;

/// <summary>Where things live inside the data folder.</summary>
public static class DataPaths
{
    public static string Json(string dataDir) => Path.Combine(dataDir, "terraria-items.json");
    public static string Rejected(string dataDir) => Path.Combine(dataDir, "terraria-items.rejected.json");
    public static string Icons(string dataDir) => Path.Combine(dataDir, "icons");
    public static string Cache(string dataDir) => Path.Combine(dataDir, "cache");
    public static string Report(string dataDir) => Path.Combine(dataDir, "sync-report.txt");
}

/// <param name="Force">Save the result even if <see cref="DatasetGuard"/> thinks it looks broken.</param>
/// <param name="MaxDropPercent">How far item/recipe counts may fall versus the previous dataset before the sync is rejected.</param>
public sealed record SyncOptions(
    string DataDir,
    double CacheHours = 12,
    bool SkipIcons = false,
    bool RefreshIcons = false,
    bool Force = false,
    double MaxDropPercent = DatasetGuard.DefaultMaxDropPercent);

/// <summary>Thrown when a finished sync looks broken; the previous dataset is kept.</summary>
public sealed class SyncRejectedException(IReadOnlyList<string> problems)
    : Exception("Sync result rejected: " + string.Join("; ", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>Downloads everything from the wiki, links it, downloads icons and saves the dataset JSON.</summary>
public static class SyncRunner
{
    public static async Task<Dataset> RunAsync(SyncOptions options, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var dataDir = options.DataDir;
        var jsonPath = DataPaths.Json(dataDir);
        var iconsDir = DataPaths.Icons(dataDir);
        using var wiki = new WikiClient(DataPaths.Cache(dataDir), TimeSpan.FromHours(options.CacheHours));

        Console.WriteLine("Fetching from terraria.wiki.gg…");
        var items = await ItemsImporter.FetchAsync(wiki, ct);
        var recipes = await RecipesImporter.FetchAsync(wiki, ct);
        var history = await HistoryImporter.FetchAsync(wiki, ct);
        Console.WriteLine("  versions, recipe groups…");
        var versions = await VersionsImporter.FetchAsync(wiki, ct);
        var groups = await RecipeGroupsImporter.FetchAsync(wiki, ct);
        var navGroups = await NavboxImporter.FetchAsync(wiki, ct);
        Console.WriteLine("  drops, mobs, best modifiers…");
        var drops = await DropsImporter.FetchAsync(wiki, ct);
        var npcs = await NpcsImporter.FetchAsync(wiki, ct);
        var modifiers = await ModifiersImporter.FetchAsync(wiki, ct);
        var weaponSources = await WeaponSourceImporter.FetchAsync(wiki, ct);
        Console.WriteLine("  armor sets, fishing…");
        var armorSets = await ArmorSetsImporter.FetchAsync(wiki, ct);
        var fishing = await FishingImporter.FetchAsync(wiki, ct);
        var decorativeStatues = await StatuesImporter.FetchAsync(wiki, ct);

        Console.WriteLine("Linking…");
        var builder = new DatasetBuilder();
        var dataset = builder.Build(new RawData(items, recipes, history, versions, groups, navGroups, drops, npcs, modifiers, weaponSources, armorSets, fishing, decorativeStatues));

        var iconsOk = false;
        if (!options.SkipIcons)
        {
            Console.WriteLine("Icons…");
            await NpcsImporter.GuessMissingImagesAsync(wiki, dataset.Npcs, ct);
            try
            {
                await IconDownloader.DownloadAsync(wiki, dataset.Items, dataset.Npcs, iconsDir, options.RefreshIcons, ct);
                iconsOk = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Don't lose the synced data because of icons; the next run resumes the downloads.
                builder.Warnings.Add($"Icon download stopped: {ex.Message}");
                Console.WriteLine($"  ! Icon download stopped ({ex.Message}). Keeping icons downloaded so far; re-run sync to continue.");
            }
        }
        if (options.SkipIcons || !iconsOk) AttachExistingIcons(dataset, iconsDir);

        var report = Report(dataset, builder.Warnings, wiki, sw.Elapsed);
        Console.WriteLine();
        Console.Write(report.Summary);

        // Sanity check against the previous dataset before replacing it.
        var previous = await TryLoadAsync(jsonPath, ct);
        var problems = DatasetGuard.Check(dataset, previous, options.MaxDropPercent);
        if (problems.Count > 0 && !options.Force)
        {
            var rejectedPath = DataPaths.Rejected(dataDir);
            await DataStore.SaveAsync(dataset, rejectedPath, ct);
            await File.WriteAllTextAsync(DataPaths.Report(dataDir),
                "REJECTED — the previous dataset was kept.\n" + string.Join("\n", problems) + "\n\n" + report.Full, ct);
            Console.WriteLine("! Sync result rejected, keeping the previous dataset:");
            foreach (var p in problems) Console.WriteLine("  - " + p);
            Console.WriteLine($"  The rejected result is in {Path.GetFullPath(rejectedPath)}. Use --force to accept it anyway.");
            throw new SyncRejectedException(problems);
        }

        dataset.Changes = ChangeTracker.Next(previous, dataset);
        if (dataset.Changes.Count > 0 && dataset.Changes[0].Date >= dataset.GeneratedAt)
        {
            var c = dataset.Changes[0];
            Console.WriteLine($"Changes since the last sync: {c.Added.Count} added, {c.Removed.Count} removed, {c.ChangedTotal} changed, {c.NewVersions.Count} new versions");
        }
        else Console.WriteLine("Changes since the last sync: none");
        await DataStore.SaveAsync(dataset, jsonPath, ct);
        if (File.Exists(DataPaths.Rejected(dataDir))) File.Delete(DataPaths.Rejected(dataDir));
        await File.WriteAllTextAsync(DataPaths.Report(dataDir), report.Full, ct);
        Console.WriteLine($"Dataset: {Path.GetFullPath(jsonPath)}");
        Console.WriteLine($"Report:  {Path.GetFullPath(DataPaths.Report(dataDir))}");
        return dataset;
    }

    public static async Task<Dataset?> TryLoadAsync(string jsonPath, CancellationToken ct)
    {
        if (!File.Exists(jsonPath)) return null;
        try { return await DataStore.LoadAsync(jsonPath, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.WriteLine($"  ! Could not read the previous dataset ({ex.Message}).");
            return null;
        }
    }

    private static (string Summary, string Full) Report(Dataset dataset, List<string> warnings, WikiClient wiki, TimeSpan elapsed)
    {
        var report = new StringBuilder();
        report.AppendLine($"Sync finished {DateTime.Now:yyyy-MM-dd HH:mm} in {elapsed:mm\\:ss}");
        report.AppendLine($"Items:          {dataset.Items.Count}");
        report.AppendLine($"  unobtainable: {dataset.Items.Count(i => i.Unobtainable)}, removed: {dataset.Items.Count(i => i.Removed)}");
        report.AppendLine($"  with icon:    {dataset.Items.Count(i => i.Icon != null)}");
        report.AppendLine($"  introduced known: {dataset.Items.Count(i => i.Introduced != null && !i.IntroducedEstimated)}" +
                          $", estimated from id: {dataset.Items.Count(i => i.IntroducedEstimated)}, unknown: {dataset.Items.Count(i => i.Introduced == null)}");
        report.AppendLine($"  with history: {dataset.Items.Count(i => i.History.Count > 0)}");
        report.AppendLine($"Recipes:        {dataset.Recipes.Count}");
        report.AppendLine($"Recipe groups:  {dataset.RecipeGroups.Count}");
        report.AppendLine($"Versions:       {dataset.Versions.Count}");
        report.AppendLine($"Related groups: {dataset.RelatedGroups.Count}");
        report.AppendLine($"Drops:          {dataset.Drops.Count} ({dataset.Drops.Count(d => d.Npc != null)} from mobs), {dataset.Npcs.Count} mobs, {dataset.Npcs.Count(n => n.Icon != null)} with image");
        report.AppendLine($"Sold by:        {dataset.Items.Count(i => i.SoldBy.Count > 0)} items from {dataset.Items.SelectMany(i => i.SoldBy).Distinct().Count()} vendors; {dataset.Items.Count(i => i.Obtain != null)} weapons with a how-to-obtain note");
        report.AppendLine($"Best modifier:  {dataset.Items.Count(i => i.BestModifier is { CannotReforge: false })} items, {dataset.Items.Count(i => i.BestModifier is { CannotReforge: true })} cannot be reforged");
        report.AppendLine($"Armor sets:     {dataset.ArmorSets.Count} ({dataset.ArmorSets.Count(s => s.Bonus.Count > 0)} with a set bonus)");
        report.AppendLine($"Decorative statues: {dataset.Items.Count(i => i.DecorativeStatue)}");
        report.AppendLine($"Fishing:        {dataset.Fishing.Count} catch rows for {dataset.Fishing.Select(f => f.Item).Distinct().Count()} items");
        report.AppendLine($"Stages:         " + string.Join(", ", dataset.Stages.Select(st => $"{st.Id}={dataset.Items.Count(i => i.Stage == st.Id)}")));
        report.AppendLine($"Wiki requests:  {wiki.RequestCount} ({wiki.CacheHits} served from cache)");
        report.AppendLine($"Warnings:       {warnings.Count}");
        var summary = report.ToString();
        report.AppendLine();
        foreach (var w in warnings) report.AppendLine(w);
        return (summary, report.ToString());
    }

    /// <summary>Points items at icons already on disk (used when icon downloads are skipped or interrupted).</summary>
    private static void AttachExistingIcons(Dataset dataset, string iconsDir)
    {
        if (!Directory.Exists(iconsDir)) return;
        var files = Directory.EnumerateFiles(iconsDir)
            .Select(Path.GetFileName)
            .Where(f => f != null && !f.EndsWith(".json"))
            .ToDictionary(f => Path.GetFileNameWithoutExtension(f)!, f => f!);
        foreach (var item in dataset.Items)
            item.Icon = files.TryGetValue(item.Id.ToString(), out var f) ? "icons/" + f : null;
        foreach (var npc in dataset.Npcs)
            npc.Icon = files.TryGetValue(npc.IconKey, out var f) ? "icons/" + f : null;
    }
}

/// <summary>
/// Catches a sync that "succeeded" but produced far less data than it should, e.g. after the wiki renames a
/// Cargo field. Without this an unattended server would replace good data with a broken dataset.
/// </summary>
public static class DatasetGuard
{
    public const double DefaultMaxDropPercent = 10;
    public const int MinItems = 1000;
    public const int MinRecipes = 500;

    public static List<string> Check(Dataset next, Dataset? previous, double maxDropPercent = DefaultMaxDropPercent)
    {
        var problems = new List<string>();
        if (next.Items.Count < MinItems) problems.Add($"only {next.Items.Count} items (expected at least {MinItems})");
        if (next.Recipes.Count < MinRecipes) problems.Add($"only {next.Recipes.Count} recipes (expected at least {MinRecipes})");
        if (previous == null) return problems;

        void Compare(string what, int before, int after)
        {
            if (before <= 0) return;
            var dropPercent = (before - after) * 100.0 / before;
            if (dropPercent > maxDropPercent)
                problems.Add($"{what} fell from {before} to {after} ({dropPercent:0.#}% drop, limit {maxDropPercent:0.#}%)");
        }
        Compare("items", previous.Items.Count, next.Items.Count);
        Compare("recipes", previous.Recipes.Count, next.Recipes.Count);
        Compare("items with icons", previous.Items.Count(i => i.Icon != null), next.Items.Count(i => i.Icon != null));
        Compare("related groups", previous.RelatedGroups.Count, next.RelatedGroups.Count);
        Compare("versions", previous.Versions.Count, next.Versions.Count);
        Compare("drops", previous.Drops.Count, next.Drops.Count);
        return problems;
    }
}
