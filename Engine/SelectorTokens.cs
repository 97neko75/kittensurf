namespace Kit;

public partial class Css
{
    // Read a compound selector without splitting escaped identifiers or nested arguments.
    static List<string> Tokens(string text)
    {
        List<string> result = [];
        int i = 0;
        bool EscapeAt()
        {
            if (i >= text.Length || text[i] != '\\')
                return false;
            i++;
            int count = 0;
            while (i < text.Length && count < 6 && Uri.IsHexDigit(text[i]))
            {
                i++;
                count++;
            }
            if (count == 0 && i < text.Length)
                i++;
            else if (count > 0 && i < text.Length && char.IsWhiteSpace(text[i]))
                i++;
            return true;
        }
        while (i < text.Length)
        {
            int start = i;
            char prefix = text[i];
            if (prefix == '[' || prefix == ':')
            {
                char close = prefix == '[' ? ']' : ')';
                if (prefix == ':')
                {
                    i++;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '-'))
                        i++;
                    if (i == start + 1)
                        return [];
                    if (i == text.Length || text[i] != '(')
                    {
                        result.Add(text[start..i].ToLowerInvariant());
                        continue;
                    }
                }
                i++;
                int depth = 1;
                char quote = '\0';
                while (i < text.Length && depth > 0)
                {
                    if (EscapeAt())
                        continue;
                    char c = text[i++];
                    if (quote != 0)
                    {
                        if (c == quote)
                            quote = '\0';
                        continue;
                    }
                    if (c is '\'' or '"')
                    {
                        quote = c;
                        continue;
                    }
                    if (c == close)
                        depth--;
                    else if (c == (prefix == '[' ? '[' : '('))
                        depth++;
                }
                if (depth != 0)
                    return [];
                result.Add(text[start..i]);
                continue;
            }
            if (prefix == '*')
            {
                result.Add("*");
                i++;
                continue;
            }
            if (prefix is '.' or '#')
                i++;
            int begin = i;
            while (i < text.Length)
            {
                if (EscapeAt())
                    continue;
                char c = text[i];
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c >= 128)
                    i++;
                else
                    break;
            }
            if (i == begin)
                return [];
            result.Add(text[start..i]);
        }
        return result;
    }
}
