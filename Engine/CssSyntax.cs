using System.Globalization;
using System.Text.RegularExpressions;
namespace Kit;

// Delimiters in strings, functions and attribute selectors belong to their values.
static class CssSyntax
{
    public static string? Substitute(Style style, string value)
    {
        HashSet<string> active = [];
        int budget = 128;
        string? Expand(string text, int level)
        {
            if (level > 16 || --budget < 0 || text.Length > 4096)
                return null;
            int cursor = 0;
            while (true)
            {
                int start = text.IndexOf("var(", cursor, StringComparison.Ordinal);
                if (start < 0)
                    return text;
                int end = start + 4, depth = 1, comma = -1;
                for (; end < text.Length; end++)
                {
                    if (text[end] == '(')
                        depth++;
                    if (text[end] == ')' && --depth == 0)
                        break;
                    if (text[end] == ',' && depth == 1 && comma < 0)
                        comma = end;
                }
                if (depth != 0)
                    return null;
                string key = text[(start + 4)..(comma < 0 ? end : comma)].Trim();
                if (!key.StartsWith("--") || !active.Add(key))
                    return null;
                string raw = style.Variable(key, "");
                string? result = raw == "" ? null : Expand(raw, level + 1);
                active.Remove(key);
                if (result == null && comma >= 0)
                    result = Expand(text[(comma + 1)..end].Trim(), level + 1);
                if (result == null || text.Length + result.Length - (end - start + 1) > 4096)
                    return null;
                text = text[..start] + result + text[(end + 1)..];
                cursor = start + result.Length;
            }
        }
        return Expand(value, 0);
    }
    public static IEnumerable<string> Split(string text, char separator)
    {
        int start = 0, depth = 0;
        char quote = '\0';
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\\')
            {
                i++;
                continue;
            }
            if (quote != 0)
            {
                if (quote == ch)
                    quote = '\0';
                continue;
            }
            if (ch is '"' or '\'')
            {
                quote = ch;
                continue;
            }
            if (ch is '(' or '[')
                depth++;
            if (ch is ')' or ']')
                depth = Math.Max(0, depth - 1);
            if (depth == 0 && (ch == separator || separator == ' ' && char.IsWhiteSpace(ch)))
            {
                if (i > start)
                    yield return text[start..i];
                start = i + 1;
            }
        }
        if (start < text.Length)
            yield return text[start..];
    }
    // Read top-level statements and blocks without splitting quoted or nested values.
    public static IEnumerable<(string name, string? body)> Rules(string text)
    {
        int start = 0, open = 0, braces = 0, parentheses = 0, brackets = 0;
        char quote = '\0';
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\') { i++; continue; }
            if (quote != 0) { if (c == quote) quote = '\0'; continue; }
            if (c is '\'' or '"') { quote = c; continue; }
            if (c == '(') parentheses++;
            else if (c == ')' && parentheses > 0) parentheses--;
            else if (c == '[') brackets++;
            else if (c == ']' && brackets > 0) brackets--;
            if (parentheses != 0 || brackets != 0) continue;
            if (c == ';' && braces == 0)
            {
                yield return (text[start..i].Trim(), null);
                start = i + 1;
            }
            else if (c == '{')
            {
                if (braces++ == 0) open = i;
            }
            else if (c == '}' && braces > 0 && --braces == 0)
            {
                yield return (text[start..open].Trim(), text[(open + 1)..i]);
                start = i + 1;
            }
        }
    }
    public static IEnumerable<(string name, string body)> Blocks(string text, System.Text.StringBuilder? declarations = null)
    {
        int start = 0, depth = 0, open = 0, parens = 0;
        char quote = '\0';
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\\')
            {
                i++;
                continue;
            }
            if (quote != 0)
            {
                if (quote == c)
                    quote = '\0';
                continue;
            }
            if (c is '"' or '\'')
            {
                quote = c;
                continue;
            }
            if (c == '(')
                parens++;
            if (c == ')' && parens > 0)
                parens--;
            if (parens != 0)
                continue;
            if (c == ';' && depth == 0)
            {
                declarations?.Append(text, start, i + 1 - start);
                start = i + 1;
            }
            if (c == '{' && depth++ == 0)
                open = i;
            if (c == '}' && depth > 0 && --depth == 0)
            {
                yield return (text[start..open].Trim(), text[(open + 1)..i]);
                start = i + 1;
            }
        }
        if (depth == 0)
            declarations?.Append(text, start, text.Length - start);
    }

    // Evaluate lengths without invoking a script engine. Limit nesting and token count.
    sealed class Expression(string text, float basis, float em)
    {
        int i;
        void Space()
        {
            while (i < text.Length && char.IsWhiteSpace(text[i]))
                i++;
        }
        bool Eat(char c)
        {
            Space();
            if (i >= text.Length || text[i] != c)
                return false;
            i++;
            return true;
        }
        float Sum(int depth)
        {
            float x = Product(depth);
            while (true)
            {
                if (Eat('+'))
                    x += Product(depth);
                else if (Eat('-'))
                    x -= Product(depth);
                else
                    return x;
            }
        }
        float Product(int depth)
        {
            float x = Value(depth);
            while (true)
            {
                if (Eat('*'))
                    x *= Value(depth);
                else if (Eat('/'))
                    x /= Value(depth);
                else
                    return x;
            }
        }
        float Value(int d)
        {
            if (d > 12)
                throw new FormatException();
            float sign = Eat('-') ? -1 : 1;
            Space();
            int start = i;
            while (i < text.Length && char.IsAsciiLetter(text[i]))
                i++;
            var name = text[start..i];
            if (Eat('('))
            {
                float first = Sum(d + 1);
                if (name == "clamp")
                {
                    if (!Eat(','))
                        throw new FormatException();
                    var preferred = Sum(d + 1);
                    if (!Eat(','))
                        throw new FormatException();
                    first = Math.Max(first, Math.Min(preferred, Sum(d + 1)));
                }
                else if (name is "min" or "max")
                {
                    while (Eat(','))
                    {
                        var v = Sum(d + 1);
                        first = name == "min" ? Math.Min(first, v) : Math.Max(first, v);
                    }
                }
                else if (name is not ("" or "calc"))
                    throw new FormatException();
                if (!Eat(')'))
                    throw new FormatException();
                return first * sign;
            }
            while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '.' or '%'))
                i++;
            return sign * Style.Scalar(text[start..i], basis, em, float.NaN);
        }
        public float Read()
        {
            var result = Sum(0);
            Space();
            return i == text.Length ? result : float.NaN;
        }
    }
    public static float Evaluate(string text, float basis, float em, float fallback)
    {
        if (text.Length > 512)
            return fallback;
        try
        {
            var value = new Expression(text, basis, em).Read();
            return float.IsFinite(value) ? value : fallback;
        }
        catch (FormatException) { return fallback; }
    }
}
