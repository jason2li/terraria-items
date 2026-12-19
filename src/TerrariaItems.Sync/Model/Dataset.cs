using System.Text.Json.Serialization;

namespace TerrariaItems.Sync.Model;

/// <summary>The complete exported dataset. Serialized to data/terraria-items.json and embedded in the site as data.js.</summary>
public sealed class Dataset
{
    public DateTimeOffset GeneratedAt { get; set; }
    public string Source { get; set; } = WikiConstants.BaseUrl;
    public string WikiBase { get; set; } = WikiConstants.BaseUrl + "/wiki/";
    public List<GameVersion> Versions { get; set; } = [];
    public List<Item> Items { get; set; } = [];
    public List<Recipe> Recipes { get; set; } = [];
    public SortedDictionary<string, List<int>> RecipeGroups { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<RelatedGroup> RelatedGroups { get; set; } = [];
    /// <summary>Mobs (NPCs) that drop or sell at least one item, keyed by <see cref="Npc.Name"/>.</summary>
    public List<Npc> Npcs { get; set; } = [];
    /// <summary>Where items drop from: a mob, or a container item such as a treasure bag, crate or chest.</summary>
    public List<Drop> Drops { get; set; } = [];
    /// <summary>Progression stages, in game order; <see cref="Item.Stage"/> and <see cref="Npc.Stage"/> index into this list.</summary>
    public List<ProgressionStage> Stages { get; set; } = [];
    public List<ArmorSet> ArmorSets { get; set; } = [];
    /// <summary>What can be caught by fishing, and where.</summary>
    public List<FishingCatch> Fishing { get; set; } = [];
    /// <summary>What changed in each sync, newest first (only syncs that changed something).</summary>
    public List<SyncChange> Changes { get; set; } = [];
}

/// <summary>A point in a playthrough, e.g. "Post-Skeletron".</summary>
public sealed class ProgressionStage
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>What unlocks it, e.g. "Defeat Skeletron".</summary>
    public string Unlock { get; set; } = "";
}

/// <summary>An armor set page, e.g. "Spider armor": its pieces, total defense and set bonus.</summary>
public sealed class ArmorSet
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public List<int> Pieces { get; set; } = [];
    /// <summary>Total defense of the full set, e.g. "20" or "Helmet 50 / Mask 36 / Headgear 32".</summary>
    public string? Defense { get; set; }
    /// <summary>Set bonus lines as written on the wiki. A line ending in ':' heads one headpiece's variant.</summary>
    public List<string> Bonus { get; set; } = [];
    public bool Hardmode { get; set; }
    public bool Vanity { get; set; }
}

/// <summary>One row of the wiki's fishing catches table.</summary>
public sealed class FishingCatch
{
    public int Item { get; set; }
    /// <summary>The catch table it is in: a biome ("Corruption"), a liquid ("Lava") or a kind ("Crate").</summary>
    public string Pool { get; set; } = "";
    public string? Rate { get; set; }
    public double? Chance { get; set; }
    /// <summary>Catch quality, e.g. "Rare" or "Very Rare".</summary>
    public string? Quality { get; set; }
    public List<string> Heights { get; set; } = [];
    public List<string> Conditions { get; set; } = [];
}

/// <summary>Differences found by one sync compared to the dataset it replaced.</summary>
public sealed class SyncChange
{
    public DateTimeOffset Date { get; set; }
    public List<string> NewVersions { get; set; } = [];
    public List<int> Added { get; set; } = [];
    public List<RemovedItem> Removed { get; set; } = [];
    public List<ItemChange> Changed { get; set; } = [];
    /// <summary>Total changed items; <see cref="Changed"/> is cut off when a sync changes very many.</summary>
    public int ChangedTotal { get; set; }
}

public sealed class RemovedItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class ItemChange
{
    public int Id { get; set; }
    public List<FieldChange> Fields { get; set; } = [];
}

public sealed class FieldChange
{
    public string Field { get; set; } = "";
    public string? Before { get; set; }
    public string? After { get; set; }
}

public static class WikiConstants
{
    public const string BaseUrl = "https://terraria.wiki.gg";

    public static string PageUrl(string page) =>
        BaseUrl + "/wiki/" + Uri.EscapeDataString(page.Replace(' ', '_')).Replace("%2F", "/").Replace("%3A", ":");
}

/// <summary>A Desktop (PC) version of the game, e.g. 1.4.4.9.</summary>
public sealed class GameVersion
{
    /// <summary>Version number, e.g. "1.4.4.9". "1.0" for the original release.</summary>
    public string Id { get; set; } = "";
    /// <summary>Major update line, e.g. "1.4.4" or "1.2".</summary>
    public string Line { get; set; } = "";
    /// <summary>Chronological sort index (0 = oldest).</summary>
    public int Order { get; set; }
    public string? Released { get; set; }
    /// <summary>Update name from the wiki, e.g. "Labor of Love" or "Hotfixes".</summary>
    public string? Name { get; set; }
    public string Url { get; set; } = "";
}

public sealed class Item
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? InternalName { get; set; }
    /// <summary>The wiki page that describes the item (may be a shared page, e.g. an armor set).</summary>
    public string Page { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Icon { get; set; }
    public string? ImageFile { get; set; }
    public List<string> Types { get; set; } = [];
    public List<string> Categories { get; set; } = [];
    public List<string> Tags { get; set; } = [];
    public int? Rarity { get; set; }
    public bool Hardmode { get; set; }
    /// <summary>Buy price in copper coins.</summary>
    public long? Buy { get; set; }
    /// <summary>Sell price in copper coins.</summary>
    public long? Sell { get; set; }
    /// <summary>Display stats in display order (label → value), already cleaned of wiki markup.</summary>
    public Dictionary<string, string> Stats { get; set; } = new();
    public string? Tooltip { get; set; }
    public bool Unobtainable { get; set; }
    public bool Removed { get; set; }
    /// <summary>Desktop version in which the item was introduced, when known.</summary>
    public string? Introduced { get; set; }
    /// <summary>True when <see cref="Introduced"/> was estimated from neighbouring item ids rather than recorded on the wiki.</summary>
    public bool IntroducedEstimated { get; set; }
    public List<HistoryEntry> History { get; set; } = [];
    /// <summary>Ids of <see cref="RelatedGroup"/>s this item belongs to.</summary>
    public List<int> Related { get; set; } = [];
    /// <summary>Town NPCs that sell it, e.g. ["Witch Doctor"] (see <see cref="Dataset.Npcs"/>).</summary>
    public List<string> SoldBy { get; set; } = [];
    /// <summary>The wiki's short "how to obtain" sentence (weapons only), e.g. "Dropped by the Tavernkeep."</summary>
    public string? Obtain { get; set; }
    /// <summary>The best reforge modifier according to the item's wiki page, when it states one.</summary>
    public BestModifier? BestModifier { get; set; }
    /// <summary>Estimated earliest <see cref="ProgressionStage"/> at which it can be obtained.</summary>
    public int? Stage { get; set; }
    /// <summary>A statue that does nothing when wired (decorative and letter/number statues). Omitted when false.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool DecorativeStatue { get; set; }
}

/// <summary>From the wiki's {{modifier}} template, e.g. "Its best modifier is Unreal."</summary>
public sealed class BestModifier
{
    /// <summary>Modifier names, e.g. ["Godly", "Demonic"]. Empty when the item cannot be reforged.</summary>
    public List<string> Names { get; set; } = [];
    /// <summary>The wiki's full sentence, which may explain trade-offs.</summary>
    public string Text { get; set; } = "";
    public bool CannotReforge { get; set; }
}

/// <summary>A mob, merged across its variants (e.g. every "Zombie" NPC id).</summary>
public sealed class Npc
{
    /// <summary>Unique display name; also the key used by <see cref="Drop.Npc"/>.</summary>
    public string Name { get; set; } = "";
    public List<int> NpcIds { get; set; } = [];
    public string Url { get; set; } = "";
    public string? Icon { get; set; }
    public string? ImageFile { get; set; }
    public List<string> Types { get; set; } = [];
    public string? Environment { get; set; }
    /// <summary>Classic-mode values as shown on the wiki (they can be ranges or lists for multi-part mobs).</summary>
    public string? Life { get; set; }
    public string? Defense { get; set; }
    public string? Damage { get; set; }
    /// <summary>Coins dropped in Classic mode, in copper.</summary>
    public long? Coins { get; set; }
    /// <summary>Estimated <see cref="ProgressionStage"/>: for a boss, the stage reached by defeating it; otherwise when it appears.</summary>
    public int? Stage { get; set; }

    /// <summary>File name stem used for the mob's image in icons/.</summary>
    [JsonIgnore]
    public string IconKey => "npc-" + new string(Name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
}

public sealed class Drop
{
    public int Item { get; set; }
    /// <summary>Name of the mob that drops it (see <see cref="Dataset.Npcs"/>).</summary>
    public string? Npc { get; set; }
    /// <summary>Item id of the container it comes from (treasure bag, crate, chest…).</summary>
    public int? SourceItem { get; set; }
    /// <summary>Name of a source that is neither a known mob nor an item.</summary>
    public string? Source { get; set; }
    /// <summary>Drop chance as shown on the wiki, e.g. "1/8 (12.5%)".</summary>
    public string? Rate { get; set; }
    /// <summary>Drop chance in percent, for sorting.</summary>
    public double? Chance { get; set; }
    /// <summary>Amount dropped when it is not 1, e.g. "2–4".</summary>
    public string? Quantity { get; set; }
    public string? Note { get; set; }
    /// <summary>Difficulty modes the drop applies to, when not all of them: "normal", "expert", "master".</summary>
    public List<string> Modes { get; set; } = [];
}

public sealed class HistoryEntry
{
    public string Version { get; set; } = "";
    public List<string> Notes { get; set; } = [];
}

public sealed class Recipe
{
    public int Id { get; set; }
    public int Result { get; set; }
    public int Amount { get; set; } = 1;
    public List<Station> Stations { get; set; } = [];
    public List<Ingredient> Ingredients { get; set; } = [];
}

public sealed class Station
{
    public string Name { get; set; } = "";
    /// <summary>Items that can act as this station (e.g. Iron Anvil and Lead Anvil). Empty for non-items like Water or By Hand.</summary>
    public List<int> Items { get; set; } = [];
}

public sealed class Ingredient
{
    public string Name { get; set; } = "";
    /// <summary>Item id, or null when the ingredient is a recipe group ("Any Wood") or could not be resolved.</summary>
    public int? Item { get; set; }
    public int Qty { get; set; } = 1;
    /// <summary>True when this is a recipe group such as "Any Iron Bar"; see <see cref="Dataset.RecipeGroups"/>.</summary>
    public bool Group { get; set; }
}

/// <summary>A group of related items taken from a wiki navbox, e.g. "Gem staves".</summary>
public sealed class RelatedGroup
{
    public int Id { get; set; }
    public string Navbox { get; set; } = "";
    /// <summary>Path of headings inside the navbox, e.g. "Melee Weapons › Ore Swords › Shortswords". Empty for single-list navboxes.</summary>
    public string Group { get; set; } = "";
    public List<int> Items { get; set; } = [];
}
