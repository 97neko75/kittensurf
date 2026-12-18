using System.Text.RegularExpressions;
using System.Globalization;
namespace Kit;

public class Style : Dictionary<string, string>
{
    public Style() : base(StringComparer.Ordinal) { }
    public string Get(string k, string fallback = "") => TryGetValue(k, out var v) ? v : fallback;
    public float Size => Length(Get("font-size"), 16, 16, 16);
    public float Px(string key, float basis, float fallback = 0) => Length(Get(key), basis, Size, fallback);
    internal Style? Variables;
    public string Variable(string key, string fallback) => TryGetValue(key, out var v) ? v : Variables?.Variable(key, fallback) ?? fallback;
    public float Offset(string key, float basis) => Signed(Get(key), basis, Size, 0);
    public static float Length(string v, float basis, float em, float fallback) => Math.Max(0, Signed(v, basis, em, fallback));
    public static float Signed(string v, float basis, float em, float fallback)
    {
        var x = v.EndsWith(')') ? CssSyntax.Evaluate(v, basis, em, fallback) : Scalar(v, basis, em, fallback);
        return Math.Clamp(x, -8192, 8192);
    }
    internal static float Scalar(string v, float basis, float em, float fallback)
    {
        var unit = v.EndsWith("rem") ? "rem" : v.EndsWith("em") ? "em" : v.EndsWith("px") ? "px" : v.EndsWith('%') ? "%" : "";
        if (!float.TryParse(v[..(v.Length - unit.Length)], NumberStyles.Float, CultureInfo.InvariantCulture, out float n) || !float.IsFinite(n))
            return fallback;
        return n * (unit switch
        {
            "%" => basis / 100,
            "em" => em,
            "rem" => 16,
            _ => 1
        });
    }
}
public partial class Css
{
    public Motion Animations { get; } = new();
    sealed class Layer
    {
        public readonly List<Layer> Children = [];
        public readonly Dictionary<string, Layer> Named = new(StringComparer.Ordinal);
        public int Order;
        public Layer Get(string name)
        {
            var current = this;
            foreach (var part in name.Split('.'))
            {
                if (part.Length == 0) return current;
                if (!current.Named.TryGetValue(part, out var child))
                {
                    child = new Layer();
                    current.Named[part] = child;
                    current.Children.Add(child);
                }
                current = child;
            }
            return current;
        }
        public Layer Anonymous() { var child = new Layer(); Children.Add(child); return child; }
    }
    readonly Layer layers = new();
    int layerCount;
    record Rule(int Order, string[] Parts, int Rank, Style Values, MediaQuery? Media, string? Pseudo, Layer Layer);
    public float Viewport { get; set; } = 1024;
    public float ViewportHeight { get; set; } = 768;
    static readonly Regex Screen = new(@"([+-]?(?:\d*\.)?\d+)(vw|vh|vmin|vmax)\b", RegexOptions.NonBacktracking);
    static readonly Regex FontSize = new(@"^(\d*\.?\d+(?:px|em|rem|%))(?:/(.+))?$", RegexOptions.NonBacktracking);
    readonly Dictionary<string, List<Rule>> index = new(StringComparer.OrdinalIgnoreCase);
    public int Count
    {
        get; private set;
    }
    static readonly Regex Simple = new("""[.#]?(?:[\w-]|\\(?:[0-9a-fA-F]{1,6}\s?|.))+|\*|\[\s*(?:\*\|)?[\w-]+\s*(?:[~|^$*]?=\s*(?:"[^"]*"|'[^']*'|[\w-]+)\s*(?:[iIsS]\s*)?)?\]|:(?:(?:lang|is|where|not|has)\([^()]+\)|nth-(?:last-)?(?:child|of-type)\((?:[\d+n -]+|odd|even)\)|(?:first|last|only)-(?:child|of-type)|target|hover|focus-within|focus|root|checked|disabled|enabled|empty|required|optional|valid|invalid|placeholder-shown|any-link|link)""", RegexOptions.NonBacktracking);
    static string UnescapeCss(string value) => value.Contains('\\') ? Escape.Replace(value, m =>
    {
        var t = m.Groups[1].Value;
        return int.TryParse(t.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code) ?
            System.Text.Rune.IsValid(code) && code > 0 ? char.ConvertFromUtf32(code) : "�" : t;
    }) : value;
    // Split combinators only outside strings, attributes and functional pseudos.
    static string[] Parts(string raw)
    {
        List<string> parts = [];
        int start = 0, depth = 0;
        char quote = '\0';
        void Flush(int end)
        {
            if (end > start) parts.Add(raw[start..end]);
        }
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '\\')
            {
                int count = 0;
                while (i + 1 < raw.Length && count < 6 && Uri.IsHexDigit(raw[i + 1])) { i++; count++; }
                if (count == 0 && i + 1 < raw.Length) i++;
                else if (count > 0 && i + 1 < raw.Length && char.IsWhiteSpace(raw[i + 1])) i++;
                continue;
            }
            if (quote != 0) { if (c == quote) quote = '\0'; continue; }
            if (c is '\'' or '"') { quote = c; continue; }
            if (c is '(' or '[') { depth++; continue; }
            if (c is ')' or ']') { depth--; continue; }
            if (depth != 0) continue;
            if (char.IsWhiteSpace(c) || c is '>' or '+' or '~')
            {
                Flush(i);
                if (c is '>' or '+' or '~') parts.Add(c.ToString());
                while (i + 1 < raw.Length && char.IsWhiteSpace(raw[i + 1])) i++;
                start = i + 1;
            }
        }
        Flush(raw.Length);
        return parts.ToArray();
    }
    public static IEnumerable<Node> QueryAll(Node root, string selector)
    {
        if (!IsValidSelector(selector))
            return [];
        var options = CssSyntax.Split(selector, ',').Select(Parts).Where(p => p.Length is > 0 and <= 16).ToArray();
        return root.DocumentTree().Where(n => n.Element && options.Any(p => Matches(n, p, root.Element ? root : root.Children.FirstOrDefault(c => c.Tag == "html"))));
    }
    public static Node? Query(Node root, string selector) => QueryAll(root, selector).FirstOrDefault();
    public bool UsesHover
    {
        get;
    }
    public bool UsesFocus
    {
        get;
    }
    public Css(string text)
    {
        UsesHover = text.Contains(":hover");
        UsesFocus = text.Contains(":focus");
        text = Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline | RegexOptions.NonBacktracking);
        ParseRules(Animations.Extract(text), null, 0, layers);
        void Order(Layer layer)
        {
            foreach (var child in layer.Children) Order(child);
            layer.Order = layerCount++;
        }
        Order(layers);
    }
    void ParseRules(string text, MediaQuery? condition, int depth, Layer layer)
    {
        if (depth > 8)
            return;
        foreach (var (selectors, content) in CssSyntax.Rules(text))
        {
            string body = content ?? "";
            if (selectors == "@layer" || selectors.StartsWith("@layer ", StringComparison.OrdinalIgnoreCase))
            {
                string names = selectors.Length > 6 ? selectors[6..].Trim() : "";
                if (content == null)
                {
                    foreach (var name in CssSyntax.Split(names, ',').Take(256))
                        if (name.Trim().Length is > 0 and < 128 && name.Trim().Count(c => c == '.') < 8)
                            layer.Get(name.Trim());
                }
                else if (names.Length < 128 && !names.Contains(',') && names.Count(c => c == '.') < 8)
                    ParseRules(body, condition, depth + 1, names == "" ? layer.Anonymous() : layer.Get(names));
                continue;
            }
            if (content == null) continue;
            if (Count >= 12000)
                return;
            if (selectors.StartsWith("@media", StringComparison.OrdinalIgnoreCase))
            {
                if (selectors.Length <= 2048)
                {
                    var branches = CssSyntax.Split(selectors[6..], ',').Take(32).Select(Branch).ToArray();
                    ParseRules(body, new MediaQuery(condition, branches), depth + 1, layer);
                }
                continue;
            }
            if (selectors.StartsWith("@supports", StringComparison.OrdinalIgnoreCase))
            {
                if (Supports(selectors[9..]))
                    ParseRules(body, condition, depth + 1, layer);
                continue;
            }
            if (selectors.StartsWith('@'))
                continue;
            (string name, string body)[] nested = [];
            var rawStyle = body;
            if (body.Contains('{'))
            {
                var flat = new System.Text.StringBuilder();
                nested = CssSyntax.Blocks(body, flat).Take(256).ToArray();
                rawStyle = flat.ToString();
            }
            var style = Declarations(rawStyle);
            var branchesToValidate = SelectorList(selectors);
            if (branchesToValidate.Length == 0 || branchesToValidate.Any(raw =>
            {
                string clean = PseudoEnd.Replace(raw, "");
                if (clean.Length == 0 || char.IsWhiteSpace(clean[^1]) || clean[^1] == '>') clean += "*";
                return !IsValidSelector(clean.Trim());
            })) continue;
            foreach (var raw in CssSyntax.Split(selectors, ','))
            {
                if (Count >= 12000)
                    return;
                if (raw.Length > 256)
                    continue;
                var suffix = PseudoEnd.Match(raw.Trim());
                string? pseudo = null;
                var selector = raw.Trim();
                if (suffix.Success)
                {
                    generated = true;
                    pseudo = suffix.Groups[1].Value.ToLowerInvariant();
                    selector = selector[..suffix.Index];
                    if (selector == "" || char.IsWhiteSpace(selector[^1]) || selector[^1] == '>')
                        selector += "*";
                }
                var parts = Parts(selector);
                if (parts.Length is 0 or > 24)
                    continue;
                int rank = Specificity(parts);
                var token = Tokens(parts[^1]).FirstOrDefault() ?? "";
                token = UnescapeCss(token);
                string bucket = token.Length == 0 || token[0] is '[' or ':' ? "*" : token;
                if (!index.TryGetValue(bucket, out var rules))
                    index[bucket] = rules = [];
                rules.Add(new(Count++, parts, rank + (pseudo == null ? 0 : 1), style, condition, pseudo, layer));
            }
            if (nested.Length != 0)
                Nested(selectors, nested, condition, depth + 1, layer);
        }
    }
    IEnumerable<Rule> Candidates(Node node)
    {
        List<Rule> result = [];
        void Include(string key)
        {
            if (index.TryGetValue(key, out var bucket))
                result.AddRange(bucket);
        }
        Include("*");
        Include(node.Tag);
        if (node["id"] != "")
            Include("#" + node["id"]);
        foreach (var c in node["class"].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase))
            Include("." + c);
        result.Sort((x, y) => x.Order.CompareTo(y.Order));
        return result;
    }
    static Style Declarations(string text)
    {
        var s = new Style();
        foreach (var pair in CssSyntax.Split(text, ';'))
        {
            int i = pair.IndexOf(':');
            if (i < 1)
                continue;
            string key = pair[..i].Trim(), value = pair[(i + 1)..].Trim();
            if (!key.StartsWith("--"))
                key = key.ToLowerInvariant();
            if (value.Length == 0 || value.Contains(@"\9") || key.StartsWith('*'))
                continue;
            if (value.EndsWith("!important", StringComparison.OrdinalIgnoreCase))
                value = value[..^10].TrimEnd() + "!important";
            else if (s.Get(key).EndsWith("!important"))
                continue;
            if (key == "font")
            {
                var words = CssSyntax.Split(value, ' ').ToArray();
                for (int j = 0; j < words.Length; j++)
                {
                    var size = FontSize.Match(words[j]);
                    if (size.Success)
                    {
                        s["font-size"] = size.Groups[1].Value;
                        if (size.Groups[2].Success)
                            s["line-height"] = size.Groups[2].Value;
                        if (j + 1 < words.Length)
                            s["font-family"] = string.Join(' ', words[(j + 1)..]);
                        break;
                    }
                    if (words[j] is "bold" or "600" or "700" or "800")
                        s["font-weight"] = words[j];
                    if (words[j] == "italic")
                        s["font-style"] = "italic";
                }
            }
            if (key == "list-style" && value.StartsWith("none"))
                s["list-style-type"] = "none";
            if (key is "margin-inline" or "margin-block" or "padding-inline" or "padding-block" or "inset-inline" or "inset-block" or "place-items" or "place-self" or "place-content")
            {
                var tokens = CssSyntax.Split(value.Replace("!important", ""), ' ').ToArray();
                var priority = value.EndsWith("!important") ? "!important" : "";
                if (tokens.Length is 1 or 2)
                {
                    bool place = key.StartsWith("place-");
                    s[place ? "align-" + key[6..] : key + "-start"] = tokens[0] + priority;
                    s[place ? "justify-" + key[6..] : key + "-end"] = tokens[^1] + priority;
                }
                continue;
            }
            if (key is "border" or "border-top" or "border-right" or "border-bottom" or "border-left")
            {
                string priority = value.EndsWith("!important") ? "!important" : "";
                var border = BorderSpec.Parse(value);
                var sides = key == "border" ? new[] { "top", "right", "bottom", "left" } : new[] { key[7..] };
                foreach (string side in sides)
                {
                    s["border-" + side + "-width"] = border.Width + priority;
                    s["border-" + side + "-style"] = border.Kind + priority;
                    s["border-" + side + "-color"] = border.Color + priority;
                }
            }
            if (key is "border-width" or "border-style" or "border-color")
            {
                string priority = value.EndsWith("!important") ? "!important" : "";
                var parts = CssSyntax.Split(value.Replace("!important", ""), ' ').ToArray();
                if (parts.Length is >= 1 and <= 4)
                {
                    string[] values = [parts[0], parts.ElementAtOrDefault(1) ?? parts[0],
                        parts.ElementAtOrDefault(2) ?? parts[0], parts.ElementAtOrDefault(3) ?? parts.ElementAtOrDefault(1) ?? parts[0]];
                    string[] sides = ["top", "right", "bottom", "left"];
                    for (int j = 0; j < 4; j++) s["border-" + sides[j] + key[6..]] = values[j] + priority;
                }
            }
            if (key == "grid-gap")
                key = "gap";
            if (key == "gap")
            {
                var gaps = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (gaps.Length is 1 or 2)
                {
                    s["row-gap"] = gaps[0];
                    s["column-gap"] = gaps[^1];
                }
            }
            if (key == "background")
            {
                string priority = value.EndsWith("!important") ? "!important" : "";
                string raw = value.Replace("!important", "");
                var layers = CssSyntax.Split(raw, ',').ToArray();
                var first = layers.FirstOrDefault() ?? "";
                var parts = CssSyntax.Split(first, ' ').ToArray();
                string? image = parts.FirstOrDefault(t => t.StartsWith("url(", StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase));
                if (image != null)
                {
                    if (image.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase))
                        s["background-color"] = image + priority;
                    else
                        s["background-image"] = image + priority;
                }
                else s["background-image"] = "none" + priority;
                var color = parts.LastOrDefault(t => CssColor.TryArgb(t, out _));
                if (color != null) s["background-color"] = color + priority;
                else if (raw.TrimStart().StartsWith("var(", StringComparison.Ordinal)) s["background-color"] = raw.Trim() + priority;
                continue;
            }
            if (key == "background-image" && value.StartsWith("linear-gradient("))
                key = "background-color";
            if (key is "margin" or "padding" or "inset")
            {
                var a = CssSyntax.Split(value.Replace("!important", ""), ' ').ToArray();
                if (a.Length == 0)
                    continue;
                var sides = new[] { a[0], a.ElementAtOrDefault(1) ?? a[0], a.ElementAtOrDefault(2) ?? a[0], a.ElementAtOrDefault(3) ?? a.ElementAtOrDefault(1) ?? a[0] };
                int j = 0;
                foreach (var side in new[] { "top", "right", "bottom", "left" })
                    s[key == "inset" ? side : key + "-" + side] = sides[j++] + (value.Contains("!important") ? "!important" : "");
            }
            else
                s[key] = value;
        }
        return s;
    }
    static readonly HashSet<string> HtmlInsensitive = new(StringComparer.OrdinalIgnoreCase)
    {
        "accept", "accept-charset", "align", "alink", "axis", "bgcolor", "charset", "checked", "clear",
        "codetype", "color", "compact", "declare", "defer", "dir", "direction", "disabled", "enctype",
        "face", "frame", "hreflang", "http-equiv", "lang", "language", "link", "media", "method",
        "multiple", "nohref", "noresize", "noshade", "nowrap", "readonly", "rel", "rev", "rules",
        "scope", "scrolling", "selected", "shape", "target", "text", "type", "valign", "valuetype", "vlink"
    };
    static bool Is(Node n, string part, Node? scope = null)
    {
        if (!n.Element)
            return false;
        if (part.StartsWith("*|"))
            part = part[2..];
        if (part == "*")
            return true;
        if (part.Length == 0)
            return false;
        bool TypeMatches(string type) => Foreign.Namespace(n) == "" ? n.Tag.Equals(type, StringComparison.OrdinalIgnoreCase) :
            Foreign.Name(n).Equals(type, StringComparison.Ordinal);
        if (char.IsLetter(part[0]) && !part.Contains('\\') && !part.Contains('.') && !part.Contains('#') && !part.Contains(':') && !part.Contains('['))
            return TypeMatches(part);
        if (part[0] == '#' && n["id"].Length == 0 || part[0] == '.' && n["class"].Length == 0)
            return false;
        var tokens = Tokens(part);
        if (tokens.Count == 0)
            return false;
        foreach (string x in tokens)
        {
            if (x[0] == '[')
            {
                if (!AttributeSelector(x, out var name, out var operation, out var wanted, out var flag))
                    return false;
                bool anyNamespace = x[1..].TrimStart().StartsWith("*|", StringComparison.Ordinal);
                bool html = Foreign.Namespace(n) == "";
                var comparison = html ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                bool MatchesAttribute(string key, string actual)
                {
                    string local = key;
                    if (!html && key.Contains(':') && key.Split(':', 2) is [var prefix, var suffix] && prefix is "xlink" or "xml" or "xmlns")
                    {
                        if (!anyNamespace) return false;
                        local = suffix;
                    }
                    else if (!html && Foreign.Attribute(n, key) != key) local = Foreign.Attribute(n, key);
                    if (!local.Equals(name, comparison)) return false;
                    if (operation == "") return true;
                    bool insensitive = flag == "i" || flag == "" && html && HtmlInsensitive.Contains(name);
                    var cmp = insensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                    return operation[0] switch
                    {
                        '^' => wanted != "" && actual.StartsWith(wanted, cmp),
                        '$' => wanted != "" && actual.EndsWith(wanted, cmp),
                        '*' => wanted != "" && actual.Contains(wanted, cmp),
                        '~' => wanted != "" && actual.Split().Any(v => v.Equals(wanted, cmp)),
                        '|' => actual.Equals(wanted, cmp) || actual.StartsWith(wanted + "-", cmp),
                        _ => actual.Equals(wanted, cmp)
                    };
                }
                if (!n.Attr.Any(pair => MatchesAttribute(pair.Key, pair.Value)))
                    return false;
            }
            else if (x[0] == ':')
            {
                if (!Pseudo(n, x, scope))
                    return false;
            }
            else if (!(x[0] switch
            {
                '*' => true,
                '#' => n["id"] == UnescapeCss(x[1..]),
                '.' => n["class"].Split().Contains(UnescapeCss(x[1..])),
                _ => TypeMatches(UnescapeCss(x))
            }))
                return false;
        }
        return true;
    }
    static bool Matches(Node n, string[] parts, Node? scope = null)
    {
        bool MatchAt(Node current, int i)
        {
            if (i < 0 || !Is(current, parts[i], scope))
                return false;
            if (i == 0)
                return true;
            string op = parts[i - 1];
            int next = op is ">" or "+" or "~" ? i - 2 : i - 1;
            if (next < 0)
                return false;
            var parent = current.Parent;
            if (parent == null)
                return false;
            if (op == ">")
                return MatchAt(parent, next);
            if (op is "+" or "~")
            {
                for (int j = parent.Children.IndexOf(current) - 1; j >= 0; j--)
                {
                    var sibling = parent.Children[j];
                    if (!sibling.Element)
                        continue;
                    if (MatchAt(sibling, next))
                        return true;
                    if (op == "+")
                        return false;
                }
                return false;
            }
            for (var ancestor = parent; ancestor != null; ancestor = ancestor.Parent)
                if (MatchAt(ancestor, next))
                    return true;
            return false;
        }
        return parts.Length > 0 && MatchAt(n, parts.Length - 1);
    }
    public Style Compute(Node n, Style? parent, string? pseudo = null)
    {
        var s = new Style();
        if (parent != null)
            foreach (var k in new[] { "direction", "color", "font-size", "font-weight", "font-style", "font-family", "text-decoration", "text-align", "white-space", "line-height", "text-transform", "visibility", "pointer-events", "list-style-type" })
                if (parent.ContainsKey(k))
                    s[k] = parent[k];
        s.Variables = parent;
        if (n["dir"] is "rtl" or "ltr")
            s["direction"] = n["dir"];
        s["display"] = pseudo != null ? "inline" : n.Tag switch
        {
            "source" or "base" or "track" or "datalist" or "head" or "title" or "script" or "style" or "link" or "meta" or "template" or "iframe" => "none",
            "svg" or "picture" or "noscript" or "abbr" or "time" or "sup" or "sub" or "del" or "ins" or "s" or "q" or "bdi" or "wbr" or "span" or "a" or "b" or "i" or "em" or "u" or "strong" or "code" or "small" or "br" or "img" or "label" or "mark" or "#" => "inline",
            "root" or "html" or "body" or "div" or "p" or "section" or "article" or "aside" or "main" or "nav" or
            "header" or "footer" or "address" or "blockquote" or "pre" or "hr" or "figure" or "figcaption" or
            "details" or "summary" or "dialog" or "fieldset" or "legend" or "ul" or "ol" or "dl" or "dt" or "dd" or
            "table" or "thead" or "tbody" or "tfoot" or "tr" or "td" or "th" or "caption" or "form" or
            "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "li" => "block",
            "input" or "textarea" or "select" or "button" => "inline-block",
            _ => "inline"
        };
        if (pseudo == null)
            switch (n.Tag)
            {
                case "button":
                    s["display"] = "inline-block";
                    s["background-color"] = "#efefef";
                    s["border"] = "1px solid #888";
                    s["padding-left"] = s["padding-right"] = "6px";
                    s["padding-top"] = s["padding-bottom"] = "2px";
                    break;
                case "input":
                case "textarea":
                case "select":
                    s["height"] = n.Tag == "textarea" ? "88px" : "36px";
                    s["background-color"] = "#ffffff";
                    s["border"] = "1px solid #9daeb1";
                    s["margin-top"] = s["margin-bottom"] = "0";
                    break;
                case "table": s["display"] = "table"; break;
                case "thead": s["display"] = "table-header-group"; break;
                case "tbody": s["display"] = "table-row-group"; break;
                case "tfoot": s["display"] = "table-footer-group"; break;
                case "tr": s["display"] = "table-row"; break;
                case "th":
                    s["font-weight"] = "bold";
                    s["text-align"] = "center";
                    goto case "td";
                case "td":
                    s["display"] = "table-cell";
                    foreach (var side in new[] { "top", "right", "bottom", "left" })
                        s["padding-" + side] = "4px";
                    break;
                case "body":
                    foreach (var d in "left top bottom right".Split())
                        s["margin-" + d] = "8px";
                    break;
                case "h1":
                case "h2":
                case "h3":
                case "h4":
                case "h5":
                case "h6":
                    s["font-size"] = n.Tag switch
                    {
                        "h1" => "2em",
                        "h2" => "1.5em",
                        _ => "1.2em"
                    };
                    s["font-weight"] = "bold";
                    goto case "p";
                case "li":
                    s["display"] = "list-item";
                    break;
                case "p":
                case "pre":
                    s["margin-top"] = s["margin-bottom"] = "10px";
                    break;
                case "a":
                    if (!n.Attr.ContainsKey("href")) break;
                    s["color"] = "#275ec2";
                    goto case "u";
                case "u":
                    s["text-decoration"] = "underline";
                    break;
                case "strong":
                case "b":
                    s["font-weight"] = "bold";
                    break;
                case "i":
                case "em":
                    s["font-style"] = "italic";
                    break;
                case "ul":
                case "ol":
                    s["padding-left"] = "24px";
                    break;
                case "hr":
                    s["background-color"] = "#c5ccd5";
                    s["height"] = "1px";
                    break;
                case "mark":
                    s["background-color"] = "#ffe697";
                    break;
            }
        if (n.Tag is "pre" or "code")
            s["font-family"] = "monospace";
        if (n.Tag == "pre")
            s["white-space"] = "pre";
        Dictionary<string, long> scores = [];
        void Apply(Style values, int specificity, Layer? layer, bool inline = false)
        {
            foreach (var (k, v) in values)
            {
                bool important = v.EndsWith("!important", StringComparison.OrdinalIgnoreCase);
                long layerRank = inline ? layerCount + 1 : important ? layerCount - 1 - layer!.Order : layer!.Order;
                long rank = (important ? 1L << 52 : 0) + layerRank * (1L << 24) + specificity;
                if (scores.GetValueOrDefault(k) > rank)
                    continue;
                s[k] = v.Replace("!important", "", StringComparison.OrdinalIgnoreCase).Trim();
                scores[k] = rank;
            }
        }
        foreach (var r in Candidates(n))
            if (r.Pseudo == pseudo && (r.Media?.Accept(Viewport, ViewportHeight) ?? true) && Matches(n, r.Parts))
                Apply(r.Values, r.Rank, r.Layer);
        if (pseudo == null)
            Apply(Declarations(n["style"]), 0, null, true);
        foreach (var k in s.Keys.ToArray())
        {
            if (s[k] == "inherit" || s[k] == "unset" && k is "color" or "font-size" or "text-align")
                s[k] = parent?.Get(k) ?? "";
            else if (s[k] is "initial" or "unset")
            {
                s.Remove(k);
                continue;
            }
            if (k.StartsWith("--") || !s[k].Contains("var("))
                continue;
            s[k] = CssSyntax.Substitute(s, s[k]) ?? "";
        }
        Logical(s, scores);
        float size = Math.Clamp(Style.Length(s.Get("font-size"), parent?.Size ?? 16, parent?.Size ?? 16, 16), 6, 160);
        foreach (var key in s.Keys.ToArray())
        {
            var val = s[key];
            if (!key.StartsWith("--") && val.Length < 1024 && (val.Contains("vw") || val.Contains("vh") || val.Contains("vmin") || val.Contains("vmax")))
                s[key] = Screen.Replace(val, m =>
                {
                    float unit = m.Groups[2].Value switch
                    {
                        "vh" => ViewportHeight,
                        "vmin" => Math.Min(Viewport, ViewportHeight),
                        "vmax" => Math.Max(Viewport, ViewportHeight),
                        _ => Viewport
                    };
                    return (Style.Scalar(m.Groups[1].Value, 1, 1, 0) * unit / 100).ToString(CultureInfo.InvariantCulture) + "px";
                });
        }
        if (s.Get("font-size").EndsWith("px"))
            size = Math.Clamp(Style.Length(s.Get("font-size"), 16, 16, size), 6, 160);
        s["font-size"] = size.ToString(CultureInfo.InvariantCulture) + "px";
        if (!n.Element || n.Tag == "dialog" && !n.Attr.ContainsKey("open") || n.Attr.ContainsKey("hidden") || n.Tag == "input" && Forms.Kind(n) == "hidden")
            s["display"] = "none";
        if (n.Tag == "noscript")
        {
            var root = n;
            while (root.Parent != null) root = root.Parent;
            if (root.ScriptEnabled) s["display"] = "none";
        }
        return s;
    }
}
