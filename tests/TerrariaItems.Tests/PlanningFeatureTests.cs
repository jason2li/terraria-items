using TerrariaItems.Sync.Import;
using TerrariaItems.Sync.Linking;
using TerrariaItems.Sync.Model;

namespace TerrariaItems.Tests;

public class ArmorSetsImporterTests
{
    private const string SpiderPage = """
        {{item infobox
        | type = Armor/Set
        | hardmode = yes
        }}

        '''Spider armor''' is a [[Hardmode]] [[armor]] set consisting of the '''Spider Mask''', '''Spider Breastplate''', and '''Spider Greaves'''. Crafting a full set requires 36 [[Spider Fang]]s.

        The full set grants the following effects while equipped:
        * +20 [[defense]]
        * +28% [[summon damage]]
        * +3 [[minion slots]]

        == Set ==
        {{infobox wrapper|direction=row|float=left
        |{{item infobox
        | auto = 2370
        }}
        |{{item infobox
        | auto = 2371
        }}
        |{{item infobox
        | auto = 2372
        }}
        }}
        """;

    private const string TabbedPage = """
        The full set grants the following effects while equipped, depending on the headpiece chosen:
        <tabber>
        |-|Helmet=
        * +50 [[defense]]
        * +20% [[melee speed]]
        |-|Mask=
        * +36 [[defense]]
        * +25% [[ammo conservation]]
        </tabber>

        The player also emits a faint pulsating aura.
        """;

    [Fact]
    public void Reads_pieces_from_infobox_ids_and_intro()
    {
        Assert.Equal([2370, 2371, 2372], ArmorSetsImporter.PieceIds(SpiderPage));
        Assert.Equal(["Spider Mask", "Spider Breastplate", "Spider Greaves"], ArmorSetsImporter.PieceNames(SpiderPage));
    }

    [Fact]
    public void Reads_the_set_bonus_list()
    {
        Assert.Equal(["+20 defense", "+28% summon damage", "+3 minion slots"], ArmorSetsImporter.Bonus(SpiderPage));
    }

    [Fact]
    public void Tabbed_variants_become_headings()
    {
        Assert.Equal(["Helmet:", "+50 defense", "+20% melee speed", "Mask:", "+36 defense", "+25% ammo conservation"],
            ArmorSetsImporter.Bonus(TabbedPage));
    }

    [Fact]
    public void Cleans_per_headpiece_defense()
    {
        const string raw = "<span class=\"i\">[[File:Adamantite Headgear.png|link=|Adamantite Headgear|20x16px]]</span>&#8239;&#58;&nbsp;32&#32;/&#32;" +
                           "<span class=\"i\">[[File:Adamantite Helmet.png|link=|Adamantite Helmet|20x16px]]</span>&#8239;&#58;&nbsp;50<span class=\"note-text \">&#32;(set)</span>";
        Assert.Equal("Adamantite Headgear 32 / Adamantite Helmet 50", ArmorSetsImporter.CleanDefense(raw));
        Assert.Equal("17", ArmorSetsImporter.CleanDefense("17<span class=\"note-text \">&#32;(set)</span>"));
    }
}

public class FishingImporterTests
{
    private const string Html = """
        <table class="terraria"><caption>Biome</caption><tr><th>Condition</th><th>Requirements</th></tr></table>
        <table class="terraria lined">
        <caption><span id="Corruption">Corruption</span>Corruption<sup class="reference">[23]</sup></caption>
        <tr><th colspan="5">General condition: <span>Corruption biome</span></th></tr>
        <tr><th>Fishing catch<sup>[i]</sup></th><th>Chance</th><th>Catch quality</th><th>Heights</th><th>Other conditions</th></tr>
        <tr>
          <td><span class="i"><a href="/wiki/Toxikarp">Toxikarp</a><span class="id">Internal Item ID: 3210</span></span></td>
          <td><span class="chance" data-sort-value="50">1/2 (50%)</span></td>
          <td><img alt="r"/> Extremely Rare</td>
          <td><li><span>Any</span></li></td>
          <td><li><a href="#hardmode">Hardmode</a></li></td>
        </tr>
        <tr>
          <td><span class="id">Internal NPC ID: 618</span></td><td>1/1</td><td>Plentiful</td><td><li>Any</li></td><td>N/A</td>
        </tr>
        </table>
        """;

    [Fact]
    public void Reads_catch_rows_with_pool_and_conditions()
    {
        var rows = FishingImporter.Parse(Html);
        var row = Assert.Single(rows); // the NPC row and the non-catch table are skipped
        Assert.Equal(3210, row.Item);
        Assert.Equal("Corruption", row.Pool);
        Assert.Equal(50, row.Chance);
        Assert.Equal("Extremely Rare", row.Quality);
        Assert.Empty(row.Heights); // "Any" height is implied
        Assert.Equal(["Corruption biome", "Hardmode"], row.Conditions);
    }
}

public class ProgressionTests
{
    private static Item I(int id, string name, bool hardmode = false) => new() { Id = id, Name = name, Hardmode = hardmode };

    [Theory]
    [InlineData(null, 0)]
    [InlineData("Only after one mechanical boss has been defeated", 5)]
    [InlineData("Only after one mechanical boss has been defeated / At any time", 0)]
    [InlineData("Only after Plantera has been defeated", 6)]
    [InlineData("when defeated on the same day; as the Wall of Flesh", 0)]
    public void Drop_notes_delay_drops(string? note, int stage) => Assert.Equal(stage, Progression.DropNoteStage(note));

    [Theory]
    [InlineData("Hardmode", true)]
    [InlineData("Pre-Hardmode", false)]
    [InlineData("Snow biome(overridable)", false)]
    public void Fishing_conditions(string condition, bool hardmode) => Assert.Equal(hardmode, Progression.IsHardmodeCondition(condition));

    [Fact]
    public void Hallow_mobs_are_hardmode()
    {
        Assert.Equal(4, Progression.NpcStage(new Npc { Name = "Pixie", Environment = "The Hallow" }));
        Assert.Equal(4, Progression.NpcStage(new Npc { Name = "Illuminant Bat", Environment = "Underground Hallow" }));
        Assert.Equal(0, Progression.NpcStage(new Npc { Name = "Slime", Environment = "Surface+Day+Halloween" }));
    }

    private static Dataset Sample()
    {
        var items = new List<Item>
        {
            I(1, "Wood"), I(2, "Work Bench"), I(3, "Demonite Bar"), I(4, "Light's Bane"), I(5, "Muramasa"),
            I(6, "Night's Edge"), I(7, "Hallowed Bar", true), I(8, "Excalibur", true), I(9, "Wood Wall"),
            I(10, "Pygmy Necklace"), I(11, "Treasure Bag (Plantera)", true), I(12, "Seedler", true),
        };
        Recipe R(int result, params (int Item, string Name)[] ings) => new()
        {
            Result = result, Ingredients = ings.Select(i => new Ingredient { Item = i.Item, Name = i.Name }).ToList(),
            Stations = [new Station { Name = "Work Bench", Items = [2] }],
        };
        return new Dataset
        {
            Items = items,
            Npcs =
            [
                new Npc { Name = "Eye of Cthulhu" }, new Npc { Name = "Plantera" }, new Npc { Name = "The Destroyer" },
                new Npc { Name = "Witch Doctor" },
            ],
            Recipes =
            [
                R(2, (1, "Wood")),
                R(4, (3, "Demonite Bar")),
                R(6, (4, "Light's Bane"), (5, "Muramasa")),
                R(8, (7, "Hallowed Bar")),
                R(9, (1, "Wood")), R(1, (9, "Wood Wall")), // reversible: Wood is not "made from" its wall
            ],
            Drops =
            [
                new Drop { Item = 3, Npc = "Eye of Cthulhu" },
                new Drop { Item = 5, SourceItem = 99 },
                new Drop { Item = 7, Npc = "The Destroyer" },
                new Drop { Item = 11, Npc = "Plantera" },
                new Drop { Item = 12, SourceItem = 11 },
            ],
        };
    }

    [Fact]
    public void Stages_follow_drops_recipes_and_vendors()
    {
        var d = Sample();
        d.Items.First(i => i.Id == 10).SoldBy = ["Witch Doctor"];
        Progression.Apply(d);
        int Stage(string name) => d.Items.First(i => i.Name == name).Stage!.Value;

        Assert.Equal(0, Stage("Wood"));
        Assert.Equal(0, Stage("Wood Wall"));
        Assert.Equal(1, Stage("Demonite Bar"));     // Eye of Cthulhu drop
        Assert.Equal(1, Stage("Light's Bane"));     // crafted from it
        Assert.Equal(3, Stage("Muramasa"));         // known Dungeon loot
        Assert.Equal(3, Stage("Night's Edge"));     // the latest ingredient wins
        Assert.Equal(5, Stage("Hallowed Bar"));     // mechanical boss drop
        Assert.Equal(5, Stage("Excalibur"));
        Assert.Equal(2, Stage("Pygmy Necklace"));   // Witch Doctor moves in after Queen Bee
        Assert.Equal(6, Stage("Seedler"));          // from Plantera's treasure bag
        Assert.Equal(6, d.Npcs.First(n => n.Name == "Plantera").Stage);
    }

    [Fact]
    public void Shimmer_and_reversible_recipes_are_not_progress()
    {
        var shimmer = new Recipe { Result = 1, Ingredients = [new Ingredient { Item = 2 }], Stations = [new Station { Name = "Shimmer" }] };
        var there = new Recipe { Result = 3, Ingredients = [new Ingredient { Item = 4 }], Stations = [] };
        var back = new Recipe { Result = 4, Ingredients = [new Ingredient { Item = 3 }], Stations = [] };
        var real = new Recipe { Result = 5, Ingredients = [new Ingredient { Item = 3 }], Stations = [] };
        Assert.Equal([real], Progression.ProgressionRecipes([shimmer, there, back, real]));
    }

    [Fact]
    public void Hardmode_items_are_never_before_hardmode()
    {
        var d = new Dataset { Items = [I(1, "Soul of Light", true)] };
        Progression.Apply(d);
        Assert.Equal(Progression.Hardmode, d.Items[0].Stage);
    }
}

public class ChangeTrackerTests
{
    private static Dataset Data(params Item[] items) => new()
    {
        Items = items.ToList(),
        Versions = [new GameVersion { Id = "1.4.4" }],
    };

    [Fact]
    public void First_sync_records_nothing()
    {
        Assert.Empty(ChangeTracker.Next(null, Data(new Item { Id = 1, Name = "A" })));
    }

    [Fact]
    public void Unchanged_sync_adds_no_entry_but_keeps_history()
    {
        var prev = Data(new Item { Id = 1, Name = "A" });
        prev.Changes = [new SyncChange { Added = [1] }];
        var log = ChangeTracker.Next(prev, Data(new Item { Id = 1, Name = "A" }));
        Assert.Single(log);
    }

    [Fact]
    public void Records_added_removed_and_changed_items()
    {
        var prev = Data(
            new Item { Id = 1, Name = "Minishark", Stats = { ["Damage"] = "6 (Ranged)" } },
            new Item { Id = 2, Name = "Old Thing" });
        var next = Data(
            new Item
            {
                Id = 1, Name = "Minishark", Stats = { ["Damage"] = "7 (Ranged)" },
                History = [new HistoryEntry { Version = "1.4.5", Notes = ["Damage increased from 6 to 7."] }],
            },
            new Item { Id = 3, Name = "New Thing" });
        next.Versions.Add(new GameVersion { Id = "1.4.5" });

        var c = Assert.Single(ChangeTracker.Next(prev, next, DateTimeOffset.UnixEpoch));
        Assert.Equal(["1.4.5"], c.NewVersions);
        Assert.Equal([3], c.Added);
        Assert.Equal("Old Thing", Assert.Single(c.Removed).Name);
        var item = Assert.Single(c.Changed);
        Assert.Equal(1, c.ChangedTotal);
        Assert.Contains(item.Fields, f => f is { Field: "Stat: Damage", Before: "6 (Ranged)", After: "7 (Ranged)" });
        Assert.Contains(item.Fields, f => f.Field == "History 1.4.5" && f.After == "Damage increased from 6 to 7.");
    }

    [Fact]
    public void Keeps_a_bounded_log_newest_first()
    {
        var prev = Data(new Item { Id = 1, Name = "A" });
        prev.Changes = Enumerable.Range(0, ChangeTracker.MaxEntries).Select(i => new SyncChange { Added = [i] }).ToList();
        var log = ChangeTracker.Next(prev, Data(new Item { Id = 1, Name = "A" }, new Item { Id = 2, Name = "B" }));
        Assert.Equal(ChangeTracker.MaxEntries, log.Count);
        Assert.Equal([2], log[0].Added);
    }
}

public class StatuesImporterTests
{
    private const string Page = """
        == Functional statues ==
        === Enemy statues ===
        {{:Statues/statue|Slime}}
        === Critter statues ===
        {{:Statues/statue|Bunny}}
        == Decorative statues ==
        Decorative statues have no function.
        {{itemlist|width=13em|class=terraria
        |{{:Statues/statue|Anvil}}
        |{{:Statues/statue|Lihzahrd Guardian|Lihzahrd Guardian<br/>Statue}}
        }}
        == Text statues ==
        {{itemlist|width=12em
        |{{:Statues/statue|'A'}}
        |{{:Statues/statue|'0'}}
        }}{{:Statues/statue|anchors off}}
        == Spawn limits ==
        {{:Statues/statue|Heart}}
        """;

    [Fact]
    public void Returns_only_decorative_and_text_statues()
    {
        Assert.Equal(["Anvil Statue", "Lihzahrd Guardian Statue", "'A' Statue", "'0' Statue"], StatuesImporter.Parse(Page));
    }
}
