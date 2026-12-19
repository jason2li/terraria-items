using System.Text.RegularExpressions;

namespace TerrariaItems.Sync.Import;

/// <summary>Parsing and ordering of Desktop version numbers ("1.4.4.9").</summary>
public static partial class VersionUtil
{
    /// <summary>
    /// Converts a History 'patch' value to a Desktop version id.
    /// "Desktop 1.2.3" → "1.2.3", "Desktop-Release" → "1.0". Returns null for other platforms or malformed values.
    /// </summary>
    public static string? FromPatch(string? patch)
    {
        if (string.IsNullOrWhiteSpace(patch)) return null;
        var p = patch.Trim();
        if (p.Equals("Desktop-Release", StringComparison.OrdinalIgnoreCase)) return "1.0";
        var m = DesktopPatchRegex().Match(p);
        return m.Success ? Normalize(m.Groups[1].Value) : null;
    }

    /// <summary>Returns true when the text is a plain version number like 1.4.4.9.</summary>
    public static bool IsVersion(string? s) => s != null && VersionRegex().IsMatch(s);

    public static string Normalize(string v) => v.Trim();

    /// <summary>The major update line: 1.4.x versions group by three parts (1.4.4), older ones by two (1.2).</summary>
    public static string Line(string version)
    {
        var parts = version.Split('.');
        if (parts.Length >= 3 && parts[0] == "1" && parts[1] == "4") return string.Join('.', parts.Take(3));
        return string.Join('.', parts.Take(Math.Min(2, parts.Length)));
    }

    /// <summary>Numeric comparison of dotted versions; "1.4" sorts before "1.4.0.1".</summary>
    public static int Compare(string? a, string? b)
    {
        if (a == b) return 0;
        if (a == null) return -1;
        if (b == null) return 1;
        var pa = a.Split('.');
        var pb = b.Split('.');
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            if (i >= pa.Length) return -1;
            if (i >= pb.Length) return 1;
            var na = int.TryParse(pa[i], out var x) ? x : 0;
            var nb = int.TryParse(pb[i], out var y) ? y : 0;
            if (na != nb) return na.CompareTo(nb);
        }
        return 0;
    }

    public static readonly IComparer<string> Comparer = Comparer<string>.Create(Compare);

    [GeneratedRegex(@"^Desktop\s+(\d+(?:\.\d+)+)$", RegexOptions.IgnoreCase)]
    private static partial Regex DesktopPatchRegex();

    [GeneratedRegex(@"^\d+(?:\.\d+)+$")]
    private static partial Regex VersionRegex();
}
