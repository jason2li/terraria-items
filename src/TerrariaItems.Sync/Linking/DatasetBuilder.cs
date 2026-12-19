using System.Text.RegularExpressions;
using TerrariaItems.Sync.Import;
using TerrariaItems.Sync.Model;

namespace TerrariaItems.Sync.Linking;

/// <summary>Inputs fetched from the wiki, before linking.</summary>
public sealed record RawData(
    List<Item> Items,
    List<RawRecipe> Recipes,
    List<RawHistory> History,
    List<GameVersion> Versions,
    Dictionary<string, List<int>> RecipeGroups,
    List<RawNavGroup> NavGroups,
    List<RawDrop>? Drops = null,
    List<Npc>? Npcs = null,
    RawModifiers? Modifiers = null,
    Dictionary<string, string>? WeaponSources = null,
    List<RawArmorSet>? ArmorSets = null,
    List<RawFishingCatch>? Fishing = null,
    List<string>? DecorativeStatues = null);

/// <summary>Resolves names to item ids and assembles the final <see cref="Dataset"/>.</summary>
public sealed partial class DatasetBuilder
{
    /// <summary>Crafting stations that accept an equivalent item (e.g. Iron Anvil also means Lead Anvil).</summary>
    private static readonly Dictionary<string, string[]> StationAlternates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Iron Anvil"] = ["Iron Anvil", "Lead Anvil"],
        ["Mythril Anvil"] = ["Mythril Anvil", "Orichalcum Anvil"],
        ["Adamantite Forge"] = ["Adamantite Forge", "Titanium Forge"],
        ["Demon Altar"] = ["Demon Altar", "Crimson Altar"],
        ["Placed Bottle"] = ["Bottle"],
        ["Cooking Pot"] = ["Cooking Pot", "Cauldron"],
    };

    /// <summary>Stations that are conditions or environments, not items.</summary>
    private static readonly HashSet<string> NonItemStations = new(StringComparer.OrdinalIgnoreCase)
    {
        "By Hand", "Water", "Lava", "Honey", "Shimmer", "Ecto Mist", "Snow Biome", "Demon Altar", "Crimson Altar",
    };

    /// <summary>Pages describing many items only get generic notes ("Introduced.") applied to every item when this small.</summary>
    private const int MaxItemsForGenericNotes = 20;

    private readonly Dictionary<string, int> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<int>> _byPage = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Warnings { get; } = [];

    public Dataset Build(RawData raw)
    {
        var items = raw.Items.OrderBy(i => i.Id).ToList();
        IndexItems(items);

        var dataset = new Dataset
        {
            GeneratedAt = DateTimeOffset.UtcNow,
            Items = items,
            RecipeGroups = new SortedDictionary<string, List<int>>(raw.RecipeGroups, StringComparer.OrdinalIgnoreCase),
        };

        dataset.Recipes = BuildRecipes(raw.Recipes, raw.RecipeGroups, items);
        dataset.Versions = BuildVersions(raw.Versions, raw.History);
        ApplyHistory(items, raw.History);
        EstimateIntroducedFromIds(items, dataset.Versions);
        dataset.RelatedGroups = BuildRelatedGroups(raw.NavGroups, items);
        if (raw.Modifiers != null) ApplyBestModifiers(items, raw.Modifiers);
        (dataset.Drops, dataset.Npcs) = BuildDrops(raw.Drops ?? [], raw.Npcs ?? [], items);
        if (raw.WeaponSources != null) ApplyWeaponSources(items, raw.WeaponSources);
        dataset.ArmorSets = BuildArmorSets(raw.ArmorSets ?? [], items);
        dataset.Fishing = BuildFishing(raw.Fishing ?? [], items);
        ApplyDecorativeStatues(items, raw.DecorativeStatues ?? []);
        Progression.Apply(dataset);
        return dataset;
    }

    /// <summary>Links set pages to their pieces: "auto = id" infoboxes first, else the bold names in the intro.</summary>
    internal List<ArmorSet> BuildArmorSets(List<RawArmorSet> raw, List<Item> items)
    {
        var known = items.Select(i => i.Id).ToHashSet();
        var sets = new List<ArmorSet>();
        foreach (var r in raw)
        {
            var pieces = r.PieceIds.Where(known.Contains).ToList();
            if (pieces.Count == 0) pieces = r.PieceNames.Select(ResolveName).OfType<int>().Distinct().ToList();
            if (pieces.Count == 0) { Warnings.Add($"Armor set without pieces: {r.Name}"); continue; }
            sets.Add(new ArmorSet
            {
                Name = r.Name, Url = WikiConstants.PageUrl(r.Page), Pieces = pieces, Defense = r.Defense,
                Bonus = r.Bonus, Hardmode = r.Hardmode, Vanity = r.Vanity,
            });
        }
        return sets;
    }

    private void ApplyDecorativeStatues(List<Item> items, List<string> names)
    {
        var byId = items.ToDictionary(i => i.Id);
        foreach (var name in names)
        {
            if (ResolveName(name) is { } id) byId[id].DecorativeStatue = true;
            else Warnings.Add($"Decorative statue not found: {name}");
        }
    }

    internal static List<FishingCatch> BuildFishing(List<RawFishingCatch> raw, List<Item> items)
    {
        var known = items.Select(i => i.Id).ToHashSet();
        var seen = new HashSet<string>();
        var result = new List<FishingCatch>();
        foreach (var r in raw)
        {
            if (!known.Contains(r.Item)) continue;
            var key = $"{r.Item}|{r.Pool}|{r.Rate}|{r.Quality}|{string.Join(",", r.Heights)}|{string.Join(",", r.Conditions)}";
            if (!seen.Add(key)) continue;
            result.Add(new FishingCatch
            {
                Item = r.Item, Pool = r.Pool, Rate = r.Rate, Chance = r.Chance, Quality = r.Quality,
                Heights = r.Heights, Conditions = r.Conditions,
            });
        }
        return result.OrderBy(f => f.Item).ToList();
    }

    private void ApplyWeaponSources(List<Item> items, Dictionary<string, string> sources)
    {
        var byId = items.ToDictionary(i => i.Id);
        foreach (var (name, text) in sources)
            if (ResolveName(name) is { } id) byId[id].Obtain = text;
    }

    /// <summary>Gives every item on a page the best modifier that page's {{modifier}} call names.</summary>
    private void ApplyBestModifiers(List<Item> items, RawModifiers modifiers)
    {
        var byId = items.ToDictionary(i => i.Id);
        var unknownKeys = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (page, keys) in modifiers.KeysByPage)
        {
            if (!_byPage.TryGetValue(page, out var ids)) continue;
            var key = ModifiersImporter.MainKey(keys);
            if (key == null) continue;
            foreach (var id in ids)
            {
                var best = ModifiersImporter.Describe(key, modifiers.Sentences, byId[id].Name);
                if (best == null) { unknownKeys.Add(key); continue; }
                byId[id].BestModifier = best;
            }
        }
        foreach (var key in unknownKeys) Warnings.Add($"Modifier key without a known sentence: {key}");
    }

    /// <summary>
    /// Links drop rows to item ids. Mob sources become <see cref="Npc"/>s; other sources (treasure bags,
    /// crates, chests) are linked to their item when they are one. Only mobs that drop or sell something are kept.
    /// </summary>
    internal (List<Drop> Drops, List<Npc> Npcs) BuildDrops(List<RawDrop> rawDrops, List<Npc> npcs, List<Item>? items = null)
    {
        var npcByName = new Dictionary<string, Npc>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in npcs) npcByName.TryAdd(n.Name, n);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Vendors are mobs too, so their page can list what they sell.
        foreach (var item in items ?? [])
        {
            for (var i = 0; i < item.SoldBy.Count; i++)
            {
                if (!npcByName.TryGetValue(item.SoldBy[i], out var vendor))
                    npcByName[item.SoldBy[i]] = vendor = new Npc { Name = item.SoldBy[i], Url = WikiConstants.PageUrl(item.SoldBy[i]) };
                item.SoldBy[i] = vendor.Name; // canonical capitalization
                used.Add(vendor.Name);
            }
        }
        var unresolved = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var drops = new List<Drop>();
        var seen = new HashSet<string>();

        foreach (var r in rawDrops)
        {
            var itemId = ResolveName(r.Item);
            if (itemId == null)
            {
                unresolved[r.Item] = unresolved.GetValueOrDefault(r.Item) + 1;
                continue;
            }

            var drop = new Drop
            {
                Item = itemId.Value,
                Rate = DropsImporter.CleanRate(r.Rate),
                Chance = DropsImporter.ParseChance(r.Rate),
                Quantity = r.Quantity is "" or "1" ? null : r.Quantity,
                Note = r.Note.Length > 0 ? r.Note : null,
            };
            if (!(r.Normal && r.Expert && r.Master))
            {
                if (r.Normal) drop.Modes.Add("normal");
                if (r.Expert) drop.Modes.Add("expert");
                if (r.Master) drop.Modes.Add("master");
            }

            if (r.FromNpc)
            {
                if (!npcByName.TryGetValue(r.Source, out var npc))
                    npcByName[r.Source] = npc = new Npc { Name = r.Source, Url = WikiConstants.PageUrl(r.Source) };
                drop.Npc = npc.Name;
                used.Add(npc.Name);
            }
            else if (ResolveName(r.Source) is { } source && source != itemId)
                drop.SourceItem = source;
            else
                drop.Source = r.Source;

            var key = $"{drop.Item}|{drop.Npc}|{drop.SourceItem}|{drop.Source}|{drop.Rate}|{drop.Quantity}|{drop.Note}|{string.Join(",", drop.Modes)}";
            if (seen.Add(key)) drops.Add(drop);
        }

        foreach (var (name, count) in unresolved) Warnings.Add($"Dropped item not matched to an item: {name} ({count} drops)");
        drops = drops
            .OrderBy(d => d.Item)
            .ThenByDescending(d => d.Chance ?? -1)
            .ThenBy(d => d.Npc ?? d.Source ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.SourceItem ?? 0)
            .ToList();
        var keptNpcs = npcByName.Values.Where(n => used.Contains(n.Name))
            .OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return (drops, keptNpcs);
    }

    private void IndexItems(List<Item> items)
    {
        foreach (var item in items)
        {
            // Prefer the item whose page is its own name; otherwise the lowest id wins.
            if (!_byName.TryGetValue(item.Name, out var existing) ||
                (item.Page.Equals(item.Name, StringComparison.OrdinalIgnoreCase) &&
                 !items.First(i => i.Id == existing).Page.Equals(item.Name, StringComparison.OrdinalIgnoreCase)))
                _byName[item.Name] = item.Id;

            if (!_byPage.TryGetValue(item.Page, out var list)) _byPage[item.Page] = list = [];
            list.Add(item.Id);
        }
    }

    public int? ResolveName(string name)
    {
        if (_byName.TryGetValue(name, out var id)) return id;
        // Single-item pages: the page title is a good alias.
        if (_byPage.TryGetValue(name, out var ids) && ids.Count == 1) return ids[0];
        // "Blue Jellyfish (bait)" → "Blue Jellyfish"
        var paren = name.LastIndexOf(" (", StringComparison.Ordinal);
        if (paren > 0 && name.EndsWith(')')) return ResolveName(name[..paren]);
        return null;
    }

    /// <summary>
    /// Item ids are assigned in release order, so an item with no recorded introduction most likely arrived
    /// with its id neighbours. When the nearest known items below and above (median of 3 each, to dampen
    /// wiki mistakes) belong to the same update line, the lower one's version is used and marked as estimated.
    /// </summary>
    internal static void EstimateIntroducedFromIds(List<Item> items, List<GameVersion> versions)
    {
        const int neighbours = 3;
        var order = versions.ToDictionary(v => v.Id, v => v.Order);
        var byOrder = versions.ToDictionary(v => v.Order, v => v.Id);
        var known = items.Where(i => i.Introduced != null && order.ContainsKey(i.Introduced))
            .OrderBy(i => i.Id).ToList();
        if (known.Count < neighbours * 2) return;
        var knownIds = known.Select(i => i.Id).ToList();

        int Median(IEnumerable<Item> group)
        {
            var o = group.Select(i => order[i.Introduced!]).Order().ToList();
            return o[o.Count / 2];
        }

        foreach (var item in items.Where(i => i.Introduced == null))
        {
            var idx = knownIds.BinarySearch(item.Id);
            if (idx >= 0) continue;
            idx = ~idx; // first known id above this one
            var below = known.Skip(Math.Max(0, idx - neighbours)).Take(Math.Min(neighbours, idx)).ToList();
            var above = known.Skip(idx).Take(neighbours).ToList();
            if (below.Count == 0 || above.Count == 0) continue;

            var low = byOrder[Median(below)];
            var high = byOrder[Median(above)];
            if (VersionUtil.Line(low) != VersionUtil.Line(high) || VersionUtil.Compare(low, high) > 0) continue;
            item.Introduced = low;
            item.IntroducedEstimated = true;
        }
    }

    private List<Recipe> BuildRecipes(List<RawRecipe> rawRecipes, Dictionary<string, List<int>> groups, List<Item> items)
    {
        var known = items.Select(i => i.Id).ToHashSet();
        var unresolvedIngredients = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var unresolvedStations = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var recipes = new List<Recipe>();
        var seen = new HashSet<string>();

        foreach (var r in rawRecipes)
        {
            var result = r.ResultId is { } rid && known.Contains(rid) ? rid : ResolveName(r.ResultName);
            if (result == null)
            {
                Warnings.Add($"Recipe result not found: {r.ResultName}");
                continue;
            }

            var recipe = new Recipe { Result = result.Value, Amount = Math.Max(1, r.Amount) };
            foreach (var stationName in r.Stations)
            {
                var station = new Station { Name = stationName };
                if (!NonItemStations.Contains(stationName) || StationAlternates.ContainsKey(stationName))
                {
                    var names = StationAlternates.GetValueOrDefault(stationName) ?? [stationName];
                    station.Items = names.Select(ResolveName).OfType<int>().Distinct().ToList();
                    if (station.Items.Count == 0 && !NonItemStations.Contains(stationName)) unresolvedStations.Add(stationName);
                }
                recipe.Stations.Add(station);
            }

            foreach (var (name, qty) in r.Ingredients)
            {
                var ing = new Ingredient { Name = name, Qty = Math.Max(1, qty) };
                if (groups.ContainsKey(name)) ing.Group = true;
                else
                {
                    ing.Item = ResolveName(name);
                    if (ing.Item == null) unresolvedIngredients[name] = unresolvedIngredients.GetValueOrDefault(name) + 1;
                }
                recipe.Ingredients.Add(ing);
            }

            var key = $"{recipe.Result}|{recipe.Amount}|{string.Join(",", recipe.Stations.Select(s => s.Name))}|" +
                      string.Join(",", recipe.Ingredients.Select(i => $"{i.Name}x{i.Qty}"));
            if (seen.Add(key)) recipes.Add(recipe);
        }

        foreach (var (name, count) in unresolvedIngredients) Warnings.Add($"Ingredient not matched to an item: {name} ({count} recipes)");
        foreach (var name in unresolvedStations) Warnings.Add($"Station not matched to an item: {name}");

        recipes = recipes
            .OrderBy(r => r.Result)
            .ThenBy(r => string.Join(",", r.Stations.Select(s => s.Name)), StringComparer.Ordinal)
            .ThenBy(r => string.Join(",", r.Ingredients.Select(i => i.Name)), StringComparer.Ordinal)
            .ToList();
        for (var i = 0; i < recipes.Count; i++) recipes[i].Id = i + 1;
        return recipes;
    }

    private static List<GameVersion> BuildVersions(List<GameVersion> wikiVersions, List<RawHistory> history)
    {
        var all = new Dictionary<string, GameVersion>();
        foreach (var v in wikiVersions) all.TryAdd(v.Id, v);
        foreach (var h in history) all.TryAdd(h.Version, new GameVersion { Id = h.Version });

        var ordered = all.Values.OrderBy(v => v.Id, VersionUtil.Comparer).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            ordered[i].Order = i;
            ordered[i].Line = VersionUtil.Line(ordered[i].Id);
            ordered[i].Url = Model.WikiConstants.PageUrl(ordered[i].Id);
        }
        return ordered;
    }

    private void ApplyHistory(List<Item> items, List<RawHistory> history)
    {
        var byId = items.ToDictionary(i => i.Id);
        var byItem = new Dictionary<int, SortedDictionary<string, List<string>>>();

        foreach (var row in history)
        {
            if (!_byPage.TryGetValue(row.Page, out var ids)) continue;
            foreach (var id in ids)
            {
                var item = byId[id];
                var notes = RelevantNotes(item, row, ids.Count);
                if (notes.Count == 0) continue;
                if (!byItem.TryGetValue(id, out var versions))
                    byItem[id] = versions = new SortedDictionary<string, List<string>>(VersionUtil.Comparer);
                if (!versions.TryGetValue(row.Version, out var list)) versions[row.Version] = list = [];
                foreach (var n in notes) if (!list.Contains(n)) list.Add(n);
            }
        }

        foreach (var (id, versions) in byItem)
        {
            var item = byId[id];
            // Newest first, as on the wiki.
            item.History = versions.Reverse().Select(kv => new HistoryEntry { Version = kv.Key, Notes = kv.Value }).ToList();
            item.Introduced = versions.FirstOrDefault(kv => kv.Value.Any(n => IsIntroducedNote(n, item))).Key;
            if (versions.Values.SelectMany(n => n).Any(IsRemovedNote)) item.Removed = true;
        }
    }

    /// <summary>
    /// Chooses which notes of a page's history row belong to a given item.
    /// Single-item pages keep everything; shared pages keep notes that name the item,
    /// plus short generic notes ("Introduced.") when the page covers only a handful of items.
    /// </summary>
    internal static List<string> RelevantNotes(Item item, RawHistory row, int itemsOnPage)
    {
        if (itemsOnPage <= 1 || row.Page.Equals(item.Name, StringComparison.OrdinalIgnoreCase)) return row.Notes;
        var mentioning = row.Notes.Where(n => Mentions(n, item.Name)).ToList();
        if (mentioning.Count > 0) return mentioning;
        if (itemsOnPage <= MaxItemsForGenericNotes && row.Notes.All(IsGenericNote)) return row.Notes;
        return [];
    }

    private static bool Mentions(string note, string name) =>
        note.Contains(name, StringComparison.OrdinalIgnoreCase);

    private static bool IsGenericNote(string note) => GenericNoteRegex().IsMatch(note);

    internal static bool IsIntroducedNote(string note, Item item) =>
        note.StartsWith("Introduced", StringComparison.OrdinalIgnoreCase) ||
        (Mentions(note, item.Name) && IntroducedWordRegex().IsMatch(note)) ||
        // On shared pages ("Music Boxes") new items are announced as "Added Music Box (Aether)."
        (!item.Page.Equals(item.Name, StringComparison.OrdinalIgnoreCase) &&
         note.StartsWith("Added", StringComparison.OrdinalIgnoreCase) && Mentions(note, item.Name));

    internal static bool IsRemovedNote(string note) => RemovedRegex().IsMatch(note);

    private List<RelatedGroup> BuildRelatedGroups(List<RawNavGroup> navGroups, List<Item> items)
    {
        var byId = items.ToDictionary(i => i.Id);
        var groups = new List<RelatedGroup>();
        var seenSets = new HashSet<string>();

        foreach (var g in navGroups)
        {
            var ids = new List<int>();
            foreach (var title in g.Titles)
            {
                if (_byName.TryGetValue(title, out var id)) ids.Add(id);
                else if (_byPage.TryGetValue(title, out var pageIds)) ids.AddRange(pageIds);
            }
            ids = ids.Distinct().ToList();
            if (ids.Count < 2) continue;

            var setKey = string.Join(",", ids.Order());
            if (!seenSets.Add(setKey)) continue;

            var group = new RelatedGroup { Id = groups.Count + 1, Navbox = g.Navbox, Group = g.Group, Items = ids };
            groups.Add(group);
            foreach (var id in ids) byId[id].Related.Add(group.Id);
        }
        return groups;
    }

    [GeneratedRegex(@"^(Introduced|Item sprite updated|Sprite updated|Removed|Renamed)[^.]{0,30}\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex GenericNoteRegex();

    [GeneratedRegex(@"\bintroduced\b", RegexOptions.IgnoreCase)]
    private static partial Regex IntroducedWordRegex();

    [GeneratedRegex(@"^(Item )?removed( from the game)?\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex RemovedRegex();
}
