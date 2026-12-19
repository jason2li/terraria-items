using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using TerrariaItems.Sync.Model;
using TerrariaItems.Sync.Wiki;

namespace TerrariaItems.Sync.Import;

/// <summary>An armor-set page before its piece names are resolved to item ids.</summary>
public sealed record RawArmorSet(string Name, string Page, string? Defense, bool Hardmode, bool Vanity,
    List<int> PieceIds, List<string> PieceNames, List<string> Bonus);

/// <summary>A fishing-table row before linking; items are already ids.</summary>
public sealed record RawFishingCatch(int Item, string Pool, string? Rate, double? Chance, string? Quality,
    List<string> Heights, List<string> Conditions);

/// <summary>
/// Armor sets: the Items Cargo table has one row per set (no item id) with its total defense; the set's own page
/// lists the pieces (item infoboxes with "auto = id") and the set bonus ("The full set grants …" bullet list).
/// </summary>
public static partial class ArmorSetsImporter
{
    public static async Task<List<RawArmorSet>> FetchAsync(WikiClient wiki, CancellationToken ct)
    {
        var rows = await wiki.CargoQueryAsync("Items", "_pageName=page,name,type,defense,hardmode",
            "itemid IS NULL OR itemid=''", ct);
        var sets = rows
            .Select(r => (Page: WikitextParser.CleanText(r.GetValueOrDefault("page")), Row: r))
            .Where(x => x.Page.Length > 0 && WikitextParser.SplitList(x.Row.GetValueOrDefault("type"))
                .Any(t => t.Equals("set", StringComparison.OrdinalIgnoreCase)))
            .GroupBy(x => x.Page, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        var pages = await wiki.PageWikitextsAsync(sets.Select(s => s.Page), ct);

        var result = new List<RawArmorSet>();
        foreach (var (page, row) in sets)
        {
            var name = WikitextParser.CleanText(row.GetValueOrDefault("name"));
            var types = WikitextParser.SplitList(row.GetValueOrDefault("type"));
            var text = pages.GetValueOrDefault(page) ?? "";
            result.Add(new RawArmorSet(
                name.Length > 0 ? name : page,
                page,
                CleanDefense(row.GetValueOrDefault("defense")),
                WikitextParser.ParseBool(row.GetValueOrDefault("hardmode")),
                types.Any(t => t.Equals("vanity", StringComparison.OrdinalIgnoreCase)),
                PieceIds(text),
                PieceNames(text),
                Bonus(text)));
        }
        return result.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>"[[File:X.png|link=|Adamantite Helmet|20x16px]]: 50 / … (set)" → "Adamantite Helmet 50 / …".</summary>
    internal static string? CleanDefense(string? defense)
    {
        if (string.IsNullOrWhiteSpace(defense)) return null;
        var s = DefenseIconRegex().Replace(System.Net.WebUtility.HtmlDecode(defense), m => m.Groups[1].Value + " ");
        s = WikitextParser.CleanText(s).Replace("(set)", "");
        s = Regex.Replace(Regex.Replace(s, @"\s*:\s*", " "), @"\s+", " ").Trim();
        return s.Length > 0 ? s : null;
    }

    internal static List<int> PieceIds(string wikitext) =>
        AutoIdRegex().Matches(wikitext).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
            .Distinct().ToList();

    /// <summary>Bold names in the opening paragraph: "consisting of the '''Spider Mask''', …".</summary>
    internal static List<string> PieceNames(string wikitext)
    {
        var intro = wikitext.Split("\n==", 2)[0];
        var consisting = intro.IndexOf("consist", StringComparison.OrdinalIgnoreCase);
        if (consisting < 0) return [];
        var paragraph = intro[consisting..].Split("\n\n", 2)[0];
        return BoldRegex().Matches(paragraph).Select(m => WikitextParser.CleanText(m.Groups[1].Value))
            .Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The bullet list after "The full set grants …" / "set bonus". Tabbed variants ("|-|Helmet=") become
    /// heading lines ending in ':'.
    /// </summary>
    internal static List<string> Bonus(string wikitext)
    {
        var lines = wikitext.Replace("\r", "").Split('\n');
        var start = Array.FindIndex(lines, l => !l.TrimStart().StartsWith('*') && BonusIntroRegex().IsMatch(l));
        if (start < 0) return [];

        var result = new List<string>();
        var inTabber = false;
        for (var i = start + 1; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith("==")) break;
            if (line.StartsWith("<tabber", StringComparison.OrdinalIgnoreCase)) { inTabber = true; continue; }
            if (line.StartsWith("</tabber", StringComparison.OrdinalIgnoreCase)) { inTabber = false; continue; }
            var tab = TabRegex().Match(line);
            if (tab.Success)
            {
                result.Add(WikitextParser.CleanText(tab.Groups[1].Value) + ":");
                var rest = WikitextParser.CleanText(tab.Groups[2].Value.TrimStart('*').Trim());
                if (rest.Length > 0) result.Add(rest);
                continue;
            }
            if (line.StartsWith('*'))
            {
                var text = WikitextParser.CleanText(line.TrimStart('*', ' '));
                if (text.Length > 0) result.Add(text);
                continue;
            }
            if (line.Length == 0) { if (!inTabber && result.Count > 0) break; continue; }
            if (!inTabber && result.Count > 0) break; // the paragraph after the list
        }
        if (result.Count == 0)
        {
            // "The set bonus is X." written as a sentence.
            var sentence = WikitextParser.CleanText(lines[start]);
            if (sentence.Length > 0) result.Add(sentence);
        }
        // A heading with nothing under it is noise.
        return result.Where((l, i) => !l.EndsWith(':') || (i + 1 < result.Count && !result[i + 1].EndsWith(':'))).ToList();
    }

    [GeneratedRegex(@"\[\[File:[^|\]]+\|(?:[^|\]]*\|)*?([^|\]=]+?)\|\d*x?\d+px\]\]", RegexOptions.IgnoreCase)]
    private static partial Regex DefenseIconRegex();

    [GeneratedRegex(@"\|\s*auto\s*=\s*(\d+)")]
    private static partial Regex AutoIdRegex();

    [GeneratedRegex(@"'''(.+?)'''")]
    private static partial Regex BoldRegex();

    [GeneratedRegex(@"full set (grants|gives|provides)|set bonus", RegexOptions.IgnoreCase)]
    private static partial Regex BonusIntroRegex();

    [GeneratedRegex(@"^\|-\|\s*([^=]+?)\s*=(.*)$")]
    private static partial Regex TabRegex();
}

/// <summary>Reads the catch tables on the wiki's "Fishing catches" page (one per liquid, biome or catch kind).</summary>
public static partial class FishingImporter
{
    public const string Page = "Fishing catches";

    public static async Task<List<RawFishingCatch>> FetchAsync(WikiClient wiki, CancellationToken ct)
    {
        var html = await wiki.ParseHtmlAsync(Page, ct);
        return html == null ? [] : Parse(html);
    }

    internal static List<RawFishingCatch> Parse(string html)
    {
        var doc = new HtmlParser().ParseDocument(html);
        var result = new List<RawFishingCatch>();
        foreach (var table in doc.QuerySelectorAll("table"))
        {
            var caption = table.QuerySelector("caption");
            var header = table.QuerySelectorAll("th").Select(th => th.TextContent).ToList();
            if (caption == null || !header.Any(h => h.TrimStart().StartsWith("Fishing catch", StringComparison.OrdinalIgnoreCase))) continue;
            var pool = PoolName(caption);
            var general = header.Select(h => h.Trim()).FirstOrDefault(h => h.StartsWith("General condition", StringComparison.OrdinalIgnoreCase));
            var generalCondition = general == null ? null : Clean(general[(general.IndexOf(':') + 1)..]);
            if (generalCondition is "N/A" or "") generalCondition = null;

            foreach (var row in table.QuerySelectorAll("tr"))
            {
                var cells = row.Children.Where(c => c.LocalName == "td").ToList();
                if (cells.Count < 5) continue;
                var ids = cells[0].QuerySelectorAll(".id").Select(e => e.TextContent)
                    .Where(t => t.Contains("Item ID", StringComparison.OrdinalIgnoreCase))
                    .Select(t => IdRegex().Match(t)).Where(m => m.Success)
                    .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Distinct().ToList();
                if (ids.Count == 0) continue;

                var chanceEl = cells[1].QuerySelector(".chance");
                var rate = Clean(cells[1].TextContent);
                double? chance = chanceEl?.GetAttribute("data-sort-value") is { } sv &&
                                 double.TryParse(sv, NumberStyles.Float, CultureInfo.InvariantCulture, out var c) ? c : null;
                var quality = Clean(cells[2].TextContent.Replace("\n", " "));
                var heights = ListItems(cells[3]).Where(h => h != "Any").ToList();
                var conditions = ListItems(cells[4]).Where(x => x != "N/A").ToList();
                if (generalCondition != null) conditions.Insert(0, generalCondition);
                foreach (var id in ids)
                    result.Add(new RawFishingCatch(id, pool, rate.Length > 0 ? rate : null, chance,
                        quality.Length > 0 ? quality : null, heights, conditions));
            }
        }
        return result;
    }

    /// <summary>Captions repeat their text for an anchor and end with a footnote: "CorruptionCorruption[23]" → "Corruption".</summary>
    internal static string PoolName(IElement caption)
    {
        var text = FootnoteRegex().Replace(caption.TextContent, "").Trim();
        if (text.Length % 2 == 0 && text[..(text.Length / 2)] == text[(text.Length / 2)..]) text = text[..(text.Length / 2)];
        return text.Trim();
    }

    private static List<string> ListItems(IElement cell)
    {
        var items = cell.QuerySelectorAll("li").Select(li => Clean(li.TextContent)).Where(t => t.Length > 0).ToList();
        if (items.Count == 0 && Clean(cell.TextContent) is { Length: > 0 } single) items.Add(single);
        return items.Distinct().ToList();
    }

    private static string Clean(string s) => Regex.Replace(FootnoteRegex().Replace(s, ""), @"\s+", " ").Trim();

    [GeneratedRegex(@"Item ID:\s*(\d+)")]
    private static partial Regex IdRegex();

    [GeneratedRegex(@"\[[^\]]{1,3}\]")]
    private static partial Regex FootnoteRegex();
}
