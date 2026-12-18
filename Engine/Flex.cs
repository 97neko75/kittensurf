using System.Globalization;

namespace Kit;

public sealed partial class Layout
{
    static Style CopyStyle(Style source)
    {
        var result = new Style { Variables = source.Variables };
        foreach (var pair in source) result[pair.Key] = pair.Value;
        return result;
    }

    // Anonymous flex and grid items contain consecutive text nodes. Whitespace
    // between element children does not generate an item.
    (Node n, Style st)[] FormattingChildren(Node parent, Style style)
    {
        List<(Node, Style)> result = [];
        List<Node> text = [];
        void FlushText()
        {
            if (text.Any(n => !string.IsNullOrWhiteSpace(n.Data)))
            {
                var anonymous = new Node("anonymous");
                anonymous.Children.AddRange(text);
                var inherited = new Style { Variables = style };
                foreach (string key in new[] { "direction", "color", "font-size", "font-weight", "font-style",
                    "font-family", "text-decoration", "text-align", "white-space", "line-height",
                    "text-transform", "visibility", "pointer-events", "list-style-type" })
                    if (style.ContainsKey(key)) inherited[key] = style[key];
                inherited["display"] = "block";
                result.Add((anonymous, inherited));
            }
            text.Clear();
        }
        foreach (var child in parent.Children)
        {
            if (child.Tag == "#") { text.Add(child); continue; }
            FlushText();
            if (!child.Element) continue;
            var st = sheet.Compute(child, style);
            if (st.Get("display") != "none") result.Add((child, st));
        }
        FlushText();
        return result.ToArray();
    }

    float ContentWidth(Node n, Style s, float limit, bool minimum)
    {
        if (n.Tag == "#")
        {
            var words = System.Text.RegularExpressions.Regex.Split(n.Data, @"\s+");
            if (minimum) return words.Select(w => measure(w, s)).DefaultIfEmpty(0).Max();
            return measure(System.Text.RegularExpressions.Regex.Replace(n.Data, @"\s+", " "), s);
        }
        if (n.Tag == "img") return (imageSize?.Invoke(n["src"]) ?? (0, 0)).Item1 is > 0 and var w ? w : measure(n["alt"], s);
        if (n.Tag == "svg") return VectorArt.Box(n).Width;
        if (n.Tag == "canvas") return Style.Length(n["width"], limit, s.Size, 300);
        if (Forms.Field(n)) return Forms.Kind(n) is "submit" or "button" or "reset" ? measure(Forms.Caption(n), s) + 24 : 200;
        float line = 0, longest = 0;
        foreach (var child in n.Children.Take(256))
        {
            var cs = child.Tag == "#" ? s : sheet.Compute(child, s);
            if (cs.Get("display") == "none" || Floating(cs)) continue;
            float width = child.Tag != "#" && cs.Get("width") is not ("" or "auto") && !(minimum && cs.Get("width").EndsWith('%'))
                ? cs.Px("width", limit) : ContentWidth(child, cs, limit, minimum);
            bool block = child.Tag != "#" && cs.Get("display") is "block" or "flex" or "grid" or "table";
            if (block) { longest = Math.Max(longest, Math.Max(line, width)); line = 0; }
            else { line += width; longest = Math.Max(longest, minimum ? width : line); }
            if (longest >= limit) return limit;
        }
        return Math.Min(limit, Math.Max(longest, line));
    }

    sealed class FlexItem(Node node, Style style)
    {
        public Node Node = node;
        public Style Style = style;
        // Main sizes use border-box pixels, excluding margins.
        public float FlexBaseSize, MinMainSize, MaxMainSize = float.PositiveInfinity;
        public float MainPaddingAndBorder;
        public float InnerFlexBaseSize => FlexBaseSize - MainPaddingAndBorder;
        public float HypotheticalMainSize => Math.Clamp(FlexBaseSize, MinMainSize, MaxMainSize);
        public float OuterHypotheticalMainSize => Before + HypotheticalMainSize + After;
        public float TargetMainSize;
        public bool Frozen;
        public float Before, After, CrossBefore, CrossAfter, Grow, Shrink = 1;
        public bool AutoBefore, AutoAfter, CrossAutoBefore, CrossAutoAfter;
        public int First, End;
        public float HypotheticalCrossSize, UsedCrossSize;
    }

    static float Factor(string text, float fallback) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float n) && float.IsFinite(n)
            ? Math.Clamp(n, 0, 10000) : fallback;

    // Distribute free space while freezing items that reach their min/max.
    static void ResolveFlex(List<FlexItem> line, float available)
    {
        foreach (var item in line)
        {
            item.Frozen = false;
            item.TargetMainSize = item.HypotheticalMainSize;
        }
        bool growing = line.Sum(i => i.TargetMainSize + i.Before + i.After) < available;
        for (int pass = 0; pass <= line.Count; pass++)
        {
            float free = available - line.Sum(i => (i.Frozen ? i.TargetMainSize : i.FlexBaseSize) + i.Before + i.After);
            var active = line.Where(i => !i.Frozen).ToArray();
            float weight = active.Sum(i => growing ? i.Grow : i.Shrink * i.FlexBaseSize);
            if (active.Length == 0 || weight <= 0) break;
            float factor = active.Sum(i => growing ? i.Grow : i.Shrink);
            if (factor < 1) free *= factor;
            bool clamped = false;
            foreach (var item in active)
            {
                float proposed = item.FlexBaseSize + free * (growing ? item.Grow : item.Shrink * item.FlexBaseSize) / weight;
                item.TargetMainSize = Math.Clamp(proposed, item.MinMainSize, item.MaxMainSize);
                if (Math.Abs(item.TargetMainSize - proposed) > .01f) { item.Frozen = true; clamped = true; }
            }
            if (!clamped) break;
        }
    }

    float Flex(Node node, Style parent, float x, float y, float width, string? link, float height, List<Positioned> pending)
    {
        string direction = parent.Get("flex-direction", "row");
        bool column = direction.StartsWith("column", StringComparison.Ordinal);
        bool reverse = direction.EndsWith("reverse", StringComparison.Ordinal);
        bool wrapReverse = parent.Get("flex-wrap") == "wrap-reverse";
        bool wrap = parent.Get("flex-wrap") is "wrap" or "wrap-reverse";
        float main = column ? height : width;
        float mainGap = parent.Px(column ? "row-gap" : "column-gap", width, parent.Px("gap", width));
        float crossGap = parent.Px(column ? "column-gap" : "row-gap", width, parent.Px("gap", width));
        string before = column ? "top" : "left", after = column ? "bottom" : "right";
        string crossBefore = column ? "left" : "top", crossAfter = column ? "right" : "bottom";
        var children = FormattingChildren(node, parent);
        foreach (var (n, st) in children.Where(c => Floating(c.st)))
            (st.Get("position") == "fixed" ? viewport : pending).Add(new(n, st, x, y, link));
        var items = new List<FlexItem>();
        foreach (var (n, st) in children.Where(c => !Floating(c.st)).OrderBy(c => int.TryParse(c.st.Get("order"), out int order) ? order : 0))
        {
            var item = new FlexItem(n, st);
            float extra = st.Px("padding-" + before, width) + st.Px("padding-" + after, width) + 2 * Border(st, width);
            item.MainPaddingAndBorder = extra;
            float Outer(float v) => st.Get("box-sizing") == "border-box" ? Math.Max(extra, v) : v + extra;
            var shorthand = st.Get("flex").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string basis = st.Get("flex-basis", shorthand.Length >= 3 ? shorthand[2] : "auto");
            if (shorthand.Length == 1 && shorthand[0] == "none") { item.Grow = 0; item.Shrink = 0; }
            else
            {
                item.Grow = Factor(st.Get("flex-grow", shorthand.FirstOrDefault() ?? ""), shorthand.Length == 1 && shorthand[0] == "auto" ? 1 : 0);
                item.Shrink = Factor(st.Get("flex-shrink", shorthand.ElementAtOrDefault(1) ?? ""), 1);
            }
            if (shorthand.Length == 1 && float.TryParse(shorthand[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _) && !st.ContainsKey("flex-basis"))
                basis = "0%";
            if (basis is "" or "auto" or "content") basis = st.Get(column ? "height" : "width", "auto");
            float intrinsic;
            if (column)
            {
                var probe = CopyStyle(st);
                probe["width"] = width.ToString(CultureInfo.InvariantCulture) + "px";
                int first = Items.Count;
                var saved = pending.Count;
                intrinsic = Block(n, probe, x, 0, width, null, height, pending);
                Items.RemoveRange(first, Items.Count - first);
                pending.RemoveRange(saved, pending.Count - saved);
            }
            else intrinsic = ContentWidth(n, st, 8192, false) + extra;
            item.FlexBaseSize = basis == "auto" || basis.EndsWith('%') && main <= 0 ? intrinsic : Outer(Style.Length(basis, main, st.Size, intrinsic));
            string minKey = column ? "min-height" : "min-width", maxKey = column ? "max-height" : "max-width";
            bool autoMin = st.Get(minKey) is "" or "auto";
            item.MinMainSize = autoMin ? (st.Get("overflow") is "auto" or "hidden" or "scroll" ? extra :
                column ? Math.Min(item.FlexBaseSize, intrinsic) : Outer(ContentWidth(n, st, width, true))) : Outer(st.Px(minKey, main));
            string specified = st.Get(column ? "height" : "width");
            if (autoMin && specified is not ("" or "auto")) item.MinMainSize = Math.Min(item.MinMainSize, Outer(Style.Length(specified, main, st.Size, item.MinMainSize)));
            item.MaxMainSize = st.Get(maxKey) is "" or "none" ? 8192 : Outer(st.Px(maxKey, main, 8192));
            item.MaxMainSize = Math.Max(item.MinMainSize, item.MaxMainSize);
            item.Before = st.Offset("margin-" + before, width); item.After = st.Offset("margin-" + after, width);
            item.CrossBefore = st.Offset("margin-" + crossBefore, width); item.CrossAfter = st.Offset("margin-" + crossAfter, width);
            item.AutoBefore = st.Get("margin-" + before) == "auto"; item.AutoAfter = st.Get("margin-" + after) == "auto";
            item.CrossAutoBefore = st.Get("margin-" + crossBefore) == "auto"; item.CrossAutoAfter = st.Get("margin-" + crossAfter) == "auto";
            items.Add(item);
        }
        if (items.Count == 0) return 0;
        List<List<FlexItem>> lines = [];
        List<FlexItem> current = [];
        float used = 0;
        foreach (var item in items)
        {
            float outer = item.OuterHypotheticalMainSize;
            if (wrap && main > 0 && current.Count > 0 && used + mainGap + outer > main)
            { lines.Add(current); current = []; used = 0; }
            used += (current.Count > 0 ? mainGap : 0) + outer;
            current.Add(item);
        }
        lines.Add(current);
        List<float> crossSizes = [];
        foreach (var line in lines)
        {
            float space = Math.Max(0, mainGap * (line.Count - 1));
            float target = main > 0 ? main - space : line.Sum(i => i.FlexBaseSize + i.Before + i.After);
            ResolveFlex(line, target);
            float cross = 0;
            foreach (var item in line)
            {
                var st = CopyStyle(item.Style);
                st.Remove("margin-" + before); st.Remove("margin-" + after);
                st["box-sizing"] = "border-box";
                if (column) st["height"] = item.TargetMainSize.ToString(CultureInfo.InvariantCulture) + "px";
                else st["width"] = item.TargetMainSize.ToString(CultureInfo.InvariantCulture) + "px";
                item.First = Items.Count;
                float crossAvail = column ? Math.Max(1, width - item.CrossBefore - item.CrossAfter) : item.TargetMainSize;
                if (column && st.Get("width") is "" or "auto" && parent.Get("align-items", "stretch") == "stretch")
                    st["width"] = crossAvail.ToString(CultureInfo.InvariantCulture) + "px";
                float h = Block(item.Node, st, x, y, crossAvail, link, height, pending);
                item.End = Items.Count;
                item.HypotheticalCrossSize = column ? (item.First < item.End ? Items[item.First].W : crossAvail) : h;
                item.UsedCrossSize = item.HypotheticalCrossSize;
                cross = Math.Max(cross, item.HypotheticalCrossSize + item.CrossBefore + item.CrossAfter);
            }
            if (column) cross = Math.Max(cross, 0);
            crossSizes.Add(cross);
        }
        float naturalCross = crossSizes.Sum() + crossGap * (lines.Count - 1);
        float crossAvailable = column ? width : height;
        if (lines.Count == 1 && crossAvailable > 0) crossSizes[0] = Math.Max(crossSizes[0], crossAvailable);
        float crossFree = Math.Max(0, crossAvailable - naturalCross);
        string alignContent = parent.Get("align-content", "stretch");
        if (lines.Count > 1 && crossAvailable > 0 && alignContent == "stretch")
            for (int i = 0; i < crossSizes.Count; i++) crossSizes[i] += crossFree / lines.Count;
        float crossExtra = alignContent switch { "space-between" when lines.Count > 1 => crossFree / (lines.Count - 1), "space-around" => crossFree / lines.Count, "space-evenly" => crossFree / (lines.Count + 1), _ => 0 };
        float crossPos = alignContent switch { "center" => crossFree / 2, "end" or "flex-end" => crossFree, "space-around" => crossExtra / 2, "space-evenly" => crossExtra, _ => 0 };
        for (int row = 0; row < lines.Count; row++)
        {
            var line = lines[row];
            float actual = line.Sum(i => i.TargetMainSize + i.Before + i.After) + mainGap * (line.Count - 1);
            float free = Math.Max(0, main - actual);
            int autos = line.Sum(i => (i.AutoBefore ? 1 : 0) + (i.AutoAfter ? 1 : 0));
            float auto = autos > 0 ? free / autos : 0;
            if (autos > 0) free = 0;
            string justify = parent.Get("justify-content");
            float extra = justify switch { "space-between" when line.Count > 1 => free / (line.Count - 1), "space-around" => free / line.Count, "space-evenly" => free / (line.Count + 1), _ => 0 };
            float pos = justify switch { "center" => free / 2, "end" or "flex-end" => free, "space-around" => extra / 2, "space-evenly" => extra, _ => 0 };
            float crossAt = wrapReverse && crossAvailable > 0 ? crossAvailable - crossPos - crossSizes[row] : crossPos;
            foreach (var item in line)
            {
                pos += item.Before + (item.AutoBefore ? auto : 0);
                float lineMain = main > 0 ? main : actual;
                float mainAt = reverse ? lineMain - pos - item.TargetMainSize : pos;
                float spare = Math.Max(0, crossSizes[row] - item.HypotheticalCrossSize - item.CrossBefore - item.CrossAfter);
                string align = item.Style.Get("align-self", parent.Get("align-items", "stretch"));
                float crossOffset = item.CrossBefore + (item.CrossAutoBefore ? spare / (item.CrossAutoAfter ? 2 : 1) :
                    item.CrossAutoAfter ? 0 : align switch { "center" => spare / 2, "end" or "flex-end" => spare, _ => 0 });
                float dx = column ? crossAt + crossOffset : mainAt;
                float dy = column ? mainAt : crossAt + crossOffset;
                Move(item.First, item.End, dx, dy);
                if (align == "stretch" && !item.CrossAutoBefore && !item.CrossAutoAfter && item.First < item.End &&
                    item.Style.Get(column ? "width" : "height") is "" or "auto")
                {
                    var d = Items[item.First];
                    item.UsedCrossSize = (column ? d.W : d.H) + spare;
                    Items[item.First] = column ? d with { W = item.UsedCrossSize } : d with { H = item.UsedCrossSize };
                }
                pos += item.TargetMainSize + item.After + (item.AutoAfter ? auto : 0) + mainGap + extra;
            }
            crossPos += crossSizes[row] + crossGap + crossExtra;
        }
        return column ? Math.Max(main > 0 ? main : 0, lines.Max(l => l.Sum(i => i.TargetMainSize + i.Before + i.After) + mainGap * (l.Count - 1))) :
            Math.Max(naturalCross, crossAvailable > 0 && parent.Get("display") == "inline-flex" ? naturalCross : 0);
    }
}
