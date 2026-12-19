using System.Text.RegularExpressions;
using TerrariaItems.Sync.Model;

namespace TerrariaItems.Sync.Linking;

/// <summary>
/// Estimates the earliest point in a playthrough at which each item can be obtained. The wiki does not record
/// this, so it is worked out from a small table of known milestones (bosses, events, vendors and a few key
/// materials), carried through drops, treasure bags, crafting recipes, shops and fishing: an item is available
/// at the earliest stage of any way to get it, and a recipe at the latest stage of its ingredients and station.
/// New items added to the wiki get a stage automatically as long as they connect to something known.
/// </summary>
public static class Progression
{
    public static readonly List<ProgressionStage> Stages =
    [
        new() { Id = 0, Name = "Pre-boss", Unlock = "Start of the game" },
        new() { Id = 1, Name = "Post-Eye of Cthulhu", Unlock = "Defeat the Eye of Cthulhu" },
        new() { Id = 2, Name = "Post-Evil boss", Unlock = "Defeat the Eater of Worlds or the Brain of Cthulhu" },
        new() { Id = 3, Name = "Post-Skeletron", Unlock = "Defeat Skeletron" },
        new() { Id = 4, Name = "Early Hardmode", Unlock = "Defeat the Wall of Flesh" },
        new() { Id = 5, Name = "Post-Mechanical bosses", Unlock = "Defeat a mechanical boss" },
        new() { Id = 6, Name = "Post-Plantera", Unlock = "Defeat Plantera" },
        new() { Id = 7, Name = "Post-Golem", Unlock = "Defeat Golem" },
        new() { Id = 8, Name = "Lunar Events", Unlock = "Defeat the Lunatic Cultist" },
        new() { Id = 9, Name = "Post-Moon Lord", Unlock = "Defeat the Moon Lord" },
    ];

    public const int Hardmode = 4;
    private const int Unknown = int.MaxValue;

    /// <summary>Bosses (the stage their drops belong to) and town NPCs (when they move in).</summary>
    internal static readonly Dictionary<string, int> NpcStages = new(StringComparer.OrdinalIgnoreCase)
    {
        // Bosses and mini-bosses
        ["King Slime"] = 0, ["Eye of Cthulhu"] = 1, ["Eater of Worlds"] = 2, ["Brain of Cthulhu"] = 2,
        ["Creeper"] = 2, ["Queen Bee"] = 2, ["Deerclops"] = 2, ["Dark Mage"] = 2, ["Skeletron"] = 3, ["Wall of Flesh"] = 4,
        ["Queen Slime"] = 4, ["Flying Dutchman"] = 4, ["Red Devil"] = 4, ["Retinazer"] = 5, ["Spazmatism"] = 5, ["The Twins"] = 5,
        ["The Destroyer"] = 5, ["Skeletron Prime"] = 5, ["Duke Fishron"] = 5, ["Ogre"] = 5, ["Plantera"] = 6, ["Mothron"] = 6,
        ["Empress of Light"] = 6, ["Mourning Wood"] = 6, ["Pumpking"] = 6, ["Everscream"] = 6, ["Santa-NK1"] = 6,
        ["Ice Queen"] = 6, ["Golem"] = 7, ["Martian Saucer"] = 7, ["Betsy"] = 7, ["Lunatic Cultist"] = 8,
        ["Solar Pillar"] = 8, ["Nebula Pillar"] = 8, ["Vortex Pillar"] = 8, ["Stardust Pillar"] = 8, ["Moon Lord"] = 9,
        // Hardmode-only mobs whose data does not show it (environment says "Cavern", fewer than half their drops are flagged)
        ["Green Jellyfish"] = 4, ["Corruptor"] = 4, ["Floaty Gross"] = 4, ["Ichor Sticker"] = 4, ["Ice Mimic"] = 4,
        ["Jungle Mimic"] = 4, ["Giant Bat"] = 4, ["Moss Hornet"] = 4, ["Sand Shark"] = 4, ["Giant Cursed Skull"] = 6,
        // Vendors
        ["Dryad"] = 1, ["Goblin Tinkerer"] = 1, ["Dye Trader"] = 2, ["Witch Doctor"] = 2, ["Tavernkeep"] = 2,
        ["Clothier"] = 3, ["Mechanic"] = 3, ["Wizard"] = 4, ["Truffle"] = 4, ["Pirate"] = 4, ["Tax Collector"] = 4,
        ["Santa Claus"] = 4, ["Steampunker"] = 5, ["Cyborg"] = 6,
    };

    /// <summary>Mob environments that only happen at a certain point (matched as part of the environment text).</summary>
    internal static readonly (string Environment, int Stage)[] EnvironmentStages =
    [
        ("Lunar Events", 8), ("Martian Madness", 7), ("Pumpkin Moon", 6), ("Frost Moon", 6), ("Jungle Temple", 6),
        ("Solar Eclipse", 5), ("Pirate Invasion", 4), ("Old One's Army", 2), ("Meteorite", 2), ("Dungeon", 3),
        ("Goblin Army", 1),
        // The Hallow only exists once the Wall of Flesh has been defeated.
        ("Hallow", 4),
    ];

    /// <summary>
    /// Conditions in a drop's note ("Only after one mechanical boss has been defeated") that delay that drop.
    /// A note listing alternatives ("… / At any time") counts at its earliest.
    /// </summary>
    internal static readonly (string Pattern, int Stage)[] DropNoteStages =
    [
        (@"only after .*mechanical boss", 5), (@"only after .*plantera", 6), (@"only after .*golem", 7),
        (@"only after .*moon lord", 9), (@"only after .*(wall of flesh|hardmode)|only in hardmode", 4),
    ];

    internal static int DropNoteStage(string? note)
    {
        if (string.IsNullOrWhiteSpace(note)) return 0;
        return note.Split(" / ").Min(part => DropNoteStages
            .Where(p => Regex.IsMatch(part, p.Pattern, RegexOptions.IgnoreCase))
            .Select(p => p.Stage).DefaultIfEmpty(0).Max());
    }

    /// <summary>Materials gated by something the data does not show (pickaxe power, keys, altars).</summary>
    internal static readonly Dictionary<string, int> ItemStages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Meteorite"] = 2, ["Meteorite Bar"] = 2, ["Hellstone"] = 2,
        // Obsidian Crates (lava fishing) can hold Hellstone Bars, but mining Hellstone needs an evil-ore pickaxe.
        ["Hellstone Bar"] = 2, ["Chlorophyte Ore"] = 5, ["Life Fruit"] = 5,
        // Found in the Underworld; the data only lists it as a Skeletron drop.
        ["Hellforge"] = 0,
        // Shadow Chests open with the Shadow Key from the Dungeon.
        ["Shadow Chest"] = 3,
        ["Lihzahrd Power Cell"] = 6, ["Temple Key"] = 6,
        // Locked Dungeon chests (the wiki lists them as plain Gold Chests).
        ["Muramasa"] = 3, ["Cobalt Shield"] = 3, ["Aqua Scepter"] = 3, ["Handgun"] = 3, ["Magic Missile"] = 3,
        ["Blue Moon"] = 3, ["Valor"] = 3, ["Shadow Key"] = 3, ["Bone Welder"] = 3,
        // Biome chests in the Dungeon open with keys, which only work after Plantera.
        ["Jungle Chest"] = 6, ["Corruption Chest"] = 6, ["Crimson Chest"] = 6, ["Hallowed Chest"] = 6,
        ["Frozen Chest"] = 6, ["Desert Chest"] = 6,
    };

    /// <summary>Non-item crafting stations that are gated.</summary>
    private static readonly Dictionary<string, int> StationStages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ecto Mist"] = 6,
    };

    public static void Apply(Dataset dataset)
    {
        dataset.Stages = Stages;
        // Mob data has no Hardmode flag; a mob where at least half the drops are Hardmode items only appears in Hardmode.
        var hardmodeItems = dataset.Items.Where(i => i.Hardmode).Select(i => i.Id).ToHashSet();
        var hardmodeShare = dataset.Drops.Where(d => d.Npc != null).GroupBy(d => d.Npc!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(d => hardmodeItems.Contains(d.Item)) / (double)g.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var npc in dataset.Npcs)
        {
            npc.Stage = NpcStage(npc);
            if (!NpcStages.ContainsKey(npc.Name) && hardmodeShare.GetValueOrDefault(npc.Name) >= 0.5) npc.Stage = Math.Max(npc.Stage.Value, Hardmode);
        }
        var npcByName = dataset.Npcs.ToDictionary(n => n.Name, StringComparer.OrdinalIgnoreCase);

        var byId = dataset.Items.ToDictionary(i => i.Id);
        var recipesByResult = ProgressionRecipes(dataset.Recipes).ToLookup(r => r.Result);
        var dropsByItem = dataset.Drops.ToLookup(d => d.Item);
        var fishingByItem = dataset.Fishing.ToLookup(f => f.Item);
        var stage = dataset.Items.ToDictionary(i => i.Id, _ => Unknown);

        int Bound(Item item) => Math.Max(item.Hardmode ? Hardmode : 0, ItemStages.GetValueOrDefault(item.Name));
        // While relaxed, an item still unknown counts at its own minimum stage instead of blocking what it makes.
        var relaxed = false;
        int Of(int id) => !stage.TryGetValue(id, out var s) ? 0 : s == Unknown && relaxed ? Bound(byId[id]) : s;

        int Ingredient(Ingredient ing)
        {
            if (ing.Group)
            {
                var members = dataset.RecipeGroups.GetValueOrDefault(ing.Name) ?? [];
                return members.Count == 0 ? 0 : members.Min(Of);
            }
            return ing.Item is { } id ? Of(id) : 0;
        }

        int StationStage(Station st) =>
            st.Items.Count > 0 ? st.Items.Min(Of) : StationStages.GetValueOrDefault(st.Name);

        int DropStage(Drop d, Item item)
        {
            if (d.Npc != null && npcByName.TryGetValue(d.Npc, out var npc))
            {
                var s = npc.Stage ?? 0;
                // Hardmode Dungeon mobs only spawn after Plantera.
                if (item.Hardmode && (npc.Environment ?? "").Contains("Dungeon", StringComparison.OrdinalIgnoreCase)) s = Math.Max(s, 6);
                return Math.Max(s, DropNoteStage(d.Note));
            }
            if (d.SourceItem is { } source) return Math.Max(Of(source), DropNoteStage(d.Note));
            return DropNoteStage(d.Note);
        }

        // Items only reachable through each other (a loop of recipes or containers) never resolve on their own;
        // a second round lets them count at their minimum stage, so what they make still respects its other needs.
        Converge();
        if (stage.Values.Any(v => v == Unknown))
        {
            relaxed = true;
            Converge();
        }

        foreach (var item in dataset.Items)
            item.Stage = stage[item.Id] == Unknown ? Bound(item) : stage[item.Id];
        return;

        void Converge()
        {
            for (var pass = 0; pass < 100; pass++)
            {
                var changed = false;
                foreach (var item in dataset.Items)
                {
                    var best = Unknown;
                    var anySource = false;
                        if (ItemStages.TryGetValue(item.Name, out var seed)) { anySource = true; best = Math.Min(best, seed); }
                    foreach (var r in recipesByResult[item.Id])
                    {
                        anySource = true;
                        var need = r.Ingredients.Select(Ingredient).Concat(r.Stations.Select(StationStage)).DefaultIfEmpty(0).Max();
                        best = Math.Min(best, need);
                    }
                    foreach (var d in dropsByItem[item.Id]) { anySource = true; best = Math.Min(best, DropStage(d, item)); }
                    foreach (var vendor in item.SoldBy)
                    {
                        anySource = true;
                        best = Math.Min(best, npcByName.TryGetValue(vendor, out var v) ? v.Stage ?? 0 : NpcStages.GetValueOrDefault(vendor));
                    }
                    foreach (var f in fishingByItem[item.Id])
                    {
                        anySource = true;
                        best = Math.Min(best, f.Conditions.Any(IsHardmodeCondition) ? Hardmode : 0);
                    }
                    if (!anySource) best = 0; // mined, found in the world, or otherwise not linked: only the item's own bounds apply

                    var next = best == Unknown ? Unknown : Math.Max(best, Bound(item));
                    if (next < stage[item.Id]) { stage[item.Id] = next; changed = true; }
                }
                if (!changed) break;
            }
        }
    }

    /// <summary>
    /// Recipes that represent real progress. Left out: Shimmer transmutations and Extractinator conversions,
    /// which turn items of any stage into each other, and recipes that can be undone (Stone Block ↔ Stone Wall),
    /// since the block is found in the world rather than made from its wall.
    /// </summary>
    internal static IEnumerable<Recipe> ProgressionRecipes(IEnumerable<Recipe> recipes)
    {
        var list = recipes.Where(r => !r.Stations.Any(st =>
            st.Name.Equals("Shimmer", StringComparison.OrdinalIgnoreCase) ||
            st.Name.Contains("Extractinator", StringComparison.OrdinalIgnoreCase))).ToList();
        var made = list.SelectMany(r => r.Ingredients.Where(i => i.Item != null).Select(i => (From: i.Item!.Value, To: r.Result))).ToHashSet();
        return list.Where(r => !r.Ingredients.Any(i => i.Item is { } ing && made.Contains((r.Result, ing))));
    }

    /// <summary>"Hardmode" but not "Pre-Hardmode".</summary>
    internal static bool IsHardmodeCondition(string condition) =>
        Regex.IsMatch(condition, @"(?<!pre-)\bhardmode\b", RegexOptions.IgnoreCase);

    internal static int NpcStage(Npc npc)
    {
        if (NpcStages.TryGetValue(npc.Name, out var s)) return s;
        var env = npc.Environment ?? "";
        // Whole words: "Hallow" must not match "Halloween".
        var fromEnv = EnvironmentStages.Where(e => Regex.IsMatch(env,
                @"\b" + Regex.Escape(e.Environment) + @"\b", RegexOptions.IgnoreCase))
            .Select(e => e.Stage).DefaultIfEmpty(0).Max();
        return fromEnv;
    }
}
