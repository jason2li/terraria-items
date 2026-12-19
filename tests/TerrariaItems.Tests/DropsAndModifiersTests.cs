using TerrariaItems.Sync.Import;
using TerrariaItems.Sync.Linking;
using TerrariaItems.Sync.Model;

namespace TerrariaItems.Tests;

public class ModifiersImporterTests
{
    private const string L10n = """
        <includeonly>{{l10n/register|modifier|en
        	|none=<esc>The {{#replace:{{BASEPAGENAME}}|The |}} cannot be reforged, and therefore cannot have [[modifiers]].</esc>
        	|melee=<esc>{{#if:$plural$|Their|Its}} best [[Modifiers|modifier]] is '''Legendary'''.</esc>
        	|meleealt=<esc>{{#if:$plural$|Their|Its}} best [[Modifiers|modifier]] is '''Godly''' or '''Demonic'''. Both modifiers increase the average damage output by the same amount.</esc>
        	|harvest=<esc>{{#if:$plural$|Their|Its}} best [[Modifiers|modifier]] is '''Light''' for harvesting purposes and '''Legendary''' for combat purposes.</esc>
        	|ranged=<esc>{{#if:$plural$|Their|Its}} best [[Modifiers|modifier]] is '''Unreal'''.</esc>
        	|rainbow=<esc>{{#if:$plural$|Their|Its}} best [[Modifiers|modifier]] is '''Ruthless'''. The '''Mythical''' modifier has more stats, meaning that {{#rmatch:{{BASEPAGENAME}}|/^The .+/|{{BASEPAGENAME}}|the {{BASEPAGENAME}}}}'s $dps$ is optimized with Ruthless.</esc>
        }}
        {{l10n/register|modifier|de
        	|ranged=<esc>Der beste [[Modifikatoren|Modifikator]] ist '''Unwirklich'''.</esc>
        }}</includeonly>
        """;

    [Fact]
    public void Reads_only_the_english_sentences()
    {
        var s = ModifiersImporter.ParseSentences(L10n);
        Assert.Equal(6, s.Count);
        Assert.Contains("'''Unreal'''", s["ranged"]);
    }

    [Theory]
    [InlineData("ranged", "Unreal", "Its best modifier is Unreal.")]
    [InlineData("melee", "Legendary", "Its best modifier is Legendary.")]
    [InlineData("meleealt", "Godly|Demonic", "Its best modifier is Godly or Demonic. Both modifiers increase the average damage output by the same amount.")]
    [InlineData("harvest", "Light|Legendary", "Its best modifier is Light for harvesting purposes and Legendary for combat purposes.")]
    public void Describes_the_best_modifier(string key, string names, string text)
    {
        var best = ModifiersImporter.Describe(key, ModifiersImporter.ParseSentences(L10n), "Blood Rain Bow")!;
        Assert.Equal(names.Split('|'), best.Names);
        Assert.Equal(text, best.Text);
        Assert.False(best.CannotReforge);
    }

    [Fact]
    public void Fills_in_the_item_name()
    {
        var best = ModifiersImporter.Describe("rainbow", ModifiersImporter.ParseSentences(L10n), "Rainbow Gun")!;
        Assert.Equal("Its best modifier is Ruthless. The Mythical modifier has more stats, meaning that the Rainbow Gun's DPS is optimized with Ruthless.", best.Text);
        Assert.Equal(["Ruthless"], best.Names); // Mythical is only discussed as an alternative
        var named = ModifiersImporter.Describe("rainbow", ModifiersImporter.ParseSentences(L10n), "The Axe")!;
        Assert.Contains("meaning that The Axe's DPS", named.Text);
    }

    [Fact]
    public void None_means_cannot_be_reforged()
    {
        var best = ModifiersImporter.Describe("none", ModifiersImporter.ParseSentences(L10n), "Zenith")!;
        Assert.True(best.CannotReforge);
        Assert.Empty(best.Names);
    }

    [Fact]
    public void Unknown_key_gives_nothing() =>
        Assert.Null(ModifiersImporter.Describe("mystery", ModifiersImporter.ParseSentences(L10n), "X"));

    [Fact]
    public void Finds_template_calls_and_picks_the_main_key()
    {
        var keys = ModifiersImporter.ParseCalls("""
            == Notes ==
            {{modifier|prefixnote}}
            {{Modifier|plural=yes|melee}} and {{modifierinfo|Legendary}} {{modifiers}}
            {{modifier|legacyrangednokb}}
            """);
        Assert.Equal(["prefixnote", "melee", "legacyrangednokb"], keys);
        Assert.Equal("melee", ModifiersImporter.MainKey(keys));
    }
}

public class DropsImporterTests
{
    [Theory]
    [InlineData("""<span class="chance" data-sort-value="4.17">1/24 (4.17%)</span>""", 4.17)]
    [InlineData("12.5%", 12.5)]
    [InlineData("1/640", 0.1562)]
    [InlineData("", null)]
    public void Parses_drop_chance(string rate, double? expected)
    {
        var chance = DropsImporter.ParseChance(rate);
        if (expected == null) Assert.Null(chance);
        else Assert.Equal(expected.Value, chance!.Value, 3);
    }

    [Fact]
    public void Cleans_rate_markup() =>
        Assert.Equal("1/24 (4.17%)", DropsImporter.CleanRate("""<span class="chance" data-sort-value="4.17">1/24 (4.17%)</span>"""));

    [Fact]
    public void Keeps_the_desktop_note_only()
    {
        const string custom = """<span class="i">[[File:Tattered Bee Wing.png|link=Tattered Bee Wing|Tattered Bee Wing]]<span><span>[[Tattered Bee Wing]]</span></span></span><div class="note-text ">(<span class="eico s i1 i2 i4" title="Desktop, Console and Mobile versions"><b></b><i></i><span>(Desktop, Console and Mobile versions)</span></span> Only after one mechanical boss has been defeated<br/><span class="eico s i3 i5" title="Old-gen console and 3DS versions"><b></b><i></i><span>(Old-gen console and 3DS versions)</span></span> At any time)</div>""";
        Assert.Equal("Only after one mechanical boss has been defeated", DropsImporter.ParseNote(custom));
    }

    [Fact]
    public void Reads_a_simple_note() =>
        Assert.Equal("During wave 15 and up", DropsImporter.ParseNote(
            """<span class="i -w">[[File:Reindeer Bells.png|link=Reindeer Bells|Reindeer Bells]]<span><span>[[Reindeer Bells]]</span><span class="note">(During wave 15 and up)</span></span></span>"""));

    [Fact]
    public void Bonus_drops_belong_to_the_mob()
    {
        var row = new Dictionary<string, string> { ["nameraw"] = "Green Slime (bonus drop)", ["item"] = "Gel", ["isfromnpc"] = "1" };
        var drop = DropsImporter.Parse(row)!;
        Assert.Equal("Green Slime", drop.Source);
        Assert.Equal("Bonus drop", drop.Note);
    }

    [Fact]
    public void Skips_drops_that_are_not_on_desktop()
    {
        var oldGen = new Dictionary<string, string>
        {
            ["nameraw"] = "Some Mob", ["item"] = "Thing", ["isfromnpc"] = "1",
            ["name"] = """<span class=" eil"><span>[[Some Mob]]</span><span class="eico s i3 i5" title="Old-gen console and 3DS versions"><b></b><i></i><span>(Old-gen)</span></span></span>""",
        };
        Assert.Null(DropsImporter.Parse(oldGen));
        oldGen["name"] = """<span class=" eil"><span>[[Some Mob]]</span><span class="eico s i1 i2 i4" title="Desktop"><b></b><i></i><span>(Desktop)</span></span></span>""";
        Assert.NotNull(DropsImporter.Parse(oldGen));
    }
}

public class NpcsImporterTests
{
    [Fact]
    public void Takes_the_classic_mode_value() =>
        Assert.Equal("1800", NpcsImporter.ClassicValue(
            """<span class="mode-content"><span class="m-normal">1800 <span class="eico s i1 i2 i4" title="Desktop, Console and Mobile versions"><b></b><i></i><span>(Desktop, Console and Mobile versions)</span></span> / 1200 <span class="eico s i3 i5" title="Old-gen"><b></b><i></i><span>(Old-gen)</span></span></span><span class="m-expert">2700</span></span>"""));

    [Fact]
    public void Classic_value_with_extra_classes() =>
        Assert.Equal("80", NpcsImporter.ClassicValue(
            """<span class="npcstat"><span class="m-normal m-journey">80</span><span class="ssep">/</span><span class="m-expert mode-exclusive expert"><span class="s">160</span></span></span>"""));

    [Fact]
    public void Merges_variants_by_name()
    {
        var rows = new List<Dictionary<string, string>>
        {
            new() { ["nameraw"] = "Zombie", ["npcid"] = "-26", ["image"] = "[[File:Zombie (small).png]]" },
            new() { ["nameraw"] = "Zombie", ["npcid"] = "3", ["image"] = "[[File:Zombie.png|link=]]", ["name"] = "[[Zombie|Zombie]]",
                    ["life"] = """<span class="npcstat"><span class="m-normal">45</span></span>""", ["environment"] = "Night" },
            new() { ["nameraw"] = "Hellhound", ["npcid"] = "329", ["defense"] = """<span class="npcstat"><span class="m-all">38</span></span>""" },
        };
        var npcs = NpcsImporter.Parse(rows);
        Assert.Equal(["Hellhound", "Zombie"], npcs.Select(n => n.Name));
        var zombie = npcs[1];
        Assert.Equal([-26, 3], zombie.NpcIds);
        Assert.Equal("Zombie.png", zombie.ImageFile); // lowest positive id wins
        Assert.Equal("45", zombie.Life);
        Assert.Equal("Night", zombie.Environment);
        Assert.Equal("npc-zombie", zombie.IconKey);
        Assert.Equal("38", npcs[0].Defense);
    }
}

public class DropLinkingTests
{
    [Fact]
    public void Links_drops_to_mobs_and_containers()
    {
        var items = new List<Item>
        {
            new() { Id = 4381, Name = "Blood Rain Bow", Page = "Blood Rain Bow" },
            new() { Id = 3318, Name = "Treasure Bag (King Slime)", Page = "Treasure Bag (King Slime)" },
            new() { Id = 3090, Name = "Royal Gel", Page = "Royal Gel" },
        };
        var drops = new List<RawDrop>
        {
            new("Zombie Merman", true, "Blood Rain Bow", "1", "12.5%", "", true, true, true),
            new("Wandering Eye Fish", true, "Blood Rain Bow", "1", "12.5%", "", true, true, true),
            new("Treasure Bag (King Slime)", false, "Royal Gel", "1", "100%", "", false, true, true),
            new("Fishing", false, "Royal Gel", "1", "1%", "", true, true, true),
            new("Nobody", true, "Not An Item", "1", "1%", "", true, true, true),
        };
        var npcs = new List<Npc> { new() { Name = "Zombie Merman", NpcIds = [586] }, new() { Name = "Unused Mob" } };
        var builder = new DatasetBuilder();
        var ds = builder.Build(new RawData(items, [], [], [], [], [], drops, npcs));

        Assert.Equal(["Wandering Eye Fish", "Zombie Merman"], ds.Npcs.Select(n => n.Name)); // unused mob dropped, unknown mob added
        var bow = ds.Drops.Where(d => d.Item == 4381).ToList();
        Assert.Equal(2, bow.Count);
        Assert.All(bow, d => Assert.Equal(12.5, d.Chance));
        Assert.All(bow, d => Assert.Empty(d.Modes));

        var gel = ds.Drops.Where(d => d.Item == 3090).ToList();
        Assert.Equal(3318, gel[0].SourceItem);
        Assert.Equal(["expert", "master"], gel[0].Modes);
        Assert.Equal("Fishing", gel[1].Source);
        Assert.Contains(builder.Warnings, w => w.Contains("Not An Item"));
    }

    [Fact]
    public void Applies_best_modifier_to_every_item_on_the_page()
    {
        var items = new List<Item>
        {
            new() { Id = 1, Name = "Blue Phaseblade", Page = "Phaseblades" },
            new() { Id = 2, Name = "Red Phaseblade", Page = "Phaseblades" },
            new() { Id = 3, Name = "Zenith", Page = "Zenith" },
        };
        var modifiers = new RawModifiers(
            new Dictionary<string, string> { ["melee"] = "Its best [[Modifiers|modifier]] is '''Legendary'''." },
            new Dictionary<string, List<string>> { ["Phaseblades"] = ["prefixnote", "melee"], ["Zenith"] = ["none"] });
        var ds = new DatasetBuilder().Build(new RawData(items, [], [], [], [], [], Modifiers: modifiers));
        Assert.Equal(["Legendary"], ds.Items[0].BestModifier!.Names);
        Assert.Equal(["Legendary"], ds.Items[1].BestModifier!.Names);
        Assert.True(ds.Items[2].BestModifier!.CannotReforge);
    }
}

public class ObtainTests
{
    [Fact]
    public void Reads_vendors_from_tags() =>
        Assert.Equal(["Witch Doctor", "Traveling Merchant"], ItemsImporter.Vendors(
            ["vendor", "vendor:Witch Doctor", "vendor:Travelling Merchant", "vendor:seed:getfixedboi", "drop"]));

    [Theory]
    [InlineData("Dropped by the [[Tavernkeep]].", "Dropped by the Tavernkeep.")]
    [InlineData("Found on [[grass]] near placed [[Tombstones]].", "Found on grass near placed Tombstones.")]
    [InlineData("Crafted:&#32;<span class=\"recipes\">12 Adamantite Bar</span>", null)]
    [InlineData("", null)]
    public void Cleans_weapon_sources(string source, string? expected) =>
        Assert.Equal(expected, WeaponSourceImporter.Clean(source));

    [Fact]
    public void Vendors_become_mobs_that_sell()
    {
        var items = new List<Item>
        {
            new() { Id = 1158, Name = "Pygmy Necklace", Page = "Pygmy Necklace", SoldBy = ["witch doctor"] },
            new() { Id = 1, Name = "Thing", Page = "Thing" },
        };
        var npcs = new List<Npc> { new() { Name = "Witch Doctor", NpcIds = [228] } };
        var ds = new DatasetBuilder().Build(new RawData(items, [], [], [], [], [], [], npcs,
            WeaponSources: new Dictionary<string, string> { ["Thing"] = "Dropped by the Tavernkeep." }));
        Assert.Equal(["Witch Doctor"], ds.Npcs.Select(n => n.Name));
        Assert.Equal(["Witch Doctor"], ds.Items[1].SoldBy); // capitalization from the NPC table (items sorted by id)
        Assert.Equal("Dropped by the Tavernkeep.", ds.Items[0].Obtain);
    }
}
