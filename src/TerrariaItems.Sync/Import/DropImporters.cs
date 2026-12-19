using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using TerrariaItems.Sync.Model;
using TerrariaItems.Sync.Wiki;

namespace TerrariaItems.Sync.Import;

/// <summary>A row of the Cargo Drops table, cleaned but not yet linked to item ids.</summary>
/// <param name="Rate">Raw rate markup; see <see cref="DropsImporter.CleanRate"/>.</param>
public sealed record RawDrop(
    string Source, bool FromNpc, string Item, string Quantity, string Rate, string Note,
    bool Normal, bool Expert, bool Master);

/// <summary>The modifier template's English sentences (by key) and the keys each page passes to it.</summary>
public sealed record RawModifiers(Dictionary<string, string> Sentences, Dictionary<string, List<string>> KeysByPage);

public static partial class DropsImporter
{
    private const string BonusSuffix = " (bonus drop)";

    public static async Task<List<RawDrop>> FetchAsync(WikiClient wiki, CancellationToken ct)
    {
        var rows = await wiki.CargoQueryAsync("Drops", "nameraw,name,item,quantity,rate,custom,isfromnpc,normal,expert,master", ct: ct);
        return rows.Select(Parse).OfType<RawDrop>().ToList();
    }

    internal static RawDrop? Parse(IReadOnlyDictionary<string, string> r)
    {
        string F(string key) => r.GetValueOrDefault(key) ?? "";
        // Drops that exist only on old-gen console / 3DS carry version icons without the Desktop one (i1).
        if (!IsOnDesktop(F("name"))) return null;
        var source = WikitextParser.CleanText(F("nameraw"));
        var item = WikitextParser.CleanText(F("item"));
        if (source.Length == 0 || item.Length == 0) return null;
        var note = ParseNote(F("custom"));
        // "Green Slime (bonus drop)" is the same mob; keep the fact as a note.
        if (source.EndsWith(BonusSuffix, StringComparison.OrdinalIgnoreCase))
        {
            source = source[..^BonusSuffix.Length];
            note = note.Length > 0 ? "Bonus drop; " + note : "Bonus drop";
        }
        return new RawDrop(source, WikitextParser.ParseBool(F("isfromnpc")), item,
            WikitextParser.CleanText(F("quantity")), F("rate"), note,
            WikitextParser.ParseBool(F("normal")), WikitextParser.ParseBool(F("expert")), WikitextParser.ParseBool(F("master")));
    }

    /// <summary>False when the markup has version icons and none of them is Desktop.</summary>
    internal static bool IsOnDesktop(string html)
    {
        var icons = EicoRegex().Matches(html);
        return icons.Count == 0 || icons.Any(m => m.Groups[1].Value.Split(' ').Contains("i1"));
    }

    /// <summary>"&lt;span class=chance ...&gt;1/24 (4.17%)&lt;/span&gt;" → "1/24 (4.17%)".</summary>
    public static string? CleanRate(string rate)
    {
        var text = WikitextParser.CleanText(rate);
        return text.Length == 0 ? null : text;
    }

    /// <summary>Drop chance in percent from "data-sort-value", "12.5%" or "1/640".</summary>
    public static double? ParseChance(string rate)
    {
        var sort = SortValueRegex().Match(rate);
        if (sort.Success && double.TryParse(sort.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return v;
        var text = WikitextParser.CleanText(rate);
        var pct = PercentRegex().Match(text);
        if (pct.Success && double.TryParse(pct.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return p;
        var frac = FractionRegex().Match(text);
        if (frac.Success && double.TryParse(frac.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) &&
            double.TryParse(frac.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && b > 0)
            return Math.Round(a / b * 100, 4);
        return null;
    }

    /// <summary>
    /// The Drops 'custom' field holds the item link plus a condition note, e.g. "(During wave 15 and up)".
    /// Returns only the Desktop note text.
    /// </summary>
    internal static string ParseNote(string custom)
    {
        if (string.IsNullOrWhiteSpace(custom)) return "";
        var notes = NoteRegex().Matches(custom).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToList();
        if (notes.Count == 0) return "";
        var parts = new List<string>();
        foreach (var note in notes)
        {
            // A note can list per-platform variants separated by <br/>; keep the Desktop one (or the unmarked one).
            foreach (var segment in BrRegex().Split(note))
            {
                if (!IsOnDesktop(segment)) continue;
                var text = WikitextParser.CleanText(EicoRegex().Replace(segment, "")).Trim();
                text = text.Trim('(', ')', ' ').Trim();
                if (text.Length > 0) parts.Add(text);
            }
        }
        return string.Join("; ", parts.Distinct());
    }

    [GeneratedRegex(@"<span class=""eico([^""]*)""[^>]*>(?:<b></b>)?(?:<i></i>)?(?:<span>[^<]*</span>)?</span>")]
    private static partial Regex EicoRegex();

    [GeneratedRegex(@"data-sort-value=""([\d.]+)""")]
    private static partial Regex SortValueRegex();

    [GeneratedRegex(@"([\d.]+)\s*%")]
    private static partial Regex PercentRegex();

    [GeneratedRegex(@"([\d.]+)\s*/\s*([\d.]+)")]
    private static partial Regex FractionRegex();

    [GeneratedRegex(@"<div class=""note-text[^""]*"">(.*?)</div>|<span class=""note"">(.*?)</span>(?=</span>|$)", RegexOptions.Singleline)]
    private static partial Regex NoteRegex();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BrRegex();
}

public static partial class NpcsImporter
{
    public static async Task<List<Npc>> FetchAsync(WikiClient wiki, CancellationToken ct)
    {
        var rows = await wiki.CargoQueryAsync("NPCs", "nameraw,name,image,type,environment,life,defense,damage,money,npcid", ct: ct);
        return Parse(rows);
    }

    /// <summary>One <see cref="Npc"/> per name; variants (e.g. 36 kinds of Zombie) are merged.</summary>
    internal static List<Npc> Parse(IEnumerable<IReadOnlyDictionary<string, string>> rows)
    {
        var npcs = new List<Npc>();
        foreach (var group in rows
                     .Select(r => (Row: r, Name: WikitextParser.CleanText(r.GetValueOrDefault("nameraw"))))
                     .Where(x => x.Name.Length > 0)
                     .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
        {
            // The variant with the lowest positive id is usually the "main" one.
            var ordered = group
                .Select(x => (x.Row, Id: WikitextParser.ParseInt(x.Row.GetValueOrDefault("npcid"))))
                .OrderBy(x => x.Id is > 0 ? 0 : 1).ThenBy(x => x.Id ?? int.MaxValue)
                .Select(x => x.Row).ToList();
            string First(Func<IReadOnlyDictionary<string, string>, string?> get) =>
                ordered.Select(get).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

            var page = First(r => PageFromName(r.GetValueOrDefault("name")));
            npcs.Add(new Npc
            {
                Name = group.Key,
                NpcIds = ordered.Select(r => WikitextParser.ParseInt(r.GetValueOrDefault("npcid"))).OfType<int>().Distinct().Order().ToList(),
                Url = WikiConstants.PageUrl(page.Length > 0 ? page : group.Key),
                ImageFile = WikitextParser.ParseImageFile(First(r => r.GetValueOrDefault("image"))),
                Types = WikitextParser.SplitList(First(r => r.GetValueOrDefault("type"))),
                Environment = NullIfEmpty(WikitextParser.CleanText(First(r => r.GetValueOrDefault("environment")))),
                Life = NullIfEmpty(ClassicValue(First(r => r.GetValueOrDefault("life")))),
                Defense = NullIfEmpty(ClassicValue(First(r => r.GetValueOrDefault("defense")))),
                Damage = NullIfEmpty(ClassicValue(First(r => r.GetValueOrDefault("damage")))),
                Coins = WikitextParser.ParseCoins(First(r => r.GetValueOrDefault("money"))),
            });
        }
        return npcs.OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The Classic-mode number from the wiki's mode-switching markup ("m-normal" or "m-all").</summary>
    internal static string ClassicValue(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var m = ClassicRegex().Match(html);
        var text = WikitextParser.CleanText(m.Success ? m.Groups[1].Value : html);
        return text.Split('\n')[0].Trim();
    }

    /// <summary>
    /// Some mobs are missing from the NPCs table (ore slimes, The Twins…). Their image is usually
    /// "File:&lt;Name&gt;.gif" or ".png"; this looks those up and uses whichever exists.
    /// </summary>
    public static async Task GuessMissingImagesAsync(WikiClient wiki, IEnumerable<Npc> npcs, CancellationToken ct)
    {
        var missing = npcs.Where(n => n.ImageFile == null).ToList();
        if (missing.Count == 0) return;
        var candidates = missing.SelectMany(n => new[] { n.Name + ".gif", n.Name + ".png" }).ToList();
        var found = await wiki.ImageInfoAsync(candidates, ct);
        foreach (var n in missing)
            n.ImageFile = new[] { n.Name + ".gif", n.Name + ".png" }.FirstOrDefault(found.ContainsKey);
    }

    private static string? PageFromName(string? nameHtml)
    {
        var m = LinkRegex().Match(nameHtml ?? "");
        return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : null;
    }

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    [GeneratedRegex(@"class=""m-(?:normal|all)(?:\s[^""]*)?"">([^<]*)")]
    private static partial Regex ClassicRegex();

    [GeneratedRegex(@"\[\[([^|\]]+)")]
    private static partial Regex LinkRegex();
}

/// <summary>
/// Item pages state their best modifier with {{modifier|key}}; the key's English sentence lives in
/// Template:Modifier/l10n, e.g. ranged → "Its best modifier is '''Unreal'''."
/// </summary>
public static partial class ModifiersImporter
{
    public static async Task<RawModifiers> FetchAsync(WikiClient wiki, CancellationToken ct)
    {
        var sentences = ParseSentences(await wiki.WikitextAsync("Template:Modifier/l10n", ct) ?? "");
        var pages = await wiki.EmbeddedInAsync("Template:Modifier", 0, ct);
        var texts = await wiki.PageWikitextsAsync(pages, ct);
        var keysByPage = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (page, text) in texts)
        {
            var keys = ParseCalls(text);
            if (keys.Count > 0) keysByPage[page] = keys;
        }
        return new RawModifiers(sentences, keysByPage);
    }

    /// <summary>Reads the English block of Template:Modifier/l10n: key → sentence (wikitext).</summary>
    internal static Dictionary<string, string> ParseSentences(string l10n)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var start = l10n.IndexOf("{{l10n/register|modifier|en", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return result;
        var end = l10n.IndexOf("{{l10n/register", start + 10, StringComparison.OrdinalIgnoreCase);
        var block = end > 0 ? l10n[start..end] : l10n[start..];
        foreach (Match m in SentenceRegex().Matches(block))
            result[m.Groups[1].Value] = m.Groups[2].Value.Trim();
        return result;
    }

    /// <summary>The first positional argument of every {{modifier|…}} call on a page.</summary>
    internal static List<string> ParseCalls(string wikitext)
    {
        var keys = new List<string>();
        foreach (Match m in CallRegex().Matches(wikitext))
        {
            var key = m.Groups[1].Value.Split('|').Skip(1).Select(a => a.Trim())
                .FirstOrDefault(a => a.Length > 0 && !a.Contains('='));
            if (key != null) keys.Add(key);
        }
        return keys;
    }

    /// <summary>The key that names the best modifier: notes about name prefixes or old consoles are skipped.</summary>
    internal static string? MainKey(IEnumerable<string> keys) =>
        keys.FirstOrDefault(k => !k.StartsWith("legacy", StringComparison.OrdinalIgnoreCase) &&
                                 !k.Contains("prefixnote", StringComparison.OrdinalIgnoreCase));

    /// <summary>Turns a template key into the best modifier for an item, or null when the key is unknown.</summary>
    internal static BestModifier? Describe(string key, IReadOnlyDictionary<string, string> sentences, string itemName)
    {
        if (key.Equals("none", StringComparison.OrdinalIgnoreCase))
            return new BestModifier { CannotReforge = true, Text = "Cannot be reforged, so it cannot have modifiers." };
        if (!sentences.TryGetValue(key, out var sentence)) return null;

        var s = PluralRegex().Replace(sentence, m => m.Groups[2].Value); // singular wording
        s = s.Replace("{{BASEPAGENAME}}", itemName).Replace("$name$", itemName).Replace("$dps$", "DPS");
        // {{#rmatch:Name|/^The .+/|Name|the Name}} → "the Name" unless the name already starts with "The".
        s = RmatchRegex().Replace(s, m => m.Groups[1].Value.StartsWith("The ", StringComparison.Ordinal) ? m.Groups[2].Value : m.Groups[3].Value);
        s = PlaceholderRegex().Replace(s, "");
        // Names come from the first sentence; later sentences only discuss alternatives.
        var firstSentence = s.Split("'''. ", 2)[0] + "'''";
        var names = BoldRegex().Matches(firstSentence).Select(m => m.Groups[1].Value.Trim())
            .Where(n => n.Length > 0).Distinct().ToList();
        if (names.Count == 0) return null;
        return new BestModifier { Names = names, Text = WikitextParser.CleanText(s) };
    }

    [GeneratedRegex(@"\|\s*([\w-]+)\s*=\s*<esc>(.*?)</esc>", RegexOptions.Singleline)]
    private static partial Regex SentenceRegex();

    [GeneratedRegex(@"\{\{\s*[Mm]odifier\s*(\|[^{}]*)?\}\}")]
    private static partial Regex CallRegex();

    [GeneratedRegex(@"\{\{#if:\s*\$plural\$\s*\|([^{}|]*)\|([^{}|]*)\}\}")]
    private static partial Regex PluralRegex();

    [GeneratedRegex(@"\{\{#rmatch:([^|{}]*)\|[^|{}]*\|([^|{}]*)\|([^|{}]*)\}\}")]
    private static partial Regex RmatchRegex();

    [GeneratedRegex(@"\$[\w-]+\$")]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex(@"'''([^']+)'''")]
    private static partial Regex BoldRegex();
}
