using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;
namespace Kit;

public partial class Css
{
    bool generated;
    static readonly Regex PseudoEnd = new(@"::?(before|after)$", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    static readonly Regex Pieces = new("""'(?:\\.|[^'\\])*'|"(?:\\.|[^"\\])*"|attr\(\s*([\w-]+)\s*\)|\s+""", RegexOptions.NonBacktracking);
    static readonly Regex Escape = new(@"\\([0-9a-fA-F]{1,6}\s?|.)", RegexOptions.NonBacktracking);
    internal (Style style, string text)? Content(Node node, Style parent, string pseudo)
    {
        if (!generated)
            return null;
        var style = Compute(node, parent, pseudo);
        var source = style.Get("content");
        if (style.Get("display") == "none" || style.Get("visibility") == "hidden" || source.Length is 0 or > 4096)
            return null;
        var output = new StringBuilder();
        int offset = 0;
        foreach (Match m in Pieces.Matches(source))
        {
            if (m.Index != offset)
                return null;
            offset += m.Length;
            if (m.Groups[1].Success)
                output.Append(node[m.Groups[1].Value]);
            else if (!char.IsWhiteSpace(m.Value[0]))
                output.Append(Escape.Replace(m.Value[1..^1], e =>
                {
                    var token = e.Groups[1].Value;
                    if (!int.TryParse(token.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                        return token;
                    return Rune.IsValid(code) && code != 0 ? char.ConvertFromUtf32(code) : "�";
                }));
            if (output.Length > 16384)
                return null;
        }
        return offset == source.Length ? (style, output.ToString()) : null;
    }
}
