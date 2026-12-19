using TerrariaItems.Sync.Import;
using TerrariaItems.Sync.Linking;
using TerrariaItems.Sync.Model;
using TerrariaItems.Sync.Wiki;

namespace TerrariaItems.Tests;

public class WikitextParserTests
{
    [Theory]
    [InlineData("Crafting requirement of 10 [[Platinum Bar]]s reduced to 7.", "Crafting requirement of 10 Platinum Bars reduced to 7.")]
    [InlineData("Now drops from [[Skeletron|the boss]].", "Now drops from the boss.")]
    [InlineData("Works with {{item|Amethyst Staff|Amethyst}} too", "Works with Amethyst too")]
    [InlineData("Damage increased.<ref>source</ref>", "Damage increased.")]
    [InlineData("<span class=\"gameText\">Diamonds shine<br/>Its power</span>", "Diamonds shine\nIts power")]
    [InlineData("Aaron&#039;s set", "Aaron's set")]
    [InlineData("[[File:Foo.png|20px]] Sprite updated.", "Sprite updated.")]
    public void CleanText_strips_markup(string input, string expected) =>
        Assert.Equal(expected, WikitextParser.CleanText(input));

    [Fact]
    public void SplitNotes_splits_bullets()
    {
        var notes = WikitextParser.SplitNotes("\n** Damage decreased from 26 to 23.\n** Mana cost increased from 5 to 8.");
        Assert.Equal(["Damage decreased from 26 to 23.", "Mana cost increased from 5 to 8."], notes);
    }

    [Fact]
    public void SplitNotes_single_line() =>
        Assert.Equal(["Introduced."], WikitextParser.SplitNotes("Introduced."));

    [Fact]
    public void ParseIngredients_reads_names_and_quantities()
    {
        var ings = WikitextParser.ParseIngredients("¦Diamond¦8^¦Platinum Bar¦7^¦Any Wood¦");
        Assert.Equal([("Diamond", 8), ("Platinum Bar", 7), ("Any Wood", 1)], ings);
    }

    [Theory]
    [InlineData("Work Bench and Ecto Mist", new[] { "Work Bench", "Ecto Mist" })]
    [InlineData("Iron Anvil", new[] { "Iron Anvil" })]
    [InlineData("", new[] { "By Hand" })]
    public void ParseStations_splits_on_and(string input, string[] expected) =>
        Assert.Equal(expected, WikitextParser.ParseStations(input));

    [Fact]
    public void ParseCoins_uses_sort_value() =>
        Assert.Equal(6000, WikitextParser.ParseCoins("<span class=\"coin\" data-sort-value=\"6000\" title=\"60 Silver\">60</span>"));

    [Theory]
    [InlineData("2", 2)]
    [InlineData("-12", -12)]
    [InlineData("", null)]
    public void ParseInt_handles_negatives_and_empty(string input, int? expected) =>
        Assert.Equal(expected, WikitextParser.ParseInt(input));

    [Fact]
    public void SplitList_drops_cargo_suffixes() =>
        Assert.Equal(["projectile melee", "Melee weapons"], WikitextParser.SplitList("projectile melee|+^Melee weapons"));

    [Fact]
    public void ParseImageFile_reads_file_link() =>
        Assert.Equal("Diamond Staff.png", WikitextParser.ParseImageFile("[[File:Diamond Staff.png|Diamond Staff item sprite|link=]]"));
}

public class VersionTests
{
    [Theory]
    [InlineData("Desktop 1.2.3", "1.2.3")]
    [InlineData("Desktop-Release", "1.0")]
    [InlineData("Console 1.02", null)]
    [InlineData("Desktop 1.1/tr|Masaüstü 1.1", null)]
    public void FromPatch(string patch, string? expected) => Assert.Equal(expected, VersionUtil.FromPatch(patch));

    [Theory]
    [InlineData("1.4.4.9", "1.4.4")]
    [InlineData("1.4.0.1", "1.4.0")]
    [InlineData("1.2.3.1", "1.2")]
    [InlineData("1.0", "1.0")]
    public void Line(string version, string expected) => Assert.Equal(expected, VersionUtil.Line(version));

    [Fact]
    public void Compare_is_numeric()
    {
        var sorted = new[] { "1.4.10", "1.4.4.9", "1.2", "1.4.4", "1.10", "1.0" }.Order(VersionUtil.Comparer).ToArray();
        Assert.Equal(["1.0", "1.2", "1.4.4", "1.4.4.9", "1.4.10", "1.10"], sorted);
    }

    [Fact]
    public void VersionsImporter_parses_table()
    {
        const string wikitext = """
            {| class="terraria"
            |-
            | {{anchor|1.4.4}} '''[[1.4.4]]'''
            | {{date|2022|9|28}}
            | Labor of Love
            | Lots.
            |-
            | {{anchor|1.0}}'''[[1.0]]'''
            | {{date|2011|05|16}}
            | Official Release
            |
            |}
            """;
        var versions = VersionsImporter.Parse(wikitext);
        Assert.Equal(2, versions.Count);
        Assert.Equal("1.4.4", versions[0].Id);
        Assert.Equal("2022-09-28", versions[0].Released);
        Assert.Equal("Labor of Love", versions[0].Name);
        Assert.Equal("1.0", versions[1].Id);
    }
}

public class ImporterTests
{
    [Fact]
    public void RecipeGroups_parses_arraydefine()
    {
        const string text = "{{#arraydefine:ids-Wood|9, 619, 620|,}}<!--\n-->{{#arraydefine:ids-Iron Bar|22, 704|,}}";
        var groups = RecipeGroupsImporter.Parse(text);
        Assert.Equal([9, 619, 620], groups["Any Wood"]);
        Assert.Equal([22, 704], groups["Any Iron Bar"]);
    }

    [Fact]
    public void Navbox_parses_leaf_lists_with_headings()
    {
        const string html = """
            <div class="ranger-navbox"><div class="ranger-title"><div class="ranger-title-text"><a href="/wiki/Weapons" title="Weapons">Weapons</a></div></div>
            <div class="ranger-section"><div class="ranger-header"><div class="ranger-header-text">Melee Weapons</div></div>
              <div class="ranger-section-body"><div class="ranger-row">
                <div class="ranger-group level-0"><div class="ranger-wrap">Shortswords</div></div>
                <div class="ranger-listbox"><div class="ranger-wrap"><div class="ranger-list"><ul>
                  <li><a href="/wiki/Copper_Shortsword" title="Copper Shortsword">Copper</a></li>
                  <li><a href="/wiki/Tin_Shortsword" title="Tin Shortsword">Tin</a></li>
                </ul></div></div></div>
              </div></div>
            </div></div>
            """;
        var groups = NavboxImporter.ParseHtml("Weapons", html);
        var g = Assert.Single(groups);
        Assert.Equal("Melee Weapons › Shortswords", g.Group);
        Assert.Equal(["Copper Shortsword", "Tin Shortsword"], g.Titles);
    }
}

public class DatasetBuilderTests
{
    private static Item NewItem(int id, string name, string? page = null) =>
        new() { Id = id, Name = name, Page = page ?? name };

    [Fact]
    public void Links_recipes_groups_history_and_related()
    {
        var items = new List<Item>
        {
            NewItem(22, "Iron Bar"), NewItem(704, "Lead Bar"), NewItem(35, "Iron Anvil"), NewItem(716, "Lead Anvil"),
            NewItem(706, "Platinum Bar"), NewItem(178, "Diamond"), NewItem(744, "Diamond Staff"), NewItem(743, "Ruby Staff"),
            NewItem(1, "Chest"),
        };
        var raw = new RawData(
            items,
            [
                new RawRecipe(744, "Diamond Staff", 1, ["Iron Anvil"], [("Diamond", 8), ("Platinum Bar", 7)]),
                new RawRecipe(null, "Chest", 1, ["Work Bench"], [("Any Iron Bar", 2), ("Mystery Thing", 1)]),
            ],
            [
                new RawHistory("Diamond Staff", "1.2", ["Introduced."]),
                new RawHistory("Diamond Staff", "1.4.5.7", ["Crafting requirement of 10 Platinum Bars reduced to 7."]),
            ],
            [new GameVersion { Id = "1.4.5.7" }, new GameVersion { Id = "1.2" }],
            new Dictionary<string, List<int>> { ["Any Iron Bar"] = [22, 704] },
            [new RawNavGroup("Gem staves", "", ["Diamond Staff", "Ruby Staff", "Not An Item"])]);

        var builder = new DatasetBuilder();
        var ds = builder.Build(raw);

        var staffRecipe = ds.Recipes.Single(r => r.Result == 744);
        Assert.Equal([35, 716], staffRecipe.Stations.Single().Items);
        Assert.Equal([178, 706], staffRecipe.Ingredients.Select(i => i.Item!.Value));

        var chestRecipe = ds.Recipes.Single(r => r.Result == 1);
        Assert.True(chestRecipe.Ingredients[0].Group);
        Assert.Contains(builder.Warnings, w => w.Contains("Mystery Thing"));
        Assert.Contains(builder.Warnings, w => w.Contains("Work Bench"));

        var staff = ds.Items.Single(i => i.Id == 744);
        Assert.Equal("1.2", staff.Introduced);
        Assert.Equal(["1.4.5.7", "1.2"], staff.History.Select(h => h.Version));

        var group = Assert.Single(ds.RelatedGroups);
        Assert.Equal([744, 743], group.Items);
        Assert.Equal([group.Id], staff.Related);

        Assert.Equal(["1.2", "1.4.5.7"], ds.Versions.Select(v => v.Id));
        Assert.Equal("1.4.5", ds.Versions[1].Line);
    }

    [Fact]
    public void Estimates_introduced_version_from_id_neighbours()
    {
        var versions = new List<GameVersion>
        {
            new() { Id = "1.2", Order = 0 }, new() { Id = "1.2.4", Order = 1 }, new() { Id = "1.3.0.1", Order = 2 },
        };
        var items = Enumerable.Range(1, 20).Select(i => NewItem(i, "Item " + i)).ToList();
        for (var i = 0; i < 8; i++) items[i].Introduced = "1.2";       // ids 1-8
        items[9].Introduced = "1.2.4"; items[10].Introduced = "1.2.4"; items[11].Introduced = "1.2.4"; // ids 10-12
        for (var i = 14; i < 20; i++) items[i].Introduced = "1.3.0.1"; // ids 15-20

        DatasetBuilder.EstimateIntroducedFromIds(items, versions);

        Assert.Equal("1.2", items[8].Introduced);   // id 9: between 1.2 and 1.2.4, same line → lower bound
        Assert.True(items[8].IntroducedEstimated);
        Assert.Null(items[12].Introduced);          // id 13: between 1.2.x and 1.3 → ambiguous, left unknown
        Assert.False(items[0].IntroducedEstimated);
    }

    [Fact]
    public void Shared_pages_only_take_notes_that_name_the_item()
    {
        var helmet = NewItem(1, "Platinum Helmet", "Platinum armor");
        var row = new RawHistory("Platinum armor", "1.4.0.1", ["Platinum Helmet defense increased.", "Set bonus changed."]);
        Assert.Equal(["Platinum Helmet defense increased."], DatasetBuilder.RelevantNotes(helmet, row, itemsOnPage: 3));

        var generic = new RawHistory("Platinum armor", "1.2", ["Introduced."]);
        Assert.Equal(["Introduced."], DatasetBuilder.RelevantNotes(helmet, generic, itemsOnPage: 3));
        Assert.Empty(DatasetBuilder.RelevantNotes(helmet, generic, itemsOnPage: 200));
    }
}
