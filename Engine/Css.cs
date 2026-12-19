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
        var x = v.EndsWith(')') ? ComputedValues.Evaluate(v, basis, em, fallback) : Scalar(v, basis, em, fallback);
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
    record Rule(int Order, LibCss.Selector Parts, int Rank, Style Values, MediaQuery? Media, string? Pseudo, Layer Layer);
    public float Viewport { get; set; } = 1024;
    public float ViewportHeight { get; set; } = 768;
    static readonly Regex Screen = new(@"([+-]?(?:\d*\.)?\d+)(vw|vh|vmin|vmax)\b", RegexOptions.NonBacktracking);
    static readonly Regex FontSize = new(@"^(\d*\.?\d+(?:px|em|rem|%))(?:/(.+))?$", RegexOptions.NonBacktracking);
    readonly Dictionary<string, List<Rule>> index = new(StringComparer.OrdinalIgnoreCase);
    public int Count
    {
        get; private set;
    }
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
        Import(text);
        void Order(Layer layer)
        {
            foreach (var child in layer.Children) Order(child);
            layer.Order = layerCount++;
        }
        Order(layers);
    }
    sealed record MediaQuery(MediaQuery? Parent, Func<float,float,bool>[] Branches)
    {
        internal bool Accept(float w,float h)=>(Parent?.Accept(w,h)??true)&&Branches.Any(f=>f(w,h));
    }
    void Import(string text)
    {
        var groups=new Stack<(MediaQuery? query,Layer layer,bool enabled)>();
        groups.Push((null,layers,true));
        List<(string,string)> props=[];
        string selector="";
        void FlushRule()
        {
            var (media,layer,enabled)=groups.Peek();
            if(enabled && props.Count>0 && selector.Length>0 && Count<12000)
            {
                var style=Declarations(props);
                foreach(var branch in LibCss.Compile(selector))
                {
                    if(Count>=12000)break;
                    generated |= branch.Pseudo!=null;
                    if(!index.TryGetValue(branch.Bucket,out var bucket))index[branch.Bucket]=bucket=[];
                    bucket.Add(new(Count++,branch,branch.Rank,style,media,branch.Pseudo,layer));
                }
            }
            props.Clear();selector="";
        }
        void EnterGroup(string header)
        {
            var (media,layer,enabled)=groups.Peek();
            if(header.StartsWith("@media",StringComparison.OrdinalIgnoreCase))
                media=new(media,ComputedValues.Split(header[6..],',').Take(32).Select(Branch).ToArray());
            else if(header.StartsWith("@supports",StringComparison.OrdinalIgnoreCase))
                enabled &= Supports(header[9..]);
            else if(header.StartsWith("@layer",StringComparison.OrdinalIgnoreCase))
            {
                var name=header[6..].Trim();
                if(name.Length>128 || name.Count(c=>c=='.')>8) enabled=false;
                else if(name.Contains(',')){foreach(var part in name.Split(','))layer.Get(part.Trim());}
                else layer=name.Length==0?layer.Anonymous():layer.Get(name);
            }
            else enabled=false;
            groups.Push((media,layer,enabled));
        }
        // The parser emits BLOCK_CONTENT before START_BLOCK for a nested
        // prelude, and before END_BLOCK for the last declaration.
        Stack<(string parent,bool group)> blocks=new();
        var events=LibCss.Read(text);
        for(int i=0;i<events.Count;i++)
        {
            var e=events[i];
            switch(e.Event)
            {
                case 2: selector=LibCss.SelectorText(e.Tokens);break;
                case 3: FlushRule();break;
                case 4 when e.Text.StartsWith("@keyframes ",StringComparison.OrdinalIgnoreCase):
                    int start=i+1;
                    while(i+1<events.Count&&events[i+1].Event!=5)i++;
                    Animations.Define(e.Text[11..].Trim(),events.GetRange(start,i-start+1));
                    if(i+1<events.Count)i++;
                    break;
                case 4: EnterGroup(e.Text);break;
                case 5: if(groups.Count>1)groups.Pop();break;
                case 6: blocks.Push((selector,false));break;
                case 7:
                    FlushRule();
                    if(blocks.TryPop(out var block)){
                        selector=block.parent;
                        if(block.group)groups.Pop();
                    }
                    break;
                case 8: case 9: case 10:
                    if(i+1<events.Count&&events[i+1].Event==6)
                    {
                        i++;
                        var parent=selector;
                        FlushRule();
                        var header=LibCss.SelectorText(e.Tokens);
                        bool group=header.StartsWith('@');
                        blocks.Push((parent,group));
                        if(group){EnterGroup(header);selector=parent;}
                        else if(parent.Length==0)selector=header;
                        else if(parent.Length<4096&&header.Length<4096&&header.Count(ch=>ch=='&')<=8)
                            selector=header.Contains('&')?header.Replace("&",":is("+parent+")"):":is("+parent+") "+header;
                        else selector=":unsupported";
                    }
                    else if(e.Text.StartsWith("@layer ")) {EnterGroup(e.Text);groups.Pop();}
                    else if(selector.Length>0&&LibCss.Property(e) is {} pair)props.Add(pair);
                    break;
            }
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
    static Style Declarations(IEnumerable<(string Key,string Value)> properties)
    {
        var s = new Style();
        foreach(var pair in properties)
        {
            string key=pair.Key, value=pair.Value;
            if (!key.StartsWith("--"))
                key = key.ToLowerInvariant();
            if (value.Length == 0 || value.Contains(@"\9") || key.StartsWith('*'))
                continue;
            if (value.EndsWith("!important", StringComparison.OrdinalIgnoreCase))
                value = value[..^10].TrimEnd() + "!important";
            else if (s.Get(key).EndsWith("!important"))
                continue;
            if (key is "flex" or "flex-flow" && !value.Contains("var(",StringComparison.OrdinalIgnoreCase) && !ExpandFlex(s, key, value)) continue;
            if (key == "font")
            {
                var words = ComputedValues.Split(value, ' ').ToArray();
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
                var tokens = ComputedValues.Split(value.Replace("!important", ""), ' ').ToArray();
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
                var parts = ComputedValues.Split(value.Replace("!important", ""), ' ').ToArray();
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
                var layers = ComputedValues.Split(raw, ',').ToArray();
                var first = layers.FirstOrDefault() ?? "";
                var parts = ComputedValues.Split(first, ' ').ToArray();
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
                else if (raw.TrimStart().StartsWith("var(", StringComparison.OrdinalIgnoreCase)) s["background-color"] = raw.Trim() + priority;
                continue;
            }
            if (key == "background-image" && value.StartsWith("linear-gradient("))
                key = "background-color";
            if (key is "margin" or "padding" or "inset")
            {
                var a = ComputedValues.Split(value.Replace("!important", ""), ' ').ToArray();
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
            Apply(Declarations(LibCss.Inline(n["style"])), 0, null, true);
        foreach (var k in s.Keys.ToArray())
        {
            if (s[k] == "inherit" || s[k] == "unset" && k is "color" or "font-size" or "text-align")
                s[k] = parent?.Get(k) ?? "";
            else if (s[k] is "initial" or "unset")
            {
                s.Remove(k);
                continue;
            }
            if (k.StartsWith("--") || !s[k].Contains("var(",StringComparison.OrdinalIgnoreCase))
                continue;
            s[k] = ComputedValues.Substitute(s, s[k]) ?? "";
            if (k is "flex" or "flex-flow" && s[k].Length != 0)
            {
                var expansion = new Style();
                if (ExpandFlex(expansion,k,s[k]))
                    foreach (var (name,value) in expansion)
                        if (scores.GetValueOrDefault(name,-1) < scores[k]) s[name] = value;
            }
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
