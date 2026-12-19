using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace TerrariaItems.Sync.Wiki;

/// <summary>Helpers that turn wiki markup (wikitext and the HTML Cargo returns) into plain values.</summary>
public static partial class WikitextParser
{
    /// <summary>Templates whose first positional argument is the visible text.</summary>
    private static readonly HashSet<string> FirstArgTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        "item", "i", "il", "eil", "ilm", "iw", "l", "tr", "gametext", "nowrap", "small", "buffname", "npc",
        "eicons", "item link", "itemlink", "b", "bl", "tooltip", "eic", "ilt", "itemlist", "coin", "coins", "cl", "ml",
    };

    /// <summary>Converts wikitext or HTML into readable plain text. Line breaks are preserved as '\n'.</summary>
    public static string CleanText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        var s = input;

        s = RefRegex().Replace(s, "");
        s = CommentRegex().Replace(s, "");
        s = BrRegex().Replace(s, "\n");
        s = ReplaceTemplates(s);
        s = LinkRegex().Replace(s, m => m.Groups[2].Success ? m.Groups[2].Value : StripNamespace(m.Groups[1].Value));
        s = ExternalLinkRegex().Replace(s, m => m.Groups[1].Value);
        s = TagRegex().Replace(s, "");
        s = s.Replace("'''", "").Replace("''", "");
        s = WebUtility.HtmlDecode(s);
        s = s.Replace(' ', ' ');
        s = MultiSpaceRegex().Replace(s, " ");
        s = string.Join("\n", s.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        return s.Trim();
    }

    /// <summary>Splits a history 'changes' block ("** a\n** b") into individual notes.</summary>
    public static List<string> SplitNotes(string? changes)
    {
        if (string.IsNullOrWhiteSpace(changes)) return [];
        var lines = changes.Replace("\r", "").Split('\n');
        var notes = new List<string>();
        foreach (var raw in lines)
        {
            var line = raw.TrimStart();
            var bullet = line.StartsWith('*');
            line = line.TrimStart('*', ':', '#').Trim();
            var text = CleanText(line);
            if (text.Length == 0) continue;
            if (!bullet && notes.Count > 0)
                notes[^1] += " " + text; // continuation line
            else
                notes.Add(text);
        }
        return notes;
    }

    /// <summary>Parses the Recipes 'ings' field: "¦Diamond¦8^¦Platinum Bar¦7".</summary>
    public static List<(string Name, int Qty)> ParseIngredients(string? ings)
    {
        var result = new List<(string, int)>();
        if (string.IsNullOrWhiteSpace(ings)) return result;
        foreach (var part in ings.Split('^', StringSplitOptions.RemoveEmptyEntries))
        {
            var bits = part.Split('¦', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (bits.Length == 0) continue;
            var name = CleanText(bits[0]);
            if (name.Length == 0) continue;
            var qty = bits.Length > 1 ? ParseInt(bits[1]) ?? 1 : 1;
            result.Add((name, qty));
        }
        return result;
    }

    /// <summary>Splits a station field ("Work Bench and Ecto Mist") into station names.</summary>
    public static List<string> ParseStations(string? station)
    {
        if (string.IsNullOrWhiteSpace(station)) return ["By Hand"];
        return CleanText(station)
            .Split([" and ", "^"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
    }

    /// <summary>Parses a coin value. Cargo stores it as HTML with data-sort-value in copper coins.</summary>
    public static long? ParseCoins(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var m = SortValueRegex().Match(value);
        if (m.Success && long.TryParse(m.Groups[1].Value, out var copper)) return copper;
        var digits = CleanText(value).Replace(",", "");
        return long.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var plain) ? plain : null;
    }

    /// <summary>Returns the first integer in the text (allows a leading minus sign).</summary>
    public static int? ParseInt(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var m = IntRegex().Match(CleanText(value));
        return m.Success && int.TryParse(m.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    public static bool ParseBool(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value.Trim().ToLowerInvariant();
        return v is not ("0" or "no" or "false" or "n");
    }

    /// <summary>Splits a Cargo list field ("a^b^c"), cleaning each value.</summary>
    public static List<string> SplitList(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split('^')
                .Select(v => CleanText(v.Split("|+")[0]))
                .Where(v => v.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

    /// <summary>Extracts a file name from an image field ("[[File:Diamond Staff.png|...]]").</summary>
    public static string? ParseImageFile(string? image)
    {
        if (string.IsNullOrWhiteSpace(image)) return null;
        var m = FileRegex().Match(WebUtility.HtmlDecode(image));
        if (m.Success) return m.Groups[1].Value.Trim();
        var plain = WebUtility.HtmlDecode(image).Trim();
        return plain.Contains('.') && !plain.Contains('[') && !plain.Contains('<') ? plain : null;
    }

    private static string StripNamespace(string target)
    {
        var t = target.Split('#')[0].Trim();
        return t.Length == 0 ? target.TrimStart('#') : t;
    }

    /// <summary>Replaces {{templates}} from the innermost outwards.</summary>
    private static string ReplaceTemplates(string s)
    {
        for (var guard = 0; guard < 20 && s.Contains("{{"); guard++)
        {
            var replaced = InnerTemplateRegex().Replace(s, m =>
            {
                var parts = SplitTemplateArgs(m.Groups[1].Value);
                var name = parts[0].Trim();
                if (name.StartsWith('#')) return ""; // parser functions
                var positional = parts.Skip(1).Where(p => !p.Contains('=')).Select(p => p.Trim()).ToList();
                var lower = name.ToLowerInvariant();
                if (FirstArgTemplates.Contains(lower))
                {
                    // {{item|Target|Display}} shows Display when given.
                    if (lower is "item" or "i" or "il" or "eil" or "l" && positional.Count > 1 && positional[1].Length > 0)
                        return positional[1];
                    return positional.FirstOrDefault() ?? "";
                }
                if (lower is "v" or "version") return positional.LastOrDefault() ?? "";
                if (lower is "inline" or "small") return positional.FirstOrDefault() ?? "";
                return "";
            });
            if (replaced == s) break;
            s = replaced;
        }
        return s;
    }

    private static List<string> SplitTemplateArgs(string inner)
    {
        // Split on '|' but not inside [[links]].
        var parts = new List<string>();
        var sb = new StringBuilder();
        var depth = 0;
        for (var i = 0; i < inner.Length; i++)
        {
            if (i + 1 < inner.Length && inner[i] == '[' && inner[i + 1] == '[') { depth++; sb.Append("[["); i++; continue; }
            if (i + 1 < inner.Length && inner[i] == ']' && inner[i + 1] == ']') { depth--; sb.Append("]]"); i++; continue; }
            if (inner[i] == '|' && depth <= 0) { parts.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(inner[i]);
        }
        parts.Add(sb.ToString());
        return parts;
    }

    [GeneratedRegex(@"<ref[^>]*/>|<ref[^>]*>.*?</ref>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex RefRegex();

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex CommentRegex();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BrRegex();

    [GeneratedRegex(@"\{\{([^{}]*)\}\}")]
    private static partial Regex InnerTemplateRegex();

    [GeneratedRegex(@"\[\[(?:[Ff]ile|[Ii]mage|[Cc]ategory):[^\]]*\]\]|\[\[([^\]|]+)(?:\|([^\]]*))?\]\]")]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"\[https?://\S+\s+([^\]]+)\]")]
    private static partial Regex ExternalLinkRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"data-sort-value=""(-?\d+)""")]
    private static partial Regex SortValueRegex();

    [GeneratedRegex(@"-?\d+")]
    private static partial Regex IntRegex();

    [GeneratedRegex(@"\[\[(?:File|Image):([^|\]]+)", RegexOptions.IgnoreCase)]
    private static partial Regex FileRegex();
}
