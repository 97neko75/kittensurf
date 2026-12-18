using System.Text;
namespace Kit;

public static partial class Html
{
    static class Names
    {
        public static readonly Dictionary<string, string> Map = new(StringComparer.Ordinal);
        static Names()
        {
            using var reader = new StreamReader(typeof(Html).Assembly.GetManifestResourceStream("Named.txt")!);
            while (reader.ReadLine() is string line)
            {
                var row = line.Split(' ');
                Map.Add(row[0], string.Concat(row.Skip(1).Select(s => char.ConvertFromUtf32(int.Parse(s)))));
            }
        }
    }
    const string Controls = "€\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008dŽ\u008f\u0090‘’“”•–—˜™š›œ\u009džŸ";
    static string DecodeReferences(string text, bool attribute = false)
    {
        if (!text.Contains('&'))
            return text;
        var output = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length;)
        {
            char ch = text[i++];
            if (ch != '&' || i == text.Length)
            {
                output.Append(ch);
                continue;
            }
            int end = i;
            if (text[i] == '#')
            {
                end++;
                bool hex = end < text.Length && text[end] is 'X' or 'x';
                if (hex)
                    end++;
                int first = end, code = 0;
                while (end < text.Length && (hex ? char.IsAsciiHexDigit(text[end]) : char.IsAsciiDigit(text[end])))
                {
                    char c = text[end++];
                    int digit = char.IsAsciiDigit(c) ? c - '0' : char.ToLowerInvariant(c) - 'a' + 10;
                    code = Math.Min(0x110000, code * (hex ? 16 : 10) + digit);
                }
                if (first == end)
                {
                    output.Append('&');
                    continue;
                }
                i = end < text.Length && text[end] == ';' ? end + 1 : end;
                if (code is >= 128 and < 160)
                    code = Controls[code - 128];
                output.Append(code == 0 || !Rune.IsValid(code) ? "�" : char.ConvertFromUtf32(code));
                continue;
            }
            while (end < text.Length && end - i < 32 && char.IsAsciiLetterOrDigit(text[end]))
                end++;
            if (end < text.Length && text[end] == ';')
                end++;
            var map = Names.Map.GetAlternateLookup<ReadOnlySpan<char>>();
            bool found = false;
            while (end > i)
            {
                if (map.TryGetValue(text.AsSpan(i, end - i), out var decoded))
                {
                    if (attribute && text[end - 1] != ';' && end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '='))
                        break;
                    output.Append(decoded);
                    i = end;
                    found = true;
                    break;
                }
                end--;
            }
            if (!found)
                output.Append('&');
        }
        return output.ToString();
    }
}
