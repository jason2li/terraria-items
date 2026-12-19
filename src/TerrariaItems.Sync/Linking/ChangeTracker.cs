using System.Globalization;
using TerrariaItems.Sync.Model;

namespace TerrariaItems.Sync.Linking;

/// <summary>
/// Records what each sync changed compared to the dataset it replaces: new game versions, added and removed
/// items, and per-item changes (stats, tooltip, recipes, shops, drops, new history entries). The log travels
/// inside the dataset, so it survives restarts and is shown on the site's Updates page.
/// </summary>
public static class ChangeTracker
{
    /// <summary>How many syncs with changes to keep.</summary>
    public const int MaxEntries = 60;
    /// <summary>Per-item details kept for one sync; a wiki-wide formatting edit would otherwise bloat the log.</summary>
    public const int MaxChangedPerSync = 400;

    /// <summary>The previous log with this sync's changes added at the front (when there are any).</summary>
    public static List<SyncChange> Next(Dataset? previous, Dataset next, DateTimeOffset? now = null)
    {
        var log = previous?.Changes?.ToList() ?? [];
        if (previous == null) return log; // first sync: nothing to compare with
        var change = Diff(previous, next, now ?? DateTimeOffset.UtcNow);
        if (change != null) log.Insert(0, change);
        return log.Take(MaxEntries).ToList();
    }

    internal static SyncChange? Diff(Dataset prev, Dataset next, DateTimeOffset now)
    {
        var change = new SyncChange { Date = now };
        var prevVersions = prev.Versions.Select(v => v.Id).ToHashSet();
        change.NewVersions = next.Versions.Where(v => !prevVersions.Contains(v.Id)).Select(v => v.Id).ToList();

        var prevItems = prev.Items.ToDictionary(i => i.Id);
        var nextIds = next.Items.Select(i => i.Id).ToHashSet();
        change.Added = next.Items.Where(i => !prevItems.ContainsKey(i.Id)).Select(i => i.Id).ToList();
        change.Removed = prev.Items.Where(i => !nextIds.Contains(i.Id)).Select(i => new RemovedItem { Id = i.Id, Name = i.Name }).ToList();

        var prevCtx = new Context(prev);
        var nextCtx = new Context(next);
        foreach (var item in next.Items)
        {
            if (!prevItems.TryGetValue(item.Id, out var old)) continue;
            var fields = new List<FieldChange>();
            var a = Snapshot(old, prevCtx);
            var b = Snapshot(item, nextCtx);
            foreach (var key in a.Keys.Union(b.Keys))
            {
                var before = a.GetValueOrDefault(key);
                var after = b.GetValueOrDefault(key);
                if (before != after) fields.Add(new FieldChange { Field = key, Before = before, After = after });
            }
            var oldVersions = old.History.Select(h => h.Version).ToHashSet();
            foreach (var h in item.History.Where(h => !oldVersions.Contains(h.Version)).Reverse())
                fields.Add(new FieldChange { Field = "History " + h.Version, After = string.Join(" ", h.Notes) });
            if (fields.Count == 0) continue;
            change.ChangedTotal++;
            if (change.Changed.Count < MaxChangedPerSync) change.Changed.Add(new ItemChange { Id = item.Id, Fields = fields });
        }

        var empty = change.NewVersions.Count == 0 && change.Added.Count == 0 && change.Removed.Count == 0 && change.ChangedTotal == 0;
        return empty ? null : change;
    }

    /// <summary>Lookups for describing an item's recipes and sources.</summary>
    private sealed class Context(Dataset d)
    {
        public readonly Dictionary<int, string> Names = d.Items.ToDictionary(i => i.Id, i => i.Name);
        public readonly ILookup<int, Recipe> Recipes = d.Recipes.ToLookup(r => r.Result);
        public readonly ILookup<int, Drop> Drops = d.Drops.ToLookup(x => x.Item);
    }

    /// <summary>The values compared between syncs, as display text.</summary>
    private static Dictionary<string, string?> Snapshot(Item item, Context ctx)
    {
        var s = new Dictionary<string, string?>
        {
            ["Name"] = item.Name,
            ["Tooltip"] = item.Tooltip,
            ["Rarity"] = item.Rarity?.ToString(CultureInfo.InvariantCulture),
            ["Buy"] = Coins(item.Buy),
            ["Sell"] = Coins(item.Sell),
            ["Hardmode"] = item.Hardmode ? "yes" : null,
            ["Unobtainable"] = item.Unobtainable ? "yes" : null,
            ["Removed"] = item.Removed ? "yes" : null,
            ["Sold by"] = item.SoldBy.Count > 0 ? string.Join(", ", item.SoldBy.Order(StringComparer.OrdinalIgnoreCase)) : null,
            ["Best modifier"] = item.BestModifier?.Text,
        };
        foreach (var (k, v) in item.Stats)
            if (k != "Research") s["Stat: " + k] = v;

        var recipes = ctx.Recipes[item.Id].Select(r => RecipeText(r, ctx)).Order(StringComparer.Ordinal).ToList();
        if (recipes.Count > 0) s["Recipe"] = string.Join(" | ", recipes);
        var droppedBy = ctx.Drops[item.Id].Select(d => d.Npc ?? (d.SourceItem is { } id ? ctx.Names.GetValueOrDefault(id) : d.Source))
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (droppedBy.Count > 0) s["Dropped by / found in"] = string.Join(", ", droppedBy);
        return s.Where(kv => !string.IsNullOrEmpty(kv.Value)).ToDictionary();
    }

    private static string RecipeText(Recipe r, Context ctx) =>
        string.Join(", ", r.Ingredients.Select(i => $"{i.Name} ×{i.Qty}")) +
        " @ " + string.Join(" + ", r.Stations.Select(st => st.Name)) +
        (r.Amount > 1 ? $" → ×{r.Amount}" : "");

    private static string? Coins(long? copper)
    {
        if (copper == null) return null;
        var c = copper.Value;
        var parts = new List<string>();
        if (c / 1_000_000 > 0) parts.Add($"{c / 1_000_000} PC");
        if (c / 10_000 % 100 > 0) parts.Add($"{c / 10_000 % 100} GC");
        if (c / 100 % 100 > 0) parts.Add($"{c / 100 % 100} SC");
        if (c % 100 > 0) parts.Add($"{c % 100} CC");
        return parts.Count > 0 ? string.Join(" ", parts) : "0";
    }
}
