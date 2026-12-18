namespace Kit;

public partial class Css
{
    // Keep empty branches so an invalid selector list cannot become valid by splitting it.
    static string[] SelectorList(string text)
    {
        List<string> result = [];
        int start = 0, depth = 0;
        char quote = '\0';
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\') { i++; continue; }
            if (quote != 0) { if (c == quote) quote = '\0'; continue; }
            if (c is '"' or '\'') { quote = c; continue; }
            if (c is '(' or '[') depth++;
            else if (c is ')' or ']') { if (--depth < 0) return []; }
            else if (c == ',' && depth == 0) { result.Add(text[start..i].Trim()); start = i + 1; }
        }
        if (depth != 0 || quote != 0) return [];
        result.Add(text[start..].Trim());
        return result.ToArray();
    }
    static bool Identifier(string text)
    {
        int i = 0;
        bool Escape()
        {
            if (i >= text.Length || text[i] != '\\') return false;
            if (++i >= text.Length || text[i] is '\r' or '\n' or '\f') return false;
            int hex = 0;
            while (i < text.Length && hex < 6 && Uri.IsHexDigit(text[i])) { i++; hex++; }
            if (hex == 0) i++;
            else if (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            return true;
        }
        bool Start() => i < text.Length && (char.IsAsciiLetter(text[i]) || text[i] == '_' || text[i] >= 128);
        if (text.StartsWith("--", StringComparison.Ordinal)) i = 2;
        else
        {
            if (i < text.Length && text[i] == '-') i++;
            if (!Start() && !Escape()) return false;
            if (Start()) i++;
        }
        while (i < text.Length)
        {
            if (Escape()) continue;
            char c = text[i++];
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' || c >= 128)) return false;
        }
        return true;
    }

    internal static bool ValidPropertyName(string name) =>
        name.Length is > 0 and <= 128 && !(name == "--") && Identifier(name);

    static bool AttributeSelector(string token, out string name, out string op, out string value, out string flag)
    {
        name = op = value = flag = "";
        if (token.Length < 3 || token[0] != '[' || token[^1] != ']') return false;
        string body = token[1..^1].Trim();
        int i = 0;
        void Escape()
        {
            i++;
            int count = 0;
            while (i < body.Length && count < 6 && Uri.IsHexDigit(body[i])) { i++; count++; }
            if (count == 0 && i < body.Length) i++;
            else if (count > 0 && i < body.Length && char.IsWhiteSpace(body[i])) i++;
        }
        if (body.StartsWith("*|", StringComparison.Ordinal)) i = 2;
        else if (body.StartsWith('|')) i = 1;
        int start = i;
        while (i < body.Length)
        {
            if (body[i] == '\\') { Escape(); continue; }
            if (char.IsWhiteSpace(body[i]) || body[i] is '=' or '~' or '|' or '^' or '$' or '*') break;
            i++;
        }
        string raw = body[start..i];
        if (!Identifier(raw)) return false;
        name = UnescapeCss(raw);
        while (i < body.Length && char.IsWhiteSpace(body[i])) i++;
        if (i == body.Length) return true;
        if (body[i] == '=') { op = "="; i++; }
        else if ("~|^$*".Contains(body[i]) && i + 1 < body.Length && body[i + 1] == '=')
        { op = body.Substring(i, 2); i += 2; }
        else return false;
        while (i < body.Length && char.IsWhiteSpace(body[i])) i++;
        if (i == body.Length) return false;
        if (body[i] is '"' or '\'')
        {
            char quote = body[i++];
            start = i;
            while (i < body.Length && body[i] != quote)
            {
                if (body[i] == '\\') Escape();
                else if (body[i] is '\r' or '\n' or '\f') return false;
                else i++;
            }
            if (i >= body.Length) return false;
            value = UnescapeCss(body[start..i++]);
        }
        else
        {
            start = i;
            while (i < body.Length && !char.IsWhiteSpace(body[i]))
            {
                if (body[i] == '\\') Escape();
                else i++;
            }
            var rawValue = body[start..i];
            if (!Identifier(rawValue)) return false;
            value = UnescapeCss(rawValue);
        }
        while (i < body.Length && char.IsWhiteSpace(body[i])) i++;
        if (i < body.Length)
        {
            flag = body[i..].Trim().ToLowerInvariant();
            if (flag is not ("i" or "s")) return false;
        }
        return true;
    }
    static readonly HashSet<string> SimplePseudos = new(StringComparer.OrdinalIgnoreCase)
    {
        ":scope", ":first-child", ":last-child", ":only-child", ":first-of-type", ":last-of-type",
        ":only-of-type", ":target", ":hover", ":focus", ":focus-within", ":root", ":checked",
        ":disabled", ":enabled", ":empty", ":required", ":optional", ":valid", ":invalid",
        ":placeholder-shown", ":any-link", ":link", ":visited", ":read-only", ":read-write", ":default",
        ":indeterminate", ":defined"
    };
    public static bool IsValidSelector(string selector) => ValidList(selector, 0, false, false);
    static bool ValidList(string selector, int depth, bool relative, bool inHas)
    {
        if (depth > 12 || selector.Length is 0 or > 512) return false;
        var list = SelectorList(selector);
        return list.Length > 0 && list.All(s => ValidComplex(s, depth, relative, inHas));
    }
    static bool ValidComplex(string selector, int depth, bool relative, bool inHas)
    {
        var parts = Parts(selector);
        if (parts.Length is 0 or > 32) return false;
        bool needCompound = true;
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            if (part is ">" or "+" or "~")
            {
                if (needCompound && !(relative && i == 0)) return false;
                needCompound = true;
                continue;
            }
            string compound = part.StartsWith("*|", StringComparison.Ordinal) ? part[2..] : part;
            var tokens = Tokens(compound);
            if (tokens.Count == 0) return false;
            for (int j = 0; j < tokens.Count; j++)
            {
                string token = tokens[j];
                if (token[0] == ':')
                {
                    int open = token.IndexOf('(');
                    string name = (open < 0 ? token : token[..open]).ToLowerInvariant();
                    if (open < 0) { if (!SimplePseudos.Contains(name)) return false; continue; }
                    string arg = token[(open + 1)..^1];
                    if (name is ":is" or ":where")
                    {
                        // Invalid branches are discarded by these two functions.
                        if (depth >= 12) return false;
                        continue;
                    }
                    if (name == ":not" && ValidList(arg, depth + 1, false, inHas)) continue;
                    if (name == ":has" && !inHas && ValidList(arg, depth + 1, true, true)) continue;
                    if (name is ":nth-child" or ":nth-last-child" or ":nth-of-type" or ":nth-last-of-type")
                    {
                        var (nthFormula, nthFilter) = NthParts(arg);
                        string formula = nthFormula.Trim();
                        if (!System.Text.RegularExpressions.Regex.IsMatch(formula, @"^(?:odd|even|[+-]?\d+|[+-]?\d*n(?:\s*[+-]\s*\d+)?)$",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.NonBacktracking)) return false;
                        if (nthFilter != null && (name.EndsWith("of-type") || !ValidList(nthFilter, depth + 1, false, inHas))) return false;
                        continue;
                    }
                    if (name == ":lang" && arg.Trim().Length > 0 || name == ":dir" && arg.Trim().ToLowerInvariant() is "ltr" or "rtl") continue;
                    return false;
                }
                if (token[0] == '[') { if (!AttributeSelector(token, out _, out _, out _, out _)) return false; continue; }
                if (token[0] is '#' or '.') { if (!Identifier(token[1..])) return false; continue; }
                if (j != 0 || token != "*" && !Identifier(token)) return false;
            }
            needCompound = false;
        }
        return !needCompound;
    }
}
