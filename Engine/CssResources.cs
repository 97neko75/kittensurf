using System.Text.RegularExpressions;

namespace Kit;

public static class CssResources
{
    static readonly Regex Url = new("""url\(\s*(?:"([^"]*)"|'([^']*)'|([^\s)'"]+))\s*\)""",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    // Match the leading import rules before ordinary style rules.
    internal static readonly Regex Import = new("""\G\s*(?:/\*.*?\*/\s*)*@import\s+(?:url\(\s*(?:"([^"]*)"|'([^']*)'|([^\s)'"]+))\s*\)|"([^"]*)"|'([^']*)')\s*([^;{}]*) ;""".Replace(") ;", ");"),
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.IgnorePatternWhitespace, TimeSpan.FromMilliseconds(100));
    public static string? ImageUrl(string value)
    {
        var match = Url.Match(value);
        if (!match.Success) return null;
        return match.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value;
    }
    public static IEnumerable<string> Urls(string value) =>
        Url.Matches(value).Select(m => m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value);
    public static string Resolve(string css, Uri basis) => Url.Replace(css, m =>
    {
        string raw = m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value;
        if (raw.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(basis, raw, out var url))
            return m.Value;
        return "url(\"" + url.AbsoluteUri.Replace("\"", "%22") + "\")";
    });
}
