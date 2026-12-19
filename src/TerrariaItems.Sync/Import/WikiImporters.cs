using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using TerrariaItems.Sync.Model;
using TerrariaItems.Sync.Wiki;

namespace TerrariaItems.Sync.Import;

/// <summary>Raw recipe row before names are resolved to item ids.</summary>
public sealed record RawRecipe(int? ResultId, string ResultName, int Amount, List<string> Stations, List<(string Name, int Qty)> Ingredients);

/// <summary>Raw Desktop history row for a wiki page.</summary>
public sealed record RawHistory(string Page, string Version, List<string> Notes);

/// <summary>Raw navbox group: navbox name, heading path, and linked page titles.</summary>
public sealed record RawNavGroup(string Navbox, string Group, List<string> Titles);

public static partial class ItemsImporter
{
    /// <summary>Cargo field → display label, in display order.</summary>
    private static readonly (string Field, string Label)[] StatFields =
    [
        ("damage", "Damage"), ("knockback", "Knockback"), ("critical", "Critical chance"), ("usetime", "Use time"),
        ("velocity", "Velocity"), ("mana", "Mana"), ("defense", "Defense"), ("pick", "Pickaxe power"),
        ("axe", "Axe power"), ("hammer", "Hammer power"), ("fishing", "Fishing power"), ("bait", "Bait power"),
        ("toolspeed", "Tool speed"), ("hheal", "Heals health"), ("mheal", "Heals mana"), ("bonus", "Bonus"),
        ("buffs", "Buffs"), ("debuffs", "Debuffs"), ("stack", "Max stack"), ("research", "Research"),
    ];

    public static async Task<List<Item>> FetchAsync(WikiClient wiki, CancellationToken ct)
    {
        var fields = "_pageName=page,itemid,name,internalname,image,imagefile,type,listcat,tag,rare,buy,sell,hardmode," +
                     "tooltip,unobtainable,placeable,consumable,autoswing,damagetype," +
                     string.Join(",", StatFields.Select(f => f.Field).Where(f => f != "damagetype"));
        var rows = await wiki.CargoQueryAsync("Items", fields, ct: ct);

        var items = new Dictionary<int, Item>();
        foreach (var r in rows)
        {
            if (!int.TryParse(r.GetValueOrDefault("itemid")?.Trim(), out var id)) continue; // armor-set rows have no id
            var item = Parse(id, r);
            // Keep one row per id, preferring the row whose page is the item's own page.
            if (items.TryGetValue(id, out var existing) && !(item.Page == item.Name && existing.Page != existing.Name))
                continue;
            items[id] = item;
        }
        return items.Values.OrderBy(i => i.Id).ToList();
    }

    internal static Item Parse(int id, IReadOnlyDictionary<string, string> r)
    {
        string F(string key) => r.GetValueOrDefault(key) ?? "";

        var page = WikitextParser.CleanText(F("page"));
        var name = WikitextParser.CleanText(F("name"));
        if (name.Length == 0) name = page;

        var item = new Item
        {
            Id = id,
            Name = name,
            InternalName = NullIfEmpty(WikitextParser.CleanText(F("internalname"))),
            Page = page,
            Url = WikiConstants.PageUrl(page),
            ImageFile = WikitextParser.ParseImageFile(F("imagefile")) ?? WikitextParser.ParseImageFile(F("image")),
            Types = WikitextParser.SplitList(F("type")),
            Categories = WikitextParser.SplitList(F("listcat")),
            Tags = WikitextParser.SplitList(F("tag")),
            Rarity = WikitextParser.ParseInt(F("rare")),
            Hardmode = WikitextParser.ParseBool(F("hardmode")),
            Buy = WikitextParser.ParseCoins(F("buy")),
            Sell = WikitextParser.ParseCoins(F("sell")),
            Tooltip = NullIfEmpty(WikitextParser.CleanText(F("tooltip"))),
            Unobtainable = WikitextParser.ParseBool(F("unobtainable")),
        };

        foreach (var (field, label) in StatFields)
        {
            var value = WikitextParser.CleanText(F(field).Replace("^", ", "));
            if (value.Length == 0) continue;
            if (field == "damage" && WikitextParser.CleanText(F("damagetype")) is { Length: > 0 } dt) value += $" ({dt})";
            if (field == "critical" && !value.Contains('%')) value += "%";
            item.Stats[label] = value;
        }
        if (WikitextParser.ParseBool(F("placeable"))) item.Stats["Placeable"] = "Yes";
        if (WikitextParser.ParseBool(F("consumable"))) item.Stats["Consumable"] = "Yes";
        if (WikitextParser.ParseBool(F("autoswing"))) item.Stats["Auto-swing"] = "Yes";

        item.SoldBy = Vendors(item.Tags);
        item.Removed = item.Categories.Concat(item.Tags)
            .Any(c => c.Contains("removed", StringComparison.OrdinalIgnoreCase));
        return item;
    }

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    /// <summary>Vendor names from tags like "vendor:Witch Doctor" (seed-only shops are skipped).</summary>
    internal static List<string> Vendors(IEnumerable<string> tags) =>
        tags.Where(t => t.StartsWith("vendor:", StringComparison.OrdinalIgnoreCase))
            .Select(t => t["vendor:".Length..].Trim())
            .Where(v => v.Length > 0 && !v.StartsWith("seed:", StringComparison.OrdinalIgnoreCase))
            .Select(v => v.Equals("Travelling Merchant", StringComparison.OrdinalIgnoreCase) ? "Traveling Merchant" : v)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}

/// <summary>The Weapon_source table: a short "how to obtain" sentence per weapon.</summary>
public static class WeaponSourceImporter
{
    public static async Task<Dictionary<string, string>> FetchAsync(WikiClient wiki, CancellationToken ct)
    {
        var rows = await wiki.CargoQueryAsync("Weapon_source", "weapon,source", "lang='en'", ct);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            var name = WikitextParser.CleanText(r.GetValueOrDefault("weapon"));
            var text = Clean(r.GetValueOrDefault("source"));
            if (name.Length > 0 && text != null) result.TryAdd(name, text);
        }
        return result;
    }

    /// <summary>Plain text, or null for "Crafted: …" (recipes are shown in full already).</summary>
    internal static string? Clean(string? source)
    {
        var text = WikitextParser.CleanText(source).Replace("\n", " ");
        if (text.Length == 0 || text.StartsWith("Crafted", StringComparison.OrdinalIgnoreCase)) return null;
        return text;
    }
}

public static class RecipesImporter
{
    public static async Task<List<RawRecipe>> FetchAsync(WikiClient wiki, CancellationToken ct)
    {
        var rows = await wiki.CargoQueryAsync("Recipes", "result,resultid,amount,version,station,ings,legacy", ct: ct);
        var recipes = new List<RawRecipe>();
        foreach (var r in rows)
        {
            if (WikitextParser.ParseBool(r.GetValueOrDefault("legacy"))) continue;
            var version = r.GetValueOrDefault("version") ?? "";
            // Empty version means "all current platforms"; otherwise keep only recipes that apply to Desktop.
            if (version.Trim().Length > 0 && !version.Contains("desktop", StringComparison.OrdinalIgnoreCase)) continue;

            recipes.Add(new RawRecipe(
                int.TryParse(r.GetValueOrDefault("resultid"), out var rid) ? rid : null,
                WikitextParser.CleanText(r.GetValueOrDefault("result")),
                WikitextParser.ParseInt(r.GetValueOrDefault("amount")) ?? 1,
                WikitextParser.ParseStations(r.GetValueOrDefault("station")),
                WikitextParser.ParseIngredients(r.GetValueOrDefault("ings"))));
        }
        return recipes;
    }
}

public static class HistoryImporter
{
    public static async Task<List<RawHistory>> FetchAsync(WikiClient wiki, CancellationToken ct)
    {
        var rows = await wiki.CargoQueryAsync("History", "_pageName=page,lang,patch,changes",
            "patch LIKE 'Desktop%' AND lang='en'", ct);
        var result = new List<RawHistory>();
        foreach (var r in rows)
        {
            var version = VersionUtil.FromPatch(r.GetValueOrDefault("patch"));
            if (version == null) continue;
            var notes = WikitextParser.SplitNotes(r.GetValueOrDefault("changes"));
            if (notes.Count == 0) continue;
            result.Add(new RawHistory(WikitextParser.CleanText(r.GetValueOrDefault("page")), version, notes));
        }
        return result;
    }
}

public static partial class VersionsImporter
{
    public const string Page = "Desktop version history";

    public static async Task<List<GameVersion>> FetchAsync(WikiClient wiki, CancellationToken ct) =>
        Parse(await wiki.WikitextAsync(Page, ct) ?? "");

    /// <summary>Parses the version table: rows of '''[[1.4.4]]''' | {{date|2022|9|28}} | Name | Notes.</summary>
    public static List<GameVersion> Parse(string wikitext)
    {
        var versions = new List<GameVersion>();
        foreach (var row in wikitext.Split("\n|-"))
        {
            var vm = VersionCellRegex().Match(row);
            if (!vm.Success) continue;
            var cells = row.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith('|')).Select(l => l[1..].Trim()).ToList();
            var dm = DateRegex().Match(row);
            string? released = dm.Success
                ? $"{int.Parse(dm.Groups[1].Value):0000}-{int.Parse(dm.Groups[2].Value):00}-{int.Parse(dm.Groups[3].Value):00}"
                : null;
            // cells: [version, date, name, notes]
            var name = cells.Count > 2 ? WikitextParser.CleanText(cells[2]) : "";
            versions.Add(new GameVersion
            {
                Id = vm.Groups[1].Value,
                Released = released,
                Name = name.Length > 0 ? name : null,
            });
        }
        return versions;
    }

    [GeneratedRegex(@"'''\[\[(\d+(?:\.\d+)+)(?:\|[^\]]*)?\]\]'''")]
    private static partial Regex VersionCellRegex();

    [GeneratedRegex(@"\{\{date\|(\d{4})\|(\d{1,2})\|(\d{1,2})")]
    private static partial Regex DateRegex();
}

public static partial class RecipeGroupsImporter
{
    public const string Page = "Alternative crafting ingredients";

    public static async Task<Dictionary<string, List<int>>> FetchAsync(WikiClient wiki, CancellationToken ct) =>
        Parse(await wiki.WikitextAsync(Page, ct) ?? "");

    /// <summary>Parses {{#arraydefine:ids-Iron Bar|22, 704|,}} into "Any Iron Bar" → [22, 704].</summary>
    public static Dictionary<string, List<int>> Parse(string wikitext)
    {
        var groups = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in GroupRegex().Matches(wikitext))
        {
            var ids = m.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => int.TryParse(s, out var n) ? n : (int?)null)
                .OfType<int>()
                .ToList();
            if (ids.Count > 0) groups["Any " + m.Groups[1].Value.Trim()] = ids;
        }
        return groups;
    }

    [GeneratedRegex(@"\{\{#arraydefine:ids-([^|]+)\|([^|}]*)")]
    private static partial Regex GroupRegex();
}

public static class NavboxImporter
{
    public const string Category = "Category:Navigational templates";

    /// <summary>Navboxes that are about the wiki itself, not item families.</summary>
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        "Navbox", "I18nNavbox", "Archive-box", "Data IDs", "DPL Manual", "Help", "Stubs and rewrites",
        "Software navigation", "Games", "Guides", "Associated Content", "Old-gen console items",
        "Old-gen console enemies", "Desktop versions", "Game mechanics", "Biomes", "Events",
    };

    public static async Task<List<RawNavGroup>> FetchAsync(WikiClient wiki, CancellationToken ct)
    {
        var titles = await wiki.CategoryMembersAsync(Category, ns: 10, ct);
        var set = new HashSet<string>(titles, StringComparer.OrdinalIgnoreCase);
        var bases = titles
            .Where(t => !t.Contains('/'))
            .Select(t => t["Template:".Length..])
            .Where(n => !Excluded.Contains(n) && !n.StartsWith("Navbar", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var groups = new List<RawNavGroup>();
        var done = 0;
        var progress = new ConsoleProgress();
        foreach (var name in bases)
        {
            var page = set.Contains($"Template:{name}/content-current") ? $"Template:{name}/content-current"
                : set.Contains($"Template:{name}/content") ? $"Template:{name}/content"
                : $"Template:{name}";
            var html = await wiki.ParseHtmlAsync(page, ct);
            if (html != null) groups.AddRange(ParseHtml(DisplayName(name), html));
            progress.Report($"  navboxes: {++done}/{bases.Count}");
        }
        progress.Done();
        return groups;
    }

    private static string DisplayName(string template) =>
        template.StartsWith("Master Template ", StringComparison.OrdinalIgnoreCase) ? template["Master Template ".Length..] : template;

    /// <summary>Extracts every leaf list of the first navbox in the HTML, labelled with its heading path.</summary>
    public static List<RawNavGroup> ParseHtml(string navbox, string html)
    {
        var doc = new HtmlParser().ParseDocument(html);
        var root = doc.QuerySelector(".ranger-navbox");
        if (root == null) return [];

        var result = new List<RawNavGroup>();
        foreach (var list in root.QuerySelectorAll(".ranger-list"))
        {
            var titles = list.QuerySelectorAll("a[title]")
                .Where(a => (a.GetAttribute("href") ?? "").StartsWith("/wiki/"))
                .Select(a => a.GetAttribute("title")!.Trim())
                .Where(t => t.Length > 0 && !t.Contains(':'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (titles.Count == 0) continue;
            result.Add(new RawNavGroup(navbox, string.Join(" › ", HeadingPath(list, root)), titles));
        }
        return result;
    }

    private static List<string> HeadingPath(IElement list, IElement root)
    {
        var labels = new List<string>();
        for (var e = list.ParentElement; e != null && e != root; e = e.ParentElement)
        {
            if (e.ClassList.Contains("ranger-listbox") && e.PreviousElementSibling is { } g && g.ClassList.Contains("ranger-group"))
                AddLabel(labels, g.TextContent);
            if (e.ClassList.Contains("ranger-section") &&
                e.Children.FirstOrDefault(c => c.ClassList.Contains("ranger-header")) is { } h)
                AddLabel(labels, h.TextContent);
        }
        return labels;
    }

    private static void AddLabel(List<string> labels, string text)
    {
        var t = WikitextParser.CleanText(text).Replace('\n', ' ');
        if (t.Length > 0) labels.Insert(0, t);
    }
}
