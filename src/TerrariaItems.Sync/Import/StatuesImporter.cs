using System.Text.RegularExpressions;
using TerrariaItems.Sync.Wiki;

namespace TerrariaItems.Sync.Import;

/// <summary>
/// Statues that do nothing when wired: the "Decorative statues" and "Text statues" sections of the wiki's
/// Statues page, as item names ("Anvil Statue", "'A' Statue"). Functional statues (enemy, critter and other
/// statues that spawn or drop something) are listed in other sections and are not returned.
/// </summary>
public static partial class StatuesImporter
{
    public const string Page = "Statues";
    private static readonly string[] DecorativeSections = ["Decorative statues", "Text statues"];

    public static async Task<List<string>> FetchAsync(WikiClient wiki, CancellationToken ct)
    {
        var wikitext = await wiki.WikitextAsync(Page, ct);
        return wikitext == null ? [] : Parse(wikitext);
    }

    public static List<string> Parse(string wikitext)
    {
        var names = new List<string>();
        foreach (var (heading, body) in Sections(wikitext))
        {
            if (!DecorativeSections.Any(s => heading.Equals(s, StringComparison.OrdinalIgnoreCase))) continue;
            foreach (Match m in StatueEntry().Matches(body))
            {
                var name = m.Groups[1].Value.Trim();
                if (name.Length == 0 || name.Equals("anchors off", StringComparison.OrdinalIgnoreCase)) continue;
                names.Add(name + " Statue");
            }
        }
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Level-2 sections: ("Decorative statues", text up to the next "== … ==").</summary>
    private static IEnumerable<(string Heading, string Body)> Sections(string wikitext)
    {
        var matches = Heading2().Matches(wikitext);
        for (var i = 0; i < matches.Count; i++)
        {
            var start = matches[i].Index + matches[i].Length;
            var end = i + 1 < matches.Count ? matches[i + 1].Index : wikitext.Length;
            yield return (matches[i].Groups[1].Value.Trim(), wikitext[start..end]);
        }
    }

    [GeneratedRegex(@"^==\s*([^=].*?)\s*==\s*$", RegexOptions.Multiline)]
    private static partial Regex Heading2();

    /// <summary>{{:Statues/statue|Anvil}} or {{:Statues/statue|Lihzahrd Guardian|Lihzahrd Guardian&lt;br/&gt;Statue}}.</summary>
    [GeneratedRegex(@"\{\{\s*:\s*Statues/statue\s*\|\s*([^|}]+)")]
    private static partial Regex StatueEntry();
}
