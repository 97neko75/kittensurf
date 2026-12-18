using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
namespace Kit;

public sealed partial class Script
{
    static double Numeric(object value) => Get(value) switch
    {
        double d => d,
        bool b => b ? 1 : 0,
        Missing m when m == Null => 0,
        string s when string.IsNullOrWhiteSpace(s) => 0,
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) => n,
        string s when s.Trim().StartsWith("0x", StringComparison.OrdinalIgnoreCase) => Integer(s, 16),
        _ => double.NaN
    };
    static int Int32(object value) => unchecked((int)(long)(Math.Truncate(Numeric(value)) % 4294967296d));
    static double Integer(string input, int radix)
    {
        var s = input.TrimStart();
        bool negative = s.StartsWith('-');
        if (negative || s.StartsWith('+'))
            s = s[1..];
        if (radix is 0 or 16 && s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            radix = 16;
            s = s[2..];
        }
        if (radix == 0)
            radix = 10;
        if (radix is < 2 or > 36)
            return double.NaN;
        double n = 0;
        int count = 0;
        foreach (char ch in s)
        {
            int digit = char.IsAsciiDigit(ch) ? ch - '0' : char.IsAsciiLetter(ch) ? char.ToLowerInvariant(ch) - 'a' + 10 : 36;
            if (digit >= radix)
                break;
            n = n * radix + digit;
            count++;
        }
        return count == 0 ? double.NaN : negative ? -n : n;
    }
    static double Literal(string input)
    {
        var s = input.Replace("_", "");
        return s.Length > 2 && s[0] == '0' && "xXbBoO".Contains(s[1]) ? Integer(s[2..], char.ToLowerInvariant(s[1]) switch
        {
            'x' => 16,
            'b' => 2,
            _ => 8
        }) : double.Parse(s, CultureInfo.InvariantCulture);
    }
    static bool Equal(object a, object b, bool loose)
    {
        if (a is double x && b is double y)
            return x == y;
        if (ReferenceEquals(a, b))
            return true;
        if (a is string text && b is string other)
            return text == other;
        if (a is bool p && b is bool q)
            return p == q;
        if (!loose)
            return false;
        if (a is Missing || b is Missing)
            return a is Missing && b is Missing;
        return Numeric(a) == Numeric(b);
    }
    static string Radix(double n, int radix)
    {
        if (radix is < 2 or > 36)
            throw new InvalidDataException("进制超限");
        if (radix == 10 || !double.IsFinite(n))
            return Text(n);
        const string digits = "0123456789abcdefghijklmnopqrstuvwxyz";
        double x = Math.Truncate(Math.Abs(n));
        string result = "";
        do
        {
            result = digits[(int)(x % radix)] + result;
            x = Math.Floor(x / radix);
        } while (x > 0);
        return n < 0 ? "-" + result : result;
    }
    static readonly Regex FloatPrefix = new(@"^[+-]?(?:Infinity|(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?)", RegexOptions.NonBacktracking);
    static object Global(string name, object[] args)
    {
        var arg = args.FirstOrDefault() ?? Undefined;
        int N(int i, int fallback = 0) => args.Length > i ? Int32(args[i]) : fallback;
        string S() => Text(arg);
        switch (name)
        {
            case "Boolean":
                return Truth(arg);
            case "Number":
                return args.Length == 0 ? 0d : Numeric(arg);
            case "Number.isNaN":
                return arg is double n && double.IsNaN(n);
            case "Number.isInteger":
                return arg is double d && double.IsInteger(d);
            case "Number.isSafeInteger":
                return arg is double j && double.IsInteger(j) && Math.Abs(j) <= 9007199254740991d;
            case "Number.isFinite":
                return arg is double f && double.IsFinite(f);
            case "isNaN":
                return double.IsNaN(Numeric(arg));
            case "isFinite":
                return double.IsFinite(Numeric(arg));
            case "Number.parseInt":
            case "parseInt":
                return Integer(S(), N(1));
            case "Number.parseFloat":
            case "parseFloat":
                return Numeric(FloatPrefix.Match(S().TrimStart()).Value is { Length: > 0 } val ? val : "NaN");
            case "String":
                return args.Length == 0 ? "" : S();
            case "String.fromCharCode":
                return Limited(new string(args.Select(v => (char)Int32(v)).ToArray()));
            case "String.fromCodePoint":
                return Limited(string.Concat(args.Select(v => char.ConvertFromUtf32(Int32(v)))));
            case "encodeURIComponent":
                return Limited(Uri.EscapeDataString(S()).Replace("%21", "!").Replace("%2A", "*").Replace("%27", "'").Replace("%28", "(").Replace("%29", ")"));
            case "decodeURIComponent":
                return Limited(Uri.UnescapeDataString(S()));
            default:
                throw new InvalidDataException("未知全局方法 " + name);
        }
    }
    static object StringMethod(string s, string name, object[] a)
    {
        int Index(int i, int fallback = 0) => a.Length > i ? Int32(a[i]) : fallback;
        int Pos(int i, int fallback = 0) => Math.Clamp(Index(i, fallback), 0, s.Length);
        string Arg(int i) => a.Length > i ? Text(a[i]) : "undefined";
        string pattern;
        switch (name)
        {
            case "substring":
                int start = Pos(0), end = Pos(1, s.Length);
                return s[Math.Min(start, end)..Math.Max(start, end)];
            case "substr":
                int begin = Bound(Index(0), s.Length);
                return s.Substring(begin, Math.Clamp(Index(1, s.Length), 0, s.Length - begin));
            case "at":
                int at = Index(0);
                if (at < 0)
                    at += s.Length;
                return at < 0 || at >= s.Length ? Undefined : s[at].ToString();
            case "charCodeAt":
                return Index(0) is var k && k >= 0 && k < s.Length ? (double)s[k] : double.NaN;
            case "codePointAt":
                int i = Index(0);
                if (i < 0 || i >= s.Length)
                    return Undefined;
                return char.IsSurrogatePair(s, i) ? (double)char.ConvertToUtf32(s, i) : (double)s[i];
            case "normalize":
                return s.Normalize(Arg(0) switch
                {
                    "NFD" => NormalizationForm.FormD,
                    "NFKC" => NormalizationForm.FormKC,
                    "NFKD" => NormalizationForm.FormKD,
                    _ => NormalizationForm.FormC
                });
            case "trimStart":
                return s.TrimStart();
            case "trimEnd":
                return s.TrimEnd();
            case "includes":
                return s.AsSpan(Pos(1)).Contains(Arg(0), StringComparison.Ordinal);
            case "startsWith":
                return s.AsSpan(Pos(1)).StartsWith(Arg(0), StringComparison.Ordinal);
            case "endsWith":
                return s.AsSpan(0, Pos(1, s.Length)).EndsWith(Arg(0), StringComparison.Ordinal);
            case "indexOf":
                return (double)s.IndexOf(Arg(0), Pos(1), StringComparison.Ordinal);
            case "lastIndexOf":
                pattern = Arg(0);
                int last = Pos(1, s.Length);
                return pattern == "" ? (double)last : (double)s[..Math.Min(s.Length, last + pattern.Length)].LastIndexOf(pattern, StringComparison.Ordinal);
            case "padStart":
            case "padEnd":
                int count = Index(0);
                string fill = a.Length < 2 ? " " : Arg(1);
                if (count <= s.Length || fill.Length == 0)
                    return s;
                if (count > 16384)
                    throw new InvalidDataException("填充超限");
                int length = count - s.Length;
                string pad = Repeat(fill, length / fill.Length) + fill[..(length % fill.Length)];
                return name == "padStart" ? pad + s : s + pad;
            case "split":
                int limit = (int)Math.Min(4096u, unchecked((uint)Index(1, -1)));
                if (limit == 0)
                    return new List<object>();
                if (a.Length == 0 || ReferenceEquals(a[0], Undefined))
                    return new List<object> { s };
                pattern = Arg(0);
                return (pattern == "" ? s.Select(ch => ch.ToString()) : s.Split(pattern)).Take(limit).Cast<object>().ToList();
            case "replaceAll":
                pattern = Arg(0);
                string replacement = Arg(1);
                var b = new StringBuilder();
                for (int p = 0; p <= s.Length;)
                {
                    var found = pattern == "" ? p : s.IndexOf(pattern, p, StringComparison.Ordinal);
                    if (found < 0)
                    {
                        b.Append(s.AsSpan(p));
                        break;
                    }
                    b.Append(s.AsSpan(p, found - p)).Append(replacement);
                    if (b.Length > 16384)
                        throw new InvalidDataException("替换超限");
                    p = found + pattern.Length;
                    if (pattern == "")
                    {
                        if (p < s.Length)
                            b.Append(s[p]);
                        p++;
                    }
                }
                return Limited(b.ToString());
            default:
                throw new InvalidDataException("未知字符串方法 " + name);
        }
    }
}
