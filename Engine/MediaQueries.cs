using System.Globalization;
using System.Text.RegularExpressions;

namespace Kit;

public partial class Css
{
    // Media conditions use three-valued logic. Unknown features stay unknown
    // under negation, and only a true result matches a query.
    readonly record struct MediaTruth(bool? Value, bool Valid = true)
    {
        public MediaTruth Not() => new(Value.HasValue ? !Value.Value : null, Valid);
        public static MediaTruth And(MediaTruth a, MediaTruth b) =>
            new(a.Value == false || b.Value == false ? false : a.Value == true && b.Value == true ? true : null, a.Valid && b.Valid);
        public static MediaTruth Or(MediaTruth a, MediaTruth b) =>
            new(a.Value == true || b.Value == true ? true : a.Value == false && b.Value == false ? false : null, a.Valid && b.Valid);
    }

    static readonly Regex MediaName = new(@"^[a-z][a-z0-9-]*$", RegexOptions.NonBacktracking);
    static readonly Regex MediaNumber = new(@"^([+-]?(?:[0-9]+(?:\.[0-9]+)?|\.[0-9]+))([a-z]*)$", RegexOptions.NonBacktracking);
    static bool MediaNumeric(string input, string feature, float w, float h, out double value)
    {
        value = 0;
        string text = input.Trim();
        if (feature is "aspect-ratio" or "device-aspect-ratio")
        {
            var ratio = text.Split('/', StringSplitOptions.TrimEntries);
            if (ratio.Length is < 1 or > 2 ||
                !double.TryParse(ratio[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double a) ||
                ratio.Length == 2 && (!double.TryParse(ratio[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _) ||
                    double.Parse(ratio[1], CultureInfo.InvariantCulture) == 0)) return false;
            value = a / (ratio.Length == 2 ? double.Parse(ratio[1], CultureInfo.InvariantCulture) : 1);
            return value >= 0 && double.IsFinite(value);
        }
        var m = MediaNumber.Match(text);
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || n < 0) return false;
        string unit = m.Groups[2].Value;
        double factor;
        if (feature == "resolution")
            factor = unit switch { "dppx" or "x" => 1, "dpi" => 1.0 / 96, "dpcm" => 2.54 / 96, _ => -1 };
        else if (feature is "width" or "height" or "device-width" or "device-height")
            factor = unit switch { "" when n == 0 => 1, "px" => 1, "em" or "rem" => 16,
                "in" => 96, "cm" => 96 / 2.54, "mm" => 96 / 25.4, "q" => 96 / 101.6,
                "pt" => 96.0 / 72, "pc" => 16, "vw" => w / 100, "vh" => h / 100,
                "vmin" => Math.Min(w, h) / 100, "vmax" => Math.Max(w, h) / 100, _ => -1 };
        else factor = unit == "" ? 1 : -1;
        if (factor < 0) return false;
        value = n * factor;
        return double.IsFinite(value);
    }

    static MediaTruth MediaFeature(string text, float w, float h)
    {
        var discrete = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["orientation"] = w > h ? "landscape" : "portrait",
            ["hover"] = "hover", ["any-hover"] = "hover", ["pointer"] = "fine", ["any-pointer"] = "fine",
            ["prefers-color-scheme"] = "light", ["prefers-reduced-motion"] = "no-preference",
            ["prefers-contrast"] = "no-preference", ["forced-colors"] = "none",
            ["display-mode"] = "browser", ["scripting"] = "enabled", ["update"] = "fast",
            ["overflow-block"] = "scroll", ["overflow-inline"] = "scroll"
        };
        var numeric = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["width"] = w, ["height"] = h, ["device-width"] = w, ["device-height"] = h,
            ["aspect-ratio"] = h > 0 ? w / h : 0, ["device-aspect-ratio"] = h > 0 ? w / h : 0,
            ["resolution"] = 1, ["color"] = 8, ["color-index"] = 0, ["monochrome"] = 0
        };
        text = text.Trim();
        int colon = text.IndexOf(':');
        if (colon >= 0)
        {
            string name = text[..colon].Trim(), val = text[(colon + 1)..].Trim();
            if (!MediaName.IsMatch(name) || val.Length == 0) return new(null, false);
            if (discrete.TryGetValue(name, out string? actual)) return new(actual == val);
            string op = "=";
            if (name.StartsWith("min-", StringComparison.Ordinal)) { name = name[4..]; op = ">="; }
            else if (name.StartsWith("max-", StringComparison.Ordinal)) { name = name[4..]; op = "<="; }
            if (!numeric.TryGetValue(name, out double current)) return new(null);
            if (!MediaNumeric(val, name, w, h, out double wanted)) return new(null);
            return new(MediaCompare(current, op, wanted));
        }
        var comparison = Regex.Split(text, @"\s*(<=|>=|<|>|=)\s*");
        if (comparison.Length is 3 or 5)
        {
            int featureIndex = Array.FindIndex(comparison, t => numeric.ContainsKey(t.Trim()));
            if (featureIndex is not (0 or 2 or 4) || featureIndex >= comparison.Length) return new(null);
            string name = comparison[featureIndex].Trim();
            double current = numeric[name];
            if (comparison.Length == 5 && featureIndex != 2) return new(null, false);
            if (featureIndex == 2 && comparison.Length == 5 &&
                !(comparison[1][0] == comparison[3][0] && comparison[1] != "=")) return new(null, false);
            for (int i = 0; i < comparison.Length; i += 2)
            {
                if (i == featureIndex) continue;
                if (!MediaNumeric(comparison[i], name, w, h, out _)) return new(null);
            }
            double Value(int i) { if (i == featureIndex) return current; MediaNumeric(comparison[i], name, w, h, out double n); return n; }
            bool ok = true;
            for (int i = 1; i < comparison.Length; i += 2)
                ok &= MediaCompare(Value(i - 1), comparison[i], Value(i + 1));
            return new(ok);
        }
        if (!MediaName.IsMatch(text)) return new(null, false);
        if (numeric.TryGetValue(text, out double v)) return new(v != 0);
        if (discrete.TryGetValue(text, out string? d)) return new(d is not ("none" or "no-preference"));
        return new(null);
    }

    static bool MediaCompare(double a, string op, double b) => op switch
    {
        "<" => a < b, "<=" => a <= b, ">" => a > b, ">=" => a >= b,
        "=" => Math.Abs(a - b) < 0.00001, _ => false
    };

    // Split only at whitespace outside parentheses. A parenthesized
    // condition is parsed recursively, including nested not/and/or.
    static string[] MediaTerms(string text)
    {
        List<string> terms = [];
        int depth = 0, start = -1;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c) && depth == 0)
            { if (start >= 0) { terms.Add(text[start..i]); start = -1; } continue; }
            if (start < 0) start = i;
            if (c == '(') depth++;
            else if (c == ')')
            {
                if (--depth < 0) return [];
                // A closing parenthesis ends a CSS token even when the next
                // identifier has no preceding whitespace, as in ")and (".
                if (depth == 0) { terms.Add(text[start..(i + 1)]); start = -1; }
            }
        }
        if (depth != 0) return [];
        if (start >= 0) terms.Add(text[start..]);
        return terms.ToArray();
    }

    static MediaTruth MediaCondition(string text, float w, float h, int depth = 0)
    {
        if (depth > 16) return new(null, false);
        var terms = MediaTerms(text.Trim());
        MediaTruth Atom(string term)
        {
            if (term.Length < 3 || term[0] != '(' || term[^1] != ')') return new(null, false);
            string inner = term[1..^1].Trim();
            if (inner.StartsWith('(') || inner.StartsWith("not ", StringComparison.Ordinal))
                return MediaCondition(inner, w, h, depth + 1);
            return MediaFeature(inner, w, h);
        }
        if (terms.Length == 2 && terms[0] == "not") return Atom(terms[1]).Not();
        if (terms.Length == 0 || terms.Length % 2 == 0) return new(null, false);
        MediaTruth result = Atom(terms[0]);
        if (terms.Length == 1) return result;
        string op = terms[1];
        if (op is not ("and" or "or")) return new(null, false);
        for (int i = 1; i < terms.Length; i += 2)
        {
            if (terms[i] != op) return new(null, false);
            result = op == "and" ? MediaTruth.And(result, Atom(terms[i + 1])) : MediaTruth.Or(result, Atom(terms[i + 1]));
        }
        return result;
    }

    static Func<float, float, bool> Branch(string query)
    {
        string text = query.Trim().ToLowerInvariant();
        var terms = MediaTerms(text);
        return (w, h) =>
        {
            if (terms.Length == 0) return false;
            int start = 0;
            bool negate = false;
            if (terms[0] is "not" or "only" && terms.Length > 1 && !terms[1].StartsWith('('))
            { negate = terms[0] == "not"; start++; }
            if (start < terms.Length && !terms[start].StartsWith('(') && terms[start] != "not")
            {
                string type = terms[start++];
                if (!MediaName.IsMatch(type)) return false;
                bool matches = type is "all" or "screen";
                if (start < terms.Length)
                {
                    if (terms[start++] != "and" || start == terms.Length) return false;
                    var condition = MediaCondition(string.Join(" ", terms[start..]), w, h);
                    if (!condition.Valid) return false;
                    matches &= condition.Value == true;
                }
                return negate ? !matches : matches;
            }
            if (start != 0) return false;
            var result = MediaCondition(text, w, h);
            return result.Valid && result.Value == true;
        };
    }

    public static bool MediaMatches(string query, float width, float height) =>
        query.Length is > 0 and <= 2048 && ComputedValues.Split(query, ',').Any(q => Branch(q)(width, height));
}
