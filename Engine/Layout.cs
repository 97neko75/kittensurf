using System.Text.RegularExpressions;
using System.Globalization;
namespace Kit;

public readonly record struct ClipRect(float X, float Y, float W, float H)
{
    public bool Contains(float x, float y) => x >= X && y >= Y && x < X + W && y < Y + H;
    public ClipRect Intersect(ClipRect other)
    {
        float x = Math.Max(X, other.X), y = Math.Max(Y, other.Y);
        return new(x, y, Math.Max(0, Math.Min(X + W, other.X + other.W) - x),
            Math.Max(0, Math.Min(Y + H, other.Y + other.H) - y));
    }
}
public record Draw(Node Node, Style Style, float X, float Y, float W, float H, string? Text = null, string? Link = null, string? Image = null, bool Content = false);
public sealed partial class Layout(Css sheet, Func<string, Style, float> measure, Func<string, (int w, int h)>? imageSize = null)
{
    public List<Draw> Items { get; } = [];
    public Dictionary<string, float> Anchors { get; } = [];
    readonly Dictionary<int, Func<double, Frame>> motion = [];
    int fixedStart = int.MaxValue;
    public float ScrollOffset
    {
        get; set;
    }
    public bool Animated => motion.Count > 0;
    public (Draw item, float alpha) At(int i, double time)
    {
        var d = Items[i];
        if (i >= fixedStart)
            d = d with
            {
                Y = d.Y + ScrollOffset
            };
        if (!motion.TryGetValue(i, out var f))
            return (d, 1);
        var frame = f(time);
        return (d with
        {
            X = d.X + frame.X,
            Y = d.Y + frame.Y
        }, frame.Opacity);
    }
    // Consecutive display list ranges retain painting order, including overlapping boxes.
    const int Batch = 64;
    readonly List<(float min, float max)> bounds = [];
    void BuildIndex()
    {
        bounds.Clear();
        for (int first = 0; first < Items.Count; first += Batch)
        {
            float low = float.MaxValue, high = float.MinValue;
            for (int i = first; i < Math.Min(first + Batch, Items.Count); i++)
            {
                var d = Items[i];
                float pad = i >= fixedStart ? float.PositiveInfinity : motion.ContainsKey(i) ? 8192 : 0;
                low = Math.Min(low, d.Y - pad);
                high = Math.Max(high, d.Y + d.H + pad);
            }
            bounds.Add((low, high));
        }
    }
    ClipRect?[] clips = [];
    void BuildClips()
    {
        var boxes = new Dictionary<Node, ClipRect>();
        foreach (var d in Items)
            if (d.Text == null && d.Image == null && !d.Content &&
                (d.Style.Get("overflow") is "hidden" or "clip" or "auto" or "scroll" ||
                 d.Style.Get("overflow-x") is "hidden" or "clip" || d.Style.Get("overflow-y") is "hidden" or "clip"))
                boxes.TryAdd(d.Node, new(d.X, d.Y, d.W, d.H));
        clips = new ClipRect?[Items.Count];
        for (int i = 0; i < fixedStart; i++)
        {
            var d = Items[i];
            ClipRect? clip = null;
            for (Node? n = d.Text != null || d.Content || d.Image != null ? d.Node : d.Node.Parent; n != null; n = n.Parent)
                if (boxes.TryGetValue(n, out var rect))
                    clip = clip.HasValue ? clip.Value.Intersect(rect) : rect;
            clips[i] = clip;
        }
    }
    public ClipRect? Clip(int index) => index < clips.Length ? clips[index] : null;
    int[] paintOrder = [];
    int[] paintRank = [];
    void BuildPaintOrder()
    {
        var styles = new Dictionary<Node, Style>();
        var first = new Dictionary<Node, int>();
        for (int i = 0; i < Items.Count; i++)
        {
            styles.TryAdd(Items[i].Node, Items[i].Style);
            first.TryAdd(Items[i].Node, i);
        }
        var paths = new Dictionary<Node, (int z, int order)[]>();
        (int z, int order)[] Path(Node node)
        {
            if (paths.TryGetValue(node, out var cached)) return cached;
            var parent = node.Parent == null ? [] : Path(node.Parent);
            if (!styles.TryGetValue(node, out var st)) return paths[node] = parent;
            string position = st.Get("position");
            bool positioned = position is "relative" or "absolute" or "fixed" or "sticky";
            bool numeric = int.TryParse(st.Get("z-index"), out int z);
            bool context = positioned && numeric || position is "fixed" or "sticky"
                || float.TryParse(st.Get("opacity"), NumberStyles.Float, CultureInfo.InvariantCulture, out float opacity) && opacity < 1
                || st.Get("transform") is { Length: > 0 } transform && transform != "none";
            return paths[node] = context ? [..parent, (numeric ? z : 0, first[node])] : parent;
        }
        paintOrder = Enumerable.Range(0, Items.Count).ToArray();
        Array.Sort(paintOrder, (a, b) =>
        {
            var x = Path(Items[a].Node);
            var y = Path(Items[b].Node);
            int k = 0;
            while (k < x.Length && k < y.Length)
            {
                int cmp = x[k].z.CompareTo(y[k].z);
                if (cmp == 0) cmp = x[k].order.CompareTo(y[k].order);
                if (cmp != 0) return cmp;
                k++;
            }
            if (x.Length != y.Length)
            {
                if (k == x.Length) return y[k].z < 0 ? 1 : -1;
                return x[k].z < 0 ? -1 : 1;
            }
            return a.CompareTo(b);
        });
        paintRank = new int[Items.Count];
        for (int i = 0; i < paintOrder.Length; i++) paintRank[paintOrder[i]] = i;
    }
    public IEnumerable<int> Visible(float top, float bottom, double time)
    {
        var visible = new List<int>();
        for (int k = 0; k < bounds.Count; k++)
        {
            var (min, max) = bounds[k];
            if (top > max || bottom < min)
                continue;
            for (int i = k * Batch; i < Math.Min((k + 1) * Batch, Items.Count); i++)
            {
                var d = Items[i];
                if (motion.ContainsKey(i) || i >= fixedStart)
                    d = At(i, time).item;
                if (d.Y <= bottom && d.Y + d.H >= top)
                    visible.Add(i);
            }
        }
        visible.Sort((a,b) => paintRank[a].CompareTo(paintRank[b]));
        foreach (int i in visible) yield return i;
    }
    public Draw? Pick(float x, float y, double time, bool links = false)
    {
        for (int rank = paintOrder.Length - 1; rank >= 0; rank--)
        {
            int i = paintOrder[rank];
            var (min, max) = bounds[i / Batch];
            if (y < min || y > max)
                continue;
            var (d, a) = At(i, time);
            if (Clip(i) is { } clip && !clip.Contains(x, y)) continue;
            if (a > 0 && d.Style.Get("pointer-events") != "none" && (!links || d.Link != null) && x >= d.X && y >= d.Y && x < d.X + d.W && y < d.Y + d.H)
                return d;
        }
        return null;
    }
    public float Height
    {
        get; private set;
    }
    static readonly Regex Words = new(@"[\r\n]|[^\S\r\n]+|[a-zA-Z0-9_]+|[\uD800-\uDBFF][\uDC00-\uDFFF]|.", RegexOptions.NonBacktracking);
    public void Run(Node root, float width, float height = 768)
    {
        sheet.Viewport = width;
        sheet.ViewportHeight = Math.Max(1, height);
        Items.Clear();
        motion.Clear();
        flexHeights.Clear();
        Anchors.Clear();
        viewport = new();
        var absolute = new List<Positioned>();
        Height = Block(root, sheet.Compute(root, null), 0, 0, Math.Max(1, width), null, sheet.ViewportHeight, absolute);
        Place(absolute, 0, 0, width, height);
        fixedStart = Items.Count;
        Place(viewport, 0, 0, width, height);
        foreach (var d in Items.Take(fixedStart))
        {
            if (d.Node["id"] != "")
                Anchors[d.Node["id"]] = d.Y;
            Height = Math.Max(Height, d.Y + d.H);
        }
        if (Items.Any(d => d.Node.Tag == "html" && d.Style.Get("overflow") == "hidden"))
            Height = Math.Min(height, Height);
        BuildIndex();
        BuildClips();
        BuildPaintOrder();
    }
    public Draw? Hit(float x, float y) => Pick(x, y, 0, true);
    record Positioned(Node Node, Style Style, float X, float Y, string? Link);
    List<Positioned> viewport = [];
    static bool Floating(Style s) => s.Get("position") is "absolute" or "fixed";
    void Move(int first, int end, float dx, float dy)
    {
        if (dx == 0 && dy == 0)
            return;
        for (int i = first; i < end; i++)
            Items[i] = Items[i] with
            {
                X = Items[i].X + dx,
                Y = Items[i].Y + dy
            };
    }
    void Place(List<Positioned> pending, float x, float y, float w, float h)
    {
        // Descendant positioned boxes are queued on their nearest containing block.
        for (int i = 0; i < pending.Count; i++)
        {
            var p = pending[i];
            var st = p.Style;
            bool Has(string key) => st.Get(key) is not ("" or "auto");
            float left = st.Offset("left", w), right = st.Offset("right", w), top = st.Offset("top", h), bottom = st.Offset("bottom", h);
            float bx = Has("left") ? x + left : Has("right") ? x : p.X;
            float by = Has("top") ? y + top : Has("bottom") ? y : p.Y;
            int first = Items.Count;
            float avail = Math.Max(1, w - left - right);
            if (st.Get("width") == "fit-content" && p.Node.Children.FirstOrDefault(n => n.Tag != "#") is { } main)
            {
                float fit = sheet.Compute(main, st).Px("width", avail, avail);
                st["width"] = Math.Min(fit, avail).ToString(CultureInfo.InvariantCulture) + "px";
            }
            if (!Has("width") && Has("left") != Has("right"))
                avail = Intrinsic(p.Node, st, avail);
            float occupied = Block(p.Node, st, bx, by, avail, p.Link, h, pending);
            if (Items.Count == first)
                continue;
            float dx = !Has("left") && Has("right") ? w - right - Items[first].W - st.Offset("margin-right", w) : 0;
            float dy = !Has("top") && Has("bottom") ? h - bottom - occupied : 0;
            Move(first, Items.Count, dx, dy);
        }
    }
    static float Border(Style s, float available) => BorderSpec.Get(s, "left").Pixels(available, s.Size);
    float Intrinsic(Node n, Style st, float limit)
    {
        float extra = st.Px("padding-left", limit) + st.Px("padding-right", limit) + 2 * Border(st, limit);
        float width = st.Px("width", limit);
        if (width > 0)
            return Math.Min(limit, width + (st.Get("box-sizing") == "border-box" ? 0 : extra));
        if (Forms.Field(n))
            return Math.Min(limit, Forms.Kind(n) is "submit" or "button" or "reset" ? measure(Forms.Caption(n), st) + 24 : 200);
        float content = 0;
        foreach (var child in n.Children.Take(128))
        {
            if (child.Tag == "#")
            {
                var t = child.Data.Trim();
                if (t != "")
                    content += measure(t[..Math.Min(120, t.Length)], st);
            }
            else
            {
                var cs = sheet.Compute(child, st);
                if (cs.Get("display") == "none" || Floating(cs))
                    continue;
                var text = string.Concat(child.Tree().Where(v => v.Tag == "#").Take(16).Select(v => v.Data[..Math.Min(v.Data.Length, 120)])).Trim();
                content += cs.Px("width", limit, Forms.Field(child) ? 200 : measure(text[..Math.Min(120, text.Length)], cs)) + cs.Px("margin-left", limit) + cs.Px("margin-right", limit);
            }
            if (content >= limit)
                return limit;
        }
        return Math.Clamp(content + extra + 1, 1, limit);
    }
    float Block(Node node, Style s, float x, float y, float available, string? link, float basis, List<Positioned> container)
    {
        if (s.Get("display") == "none" || s.Get("visibility") == "hidden")
            return 0;
        if (node.Tag == "a")
            link = node["href"];
        float P(string key) => key.StartsWith("margin") ? s.Offset(key, available) : s.Px(key, available);
        float left = P("margin-left"), right = P("margin-right"), top = P("margin-top");
        float border = Border(s, available);
        float br = BorderSpec.Get(s, "right").Pixels(available, s.Size);
        float bt = BorderSpec.Get(s, "top").Pixels(available, s.Size);
        float bb = BorderSpec.Get(s, "bottom").Pixels(available, s.Size);
        float pl = P("padding-left") + border, pr = P("padding-right") + br, pt = P("padding-top") + bt;
        bool boxed = s.Get("box-sizing") == "border-box";
        float vertical = pt + P("padding-bottom") + bb;
        float w = Math.Max(0, Math.Min(available - left - right, Math.Max(P("min-width"), Math.Min(s.Px("width", available, available), s.Px("max-width", available, available))) + (boxed ? 0 : pl + pr)));
        if (s.Get("margin-left") == "auto")
            left = Math.Max(0, (available - w - right) / (s.Get("margin-right") == "auto" ? 2 : 1));
        x += left;
        y += top;
        if (s.Get("position") == "relative")
        {
            x += s.ContainsKey("left") ? s.Offset("left", available) : -s.Offset("right", available);
            y += s.ContainsKey("top") ? s.Offset("top", basis) : -s.Offset("bottom", basis);
        }
        var pending = s.Get("position") is "relative" or "absolute" or "fixed" or "sticky" ? new List<Positioned>() : container;
        float minHeight = s.Px("min-height", basis), maxHeight = Math.Max(minHeight, s.Px("max-height", basis, 8192));
        bool defined = s.Get("height") is not ("" or "auto" or "fit-content") && (!s.Get("height").EndsWith('%') || basis > 0);
        float desired = Math.Clamp(s.Px("height", basis), minHeight, maxHeight);
        if (!defined && s.Get("aspect-ratio") is { Length: > 0 } ratio)
        {
            var pair = ratio.Replace("auto", "").Split('/', StringSplitOptions.TrimEntries);
            float num = Style.Length(pair[0], 1, 1, 0), den = pair.Length > 1 ? Style.Length(pair[1], 1, 1, 0) : 1;
            if (num > 0 && den > 0)
                minHeight = Math.Max(minHeight, Math.Min(maxHeight, Math.Max(1, boxed ? w : w - pl - pr) * den / num));
        }
        float childBasis = node.Tag == "root" ? basis : defined ? Math.Max(0, desired - (boxed ? vertical : 0)) : 0;
        int bg = Items.Count;
        Items.Add(new(node, s, x, y, w, 0, null, link));
        if (node.Tag is "img" or "svg" or "canvas")
        {
            float naturalWidth, naturalHeight;
            if (node.Tag == "img")
            {
                var size = imageSize?.Invoke(node.ImageSource) ?? (0, 0);
                if (size.Item1 == 0 || size.Item2 == 0)
                {
                    naturalWidth = Math.Max(1, measure(node["alt"], s));
                    naturalHeight = s.Size * 1.48f;
                }
                else (naturalWidth, naturalHeight) = size;
            }
            else if (node.Tag == "svg")
            {
                var box = VectorArt.Box(node);
                naturalWidth = box.Width;
                naturalHeight = box.Height;
            }
            else
            {
                naturalWidth = Style.Length(node["width"], available, s.Size, 300);
                naturalHeight = Style.Length(node["height"], basis, s.Size, 150);
            }
            float intrinsicRatio = naturalWidth / Math.Max(1, naturalHeight);
            float attrWidth = Style.Length(node["width"], available, s.Size, naturalWidth);
            float attrHeight = Style.Length(node["height"], basis, s.Size, naturalHeight);
            bool specifiedWidth = s.Get("width") is not ("" or "auto");
            bool specifiedHeight = s.Get("height") is not ("" or "auto");
            float contentWidth = specifiedWidth ? Math.Max(0, w - (boxed ? pl + pr : 0)) :
                node["width"] != "" ? attrWidth :
                specifiedHeight || node["height"] != "" ? (specifiedHeight ? Math.Max(0, desired - (boxed ? vertical : 0)) : attrHeight) * intrinsicRatio : naturalWidth;
            float contentHeight = specifiedHeight ? Math.Max(0, desired - (boxed ? vertical : 0)) :
                node["height"] != "" ? attrHeight : contentWidth / Math.Max(.001f, intrinsicRatio);
            if (!specifiedWidth && !specifiedHeight && contentWidth > Math.Max(1, available - left - right - pl - pr))
            {
                float scale = Math.Max(1, available - left - right - pl - pr) / contentWidth;
                contentWidth *= scale;
                contentHeight *= scale;
            }
            float minW = s.Px("min-width", available), maxW = s.Px("max-width", available, 8192);
            float minH = s.Px("min-height", basis), maxH = s.Px("max-height", basis, 8192);
            contentWidth = Math.Clamp(contentWidth, Math.Min(minW, maxW), Math.Max(minW, maxW));
            contentHeight = Math.Clamp(contentHeight, Math.Min(minH, maxH), Math.Max(minH, maxH));
            float outerWidth = contentWidth + pl + pr, outerHeight = contentHeight + vertical;
            Items[bg] = Items[bg] with { W = outerWidth, H = outerHeight };
            if (node.Tag == "img" && (imageSize?.Invoke(node.ImageSource).w ?? 0) == 0)
                Items.Add(new(node, s, x + pl, y + pt, contentWidth, contentHeight, node["alt"], link));
            else
                Items.Add(new(node, s, x + pl, y + pt, contentWidth, contentHeight, null, link, node.Tag == "img" ? node.ImageSource : null, true));
            return top + outerHeight + P("margin-bottom");
        }
        if (Forms.Field(node))
        {
            float fieldHeight = Math.Max(24, desired + (boxed ? 0 : vertical));
            Items[bg] = Items[bg] with
            {
                H = fieldHeight
            };
            return top + fieldHeight + P("margin-bottom");
        }
        float start = x + pl, inner = Math.Max(1, w - pl - pr), cy = y + pt, cx = start, lh = 0;
        List<Draw> line = [];
        List<(int first, int end)> boxes = [];
        int maxLines = int.TryParse(s.Get("-webkit-line-clamp"), out int clamp) && clamp > 0 ? clamp : int.MaxValue;
        int lineNumber = 0;
        bool space = false;
        void Flush(bool force = false)
        {
            if (line.Count > 0 || boxes.Count > 0 || force)
                lineNumber++;
            float spare = Math.Max(0, inner - (cx - start));
            float dx = s.Get("text-align") switch
            {
                "center" => spare / 2,
                "right" => spare,
                _ => 0
            };
            foreach (var range in boxes)
                Move(range.first, range.end, dx, 0);
            boxes.Clear();
            foreach (var d in line)
                Items.Add(d with
                {
                    X = d.X + dx,
                    Y = cy + (lh - d.H) / 2
                });
            cy += lh == 0 && force ? s.Size * 1.45f : lh;
            line.Clear();
            lh = 0;
            cx = start;
            space = false;
        }
        void Put(Node n, Style style, string? t, string? href, float width, float height, string? img = null, bool content = false)
        {
            float gap = space && (line.Count > 0 || boxes.Count > 0) ? measure(" ", style) : 0;
            if (style.Get("white-space") is not ("pre" or "nowrap") && cx - start + width + gap > inner + .001f && (line.Count > 0 || boxes.Count > 0))
            {
                Flush();
                gap = 0;
            }
            if (lineNumber >= maxLines)
                return;
            cx += gap;
            space = false;
            if (Items.Count + line.Count >= 100000)
                throw new InvalidDataException("排版内容过多");
            line.Add(new(n, style, cx, cy, width, height, t, href, img, content));
            lh = Math.Max(lh, height);
            cx += width;
        }
        void Text(Node n, string str, Style st, string? href)
        {
            float h = st.Get("line-height").EndsWith("px") || st.Get("line-height").EndsWith("em") || st.Get("line-height").EndsWith("%") ? st.Px("line-height", st.Size) : st.Size * st.Px("line-height", inner, 1.48f);
            h = Math.Clamp(h, st.Size, 512);
            foreach (Match match in Words.Matches(str))
            {
                if (lineNumber >= maxLines)
                    break;
                var word = match.Value;
                if (char.IsWhiteSpace(word[0]) && word != "\u00a0")
                {
                    if (st.Get("white-space") is not ("pre" or "pre-wrap"))
                    {
                        space = true;
                        continue;
                    }
                    if (word == "\r")
                        continue;
                    if (word == "\n")
                    {
                        Flush(true);
                        continue;
                    }
                    word = word.Replace("\t", "    ");
                }
                if (st.Get("text-transform") == "uppercase")
                    word = word.ToUpperInvariant();
                if (st.Get("text-transform") == "lowercase")
                    word = word.ToLowerInvariant();
                var width = word.Length > 512 ? float.MaxValue : measure(word, st);
                if (width > inner + .001f && word.Length > 1 && (word.Length > 512 || st.Get("white-space") is not ("pre" or "nowrap")))
                {
                    var it = StringInfo.GetTextElementEnumerator(word);
                    while (it.MoveNext())
                    {
                        var part = it.GetTextElement();
                        Put(n, st, part, href, measure(part, st), h);
                    }
                }
                else
                    Put(n, st, word, href, width, h);
            }
        }
        void Generated(Node n, Style style, string? href, string pseudo)
        {
            if (sheet.Content(n, style, pseudo) is not { } result)
                return;
            bool block = result.style.Get("display") == "block";
            if (block)
                Flush();
            Text(n, result.text, result.style, href);
            if (block)
                Flush();
        }
        void Visit(Node n, Style parent, string? href)
        {
            if (n.Tag == "#")
            {
                Text(n, n.Data, parent, href);
                return;
            }
            var st = sheet.Compute(n, parent);
            if (st.Get("display") == "none" || st.Get("visibility") == "hidden")
                return;
            if (st.Get("display") == "contents")
            {
                Generated(n, st, href, "before");
                foreach (var child in n.Children) Visit(child, st, href);
                Generated(n, st, href, "after");
                return;
            }
            if (n["id"] != "")
                Anchors.TryAdd(n["id"], cy);
            if (n.Tag == "a")
                href = n["href"];
            if (Floating(st) && n.Tag is not ("img" or "svg"))
            {
                (st.Get("position") == "fixed" ? viewport : pending).Add(new(n, st, cx, cy, href));
                return;
            }
            if (n.Tag == "br")
            {
                Flush(true);
                return;
            }
            if (n.Tag is "canvas" or "svg")
            {
                float cw = Style.Length(n["width"], inner, 16, 300), ch = Style.Length(n["height"], inner, 16, 150);
                if (n.Tag == "svg")
                {
                    var box = VectorArt.Box(n);
                    cw = Style.Length(n["width"], inner, st.Size, box.Width);
                    ch = Style.Length(n["height"], inner, st.Size, cw * box.Height / box.Width);
                }
                float actual = Math.Min(inner, st.Px("width", inner, cw));
                if (st.Get("display") == "block")
                    Flush();
                Put(n, st, null, href, actual, st.Px("height", inner, actual * ch / Math.Max(1, cw)), content: true);
                if (st.Get("display") == "block")
                    Flush();
                return;
            }
            if (n.Tag == "img")
            {
                var size = imageSize?.Invoke(n.ImageSource) ?? (0, 0);
                if (size.Item1 == 0)
                {
                    Text(n, n["alt"], st, href);
                    return;
                }
                float iw = Math.Min(inner, st.Px("width", inner, Style.Length(n["width"], inner, 16, size.Item1)));
                float natural = Style.Length(n["height"], childBasis, 16, iw * size.Item2 / size.Item1);
                float ih = st.Get("height").EndsWith('%') && childBasis <= 0 ? natural : st.Px("height", childBasis, natural);
                if (st.Get("display") == "block")
                    Flush();
                Put(n, st, null, href, iw, Math.Min(4096, ih), n.ImageSource);
                if (st.Get("display") == "block")
                    Flush();
                return;
            }
            if (st.Get("display") is "inline-block" or "inline-flex" or "inline-grid" || st.Get("float") == "left")
            {
                float width = Intrinsic(n, st, inner) + st.Offset("margin-left", inner) + st.Offset("margin-right", inner);
                float gap = space && cx > start ? measure(" ", st) : 0;
                if (cx > start && cx + gap + width > start + inner + 0.1f && s.Get("white-space") != "nowrap")
                {
                    Flush();
                    gap = 0;
                }
                cx += gap;
                space = false;
                int first = Items.Count;
                float used = Block(n, st, cx, cy, Math.Max(1, width), href, childBasis, pending);
                boxes.Add((first, Items.Count));
                lh = Math.Max(lh, used);
                cx += width;
                return;
            }
            if (!Forms.Field(n) && st.Get("display") == "inline" && st.Get("position") != "relative")
            {
                Generated(n, st, href, "before");
                foreach (var c in n.Children)
                    Visit(c, st, href);
                Generated(n, st, href, "after");
                return;
            }
            Flush();
            cy += Block(n, st, start, cy, inner, href, childBasis, pending);
        }
        Generated(node, s, link, "before");
        if (node.Tag == "summary" && node.Parent?.Tag == "details")
            Text(node, node.Parent.Attr.ContainsKey("open") ? "▾ " : "▸ ", s, link);
        if (node.Tag == "li" && s.Get("list-style-type") != "none" && s.Get("display") is "block" or "list-item")
        {
            if (node.Parent?.Tag == "ol")
            {
                int initial = int.TryParse(node.Parent["start"], out var first) ? first : 1;
                int number = initial + node.Parent.Children.TakeWhile(n => n != node).Count(n => n.Tag == "li");
                Text(node, number + ". ", s, link);
            }
            else
                Text(node, "• ", s, link);
        }
        if (node.Tag == "table" && s.Get("display") is "table" or "inline-table")
            cy += Table(node, s, start, cy, inner, link, childBasis, pending);
        else if (node.Tag == "details" && !node.Attr.ContainsKey("open"))
        {
            if (node.Children.FirstOrDefault(c => c.Tag == "summary") is { } summary)
                Visit(summary, s, link);
        }
        else if (s.Get("display") is "flex" or "inline-flex")
            cy += Flex(node, s, start, cy, inner, link, childBasis, pending);
        else if (s.Get("display") is "grid" or "inline-grid")
        {
            var all = FormattingChildren(node, s).Where(c => c.st.Get("display") != "none" && c.st.Get("visibility") != "hidden").ToArray();
            foreach (var (n, st) in all.Where(c => Floating(c.st)))
                (st.Get("position") == "fixed" ? viewport : pending).Add(new(n, st, start, cy, link));
            var children = all.Where(c => !Floating(c.st)).OrderBy(c => int.TryParse(c.st.Get("order"), out int order) ? order : 0).ToArray();
            bool column = s.Get("display") is "flex" or "inline-flex" && s.Get("flex-direction") is "column" or "column-reverse";
            if (s.Get("flex-direction") is "row-reverse" or "column-reverse")
                Array.Reverse(children);
            if (s.Get("display") is "flex" or "inline-flex" && children.Any(c => c.st.ContainsKey("flex") || c.st.ContainsKey("flex-grow")))
                foreach (var (n, st) in children)
                    if (!st.ContainsKey("width") && !st.ContainsKey("flex") && !st.ContainsKey("flex-grow"))
                        st["flex-basis"] = Math.Clamp(Intrinsic(n, st, inner), 1, inner).ToString(CultureInfo.InvariantCulture) + "px";
            var cells = column ? children.Select((c, i) => new Tracks.Cell(i, i, 0, inner)) : Tracks.Place(s, children.Select(c => c.st).ToArray(), inner);
            float rowGap = s.Px("row-gap", inner, P("gap"));
            var placements = cells.ToArray();
            if (column)
            {
                var spans = new List<(int first, int end, float height, float grow, float shrink, Style style)>();
                foreach (var (n, st) in children)
                {
                    var item = new Style { Variables = st.Variables };
                    foreach (var pair in st)
                        item[pair.Key] = pair.Value;
                    string align = st.Get("align-self", s.Get("align-items", "stretch"));
                    if (align is "center" or "end" or "flex-end" && st.ContainsKey("width"))
                    {
                        item["margin-left"] = "auto";
                        if (align == "center")
                            item["margin-right"] = "auto";
                    }
                    else if (!st.ContainsKey("width") && align != "stretch")
                        item["width"] = Intrinsic(n, st, inner).ToString(CultureInfo.InvariantCulture) + "px";
                    int first = Items.Count;
                    float h = Block(n, item, start, cy, inner, link, childBasis, pending);
                    var flex = st.Get("flex").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    float grow = float.TryParse(st.Get("flex-grow", flex.FirstOrDefault() ?? "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out var g) && float.IsFinite(g) ? Math.Max(0, g) : 0;
                    float shrink = float.TryParse(st.Get("flex-shrink", flex.ElementAtOrDefault(1) ?? "1"), NumberStyles.Float, CultureInfo.InvariantCulture, out var sh) && float.IsFinite(sh) ? Math.Max(0, sh) : 1;
                    spans.Add((first, Items.Count, h, grow, shrink * h, st));
                }
                float gap = s.Px("row-gap", inner, P("gap"));
                float natural = spans.Sum(p => p.height) + gap * Math.Max(0, spans.Count - 1);
                float free = childBasis > 0 ? childBasis - natural : 0;
                float grows = spans.Sum(p => p.grow), shrinks = spans.Sum(p => p.shrink);
                float spare = free > 0 && grows == 0 ? free : 0;
                int count = spans.Count;
                string justify = s.Get("justify-content");
                float extra = justify switch
                {
                    "space-between" when count > 1 => spare / (count - 1),
                    "space-around" when count > 0 => spare / count,
                    "space-evenly" => spare / (count + 1),
                    _ => 0
                };
                float offset = justify switch
                {
                    "center" => spare / 2,
                    "end" or "flex-end" => spare,
                    "space-around" => extra / 2,
                    "space-evenly" => extra,
                    _ => 0
                };
                foreach (var part in spans)
                {
                    float delta = free > 0 && grows > 0 ? free * part.grow / grows : free < 0 && shrinks > 0 ? Math.Max(-part.height, free * part.shrink / shrinks) : 0;
                    for (int k = part.first; k < part.end; k++)
                        Items[k] = Items[k] with
                        {
                            Y = Items[k].Y + offset
                        };
                    if (part.first < part.end)
                        Items[part.first] = Items[part.first] with
                        {
                            H = Math.Max(0, Items[part.first].H + delta)
                        };
                    offset += part.height + delta + gap + extra;
                }
                cy += childBasis > 0 ? Math.Max(natural, childBasis) : natural;
            }
            else
            if (placements.Length > 0)
            {
                int count = placements.Max(c => c.Row + c.RowSpan);
                var rowTracks = Tracks.GridRows(s, count, childBasis);
                float[] heights = rowTracks.Select(track => track.Min).ToArray();
                var ranges = new List<(Tracks.Cell cell, int first, int end, float height, Style style)>();
                foreach (var cell in placements)
                {
                    var (n, st) = children[cell.Index];
                    int first = Items.Count;
                    var itemStyle = new Style { Variables = st.Variables };
                    foreach (var pair in st) itemStyle[pair.Key] = pair.Value;
                    if (st.ContainsKey("width"))
                    {
                        var justify = st.Get("justify-self", s.Get("justify-items"));
                        if (justify is "center" or "end") itemStyle["margin-left"] = "auto";
                        if (justify == "center") itemStyle["margin-right"] = "auto";
                    }
                    float h = Block(n, itemStyle, start + cell.X, cy, cell.Width, link, childBasis, pending);
                    ranges.Add((cell, first, Items.Count, h, st));
                    if (cell.RowSpan == 1)
                        heights[cell.Row] = Math.Max(heights[cell.Row], Math.Min(rowTracks[cell.Row].Max, h));
                }
                foreach (var part in ranges.Where(p => p.cell.RowSpan > 1).OrderBy(p => p.cell.RowSpan))
                {
                    var cell = part.cell;
                    float allocated = rowGap * (cell.RowSpan - 1);
                    for (int r = cell.Row; r < cell.Row + cell.RowSpan; r++)
                        allocated += heights[r];
                    float extra = Math.Max(0, part.height - allocated);
                    var flexible = Enumerable.Range(cell.Row, cell.RowSpan).Where(r => heights[r] < rowTracks[r].Max).ToList();
                    while (extra > .001f && flexible.Count > 0)
                    {
                        float share = extra / flexible.Count;
                        float used = 0;
                        foreach (int r in flexible)
                        {
                            float increase = Math.Min(share, rowTracks[r].Max - heights[r]);
                            heights[r] += increase; used += increase;
                        }
                        if (used < .001f) break;
                        extra -= used;
                        flexible.RemoveAll(r => heights[r] >= rowTracks[r].Max);
                    }
                }
                if (childBasis > 0)
                {
                    // Resolve fractional rows after their minimum contributions are known.
                    float availableRows = Math.Max(0, childBasis - rowGap * (count - 1));
                    var flexible = Enumerable.Range(0, count).Where(r => rowTracks[r].Flex > 0).ToList();
                    float remaining = availableRows - Enumerable.Range(0, count).Where(r => rowTracks[r].Flex == 0).Sum(r => heights[r]);
                    while (flexible.Count > 0)
                    {
                        float fraction = Math.Max(0, remaining) / Math.Max(1, flexible.Sum(r => rowTracks[r].Flex));
                        var frozen = flexible.Where(r => heights[r] > fraction * rowTracks[r].Flex).ToArray();
                        if (frozen.Length == 0)
                        {
                            foreach (int r in flexible) heights[r] = Math.Min(rowTracks[r].Max, fraction * rowTracks[r].Flex);
                            break;
                        }
                        foreach (int r in frozen) { remaining -= heights[r]; flexible.Remove(r); }
                    }
                }
                float[] offsets = new float[count + 1];
                for (int r = 0; r < count; r++)
                    offsets[r + 1] = offsets[r] + heights[r] + rowGap;
                foreach (var part in ranges)
                {
                    var cell = part.cell;
                    float cellHeight = offsets[cell.Row + cell.RowSpan] - offsets[cell.Row] - rowGap;
                    float spare = Math.Max(0, cellHeight - part.height);
                    string align = part.style.Get("align-self", s.Get("align-items", "stretch"));
                    float shift = offsets[cell.Row] + (align == "center" ? spare / 2 : align is "end" or "flex-end" ? spare : 0);
                    for (int k = part.first; k < part.end; k++)
                        Items[k] = Items[k] with
                        {
                            Y = Items[k].Y + shift
                        };
                    if (align == "stretch" && !part.style.ContainsKey("height") && part.first < part.end)
                        Items[part.first] = Items[part.first] with
                        {
                            H = Items[part.first].H + spare
                        };
                }
                cy += Math.Max(0, offsets[count] - rowGap);
            }
            else
                foreach (var row in cells.GroupBy(c => c.Row))
                {
                    if (row.Key > 0)
                        cy += rowGap;
                    var ranges = new List<(int first, int end, float h, Style style)>();
                    float rowHeight = s.Get("display") is "grid" or "inline-grid" ? s.Px("grid-auto-rows", childBasis) : !column && s.Get("display") is "flex" or "inline-flex" && s.Get("flex-wrap") != "wrap" ? childBasis : 0;
                    foreach (var cell in row)
                    {
                        var (n, st) = children[cell.Index];
                        int first = Items.Count;
                        var itemStyle = new Style { Variables = st.Variables };
                        foreach (var pair in st)
                            itemStyle[pair.Key] = pair.Value;
                        if (!column && s.Get("display") is "flex" or "inline-flex")
                            itemStyle.Remove("width");
                        if (s.Get("display") is "grid" or "inline-grid" && st.ContainsKey("width"))
                        {
                            var place = st.Get("justify-self", s.Get("justify-items"));
                            if (place is "center" or "end")
                                itemStyle["margin-left"] = "auto";
                            if (place == "center")
                                itemStyle["margin-right"] = "auto";
                        }
                        if (column && st.Get("width") != "" && st.Get("align-self", s.Get("align-items")) is "center" or "end" or "flex-end")
                        {
                            itemStyle["margin-left"] = "auto";
                            if (st.Get("align-self", s.Get("align-items")) == "center")
                                itemStyle["margin-right"] = "auto";
                        }
                        float h = Block(n, itemStyle, start + cell.X, cy, cell.Width, link, childBasis, pending);
                        ranges.Add((first, Items.Count, h, st));
                        rowHeight = Math.Max(rowHeight, h);
                    }
                    foreach (var part in ranges)
                    {
                        float spare = rowHeight - part.h;
                        string align = part.style.Get("align-self", s.Get("align-items", "stretch"));
                        if (align == "stretch" && !part.style.ContainsKey("height") && part.first < part.end)
                            Items[part.first] = Items[part.first] with
                            {
                                H = Items[part.first].H + spare
                            };
                        float dy = align switch
                        {
                            "center" => spare / 2,
                            "end" or "flex-end" => spare,
                            _ => 0
                        };
                        if (dy > 0)
                            for (int k = part.first; k < part.end; k++)
                                Items[k] = Items[k] with
                                {
                                    Y = Items[k].Y + dy
                                };
                    }
                    cy += rowHeight;
                }
        }
        else
            foreach (var n in node.Children)
                Visit(n, s, link);
        Generated(node, s, link, "after");
        Flush();
        float height = defined ? desired + (boxed ? 0 : vertical) : Math.Clamp(cy - y - pt + vertical, minHeight + (boxed ? 0 : vertical), maxHeight + (boxed ? 0 : vertical));
        height = Math.Max(vertical, height);
        if (pending != container)
            Place(pending, x + border, y + border, Math.Max(1, w - 2 * border), Math.Max(0, height - 2 * border));
        Items[bg] = Items[bg] with
        {
            H = height
        };
        if (sheet.Animations.Bind(s.Get("animation")) is { } sample)
            for (int k = bg; k < Items.Count; k++)
                motion.TryAdd(k, sample);
        return top + height + P("margin-bottom");
    }
}
