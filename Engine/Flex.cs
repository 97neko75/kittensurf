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
        void Collect(Node source, Style inherited)
        {
            foreach (var child in source.Children)
            {
                if (child.Tag == "#") { text.Add(child); continue; }
                FlushText();
                if (!child.Element) continue;
                var st = sheet.Compute(child, inherited);
                if (st.Get("display") == "contents") { Collect(child, st); FlushText(); continue; }
                if (st.Get("display") != "none") result.Add((child, st));
            }
        }
        Collect(parent,style);
        FlushText();
        return result.ToArray();
    }

    float ContentWidth(Node n, Style s, float limit, bool minimum)
    {
        if (n.Tag == "#")
        {
            string text = System.Text.RegularExpressions.Regex.Replace(n.Data, @"[ \n\r\f\t]+", " ");
            if (!minimum || s.Get("white-space") is "nowrap" or "pre") return measure(text,s);
            if (s.Get("overflow-wrap") == "anywhere" || s.Get("word-break") == "break-all")
            {
                var it = StringInfo.GetTextElementEnumerator(text);
                float widest = 0;
                while (it.MoveNext()) widest = Math.Max(widest,measure(it.GetTextElement(),s));
                return widest;
            }
            // Keep nonbreaking spaces together. CJK ideographs permit breaks
            // between characters unless keep-all explicitly suppresses them.
            string pattern = s.Get("word-break") == "keep-all" ? " +" :
                @" +|([\u3040-\u30ff\u3400-\u9fff\uac00-\ud7af])";
            return System.Text.RegularExpressions.Regex.Split(text,pattern).Where(w=>w.Length!=0)
                .Select(w=>measure(w,s)).DefaultIfEmpty(0).Max();
        }
        if (n.Tag == "img") return (imageSize?.Invoke(n["src"]) ?? (0, 0)).Item1 is > 0 and var w ? w : measure(n["alt"], s);
        if (n.Tag == "svg") return VectorArt.Box(n).Width;
        if (n.Tag == "canvas") return Style.Length(n["width"], limit, s.Size, 300);
        if (Forms.Field(n)) return Forms.Kind(n) is "submit" or "button" or "reset" ? measure(Forms.Caption(n), s) + 24 : 200;
        float line = 0, longest = 0;
        bool flex = s.Get("display") is "flex" or "inline-flex";
        bool row = flex && !s.Get("flex-direction").StartsWith("column");
        int count = 0;
        foreach (var child in n.Children.Take(256))
        {
            var cs = child.Tag == "#" ? s : sheet.Compute(child, s);
            if (cs.Get("display") == "none" || Floating(cs)) continue;
            float width = child.Tag != "#" && cs.Get("width") is not ("" or "auto") && !(minimum && cs.Get("width").EndsWith('%'))
                ? cs.Px("width", limit) : ContentWidth(child, cs, limit, minimum);
            if (child.Element)
            {
                if (cs.Get("box-sizing") != "border-box" || cs.Get("width") is "" or "auto")
                    width += cs.Px("padding-left",limit) + cs.Px("padding-right",limit) +
                        BorderSpec.Get(cs,"left").Pixels(limit,cs.Size) + BorderSpec.Get(cs,"right").Pixels(limit,cs.Size);
                width += cs.Offset("margin-left",limit) + cs.Offset("margin-right",limit);
            }
            if (flex)
            {
                if (child.Tag == "#" && string.IsNullOrWhiteSpace(child.Data)) continue;
                if (row && !(minimum && s.Get("flex-wrap").StartsWith("wrap")))
                    line += width + (count++ == 0 ? 0 : s.Px("column-gap",limit));
                else longest = Math.Max(longest,width);
                continue;
            }
            bool block = child.Tag != "#" && cs.Get("display") is "block" or "flex" or "grid" or "table";
            if (block) { longest = Math.Max(longest, Math.Max(line, width)); line = 0; }
            else { line += width; longest = Math.Max(longest, minimum ? width : line); }
            if (longest >= limit) return limit;
        }
        return Math.Min(limit, Math.Max(longest, line));
    }

    readonly Dictionary<(Node node, float width, float height), float> flexHeights = [];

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
        public double Violation;
        public float Before, After, CrossBefore, CrossAfter, Grow, Shrink = 1;
        public bool AutoBefore, AutoAfter, CrossAutoBefore, CrossAutoAfter;
        public int First, End, PendingFirst, PendingEnd;
        public float HypotheticalCrossSize, UsedCrossSize;
    }

    static float Factor(string text, float fallback) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float n) && float.IsFinite(n)
            ? Math.Clamp(n, 0, 10000) : fallback;

    // Distribute free space while freezing items that reach their min/max.
    static void ResolveFlex(List<FlexItem> line, float available)
    {
        bool grow = line.Sum(i => (double)i.OuterHypotheticalMainSize) < available;
        double Remaining() => available - line.Sum(i => (double)(i.Frozen ? i.TargetMainSize : i.FlexBaseSize) + i.Before + i.After);
        double Weight(FlexItem i) => grow ? i.Grow : (double)i.Shrink * Math.Max(0, i.InnerFlexBaseSize);
        foreach (var i in line)
        {
            i.Frozen = (grow ? i.Grow : i.Shrink) == 0 ||
                (grow ? i.FlexBaseSize > i.HypotheticalMainSize : i.FlexBaseSize < i.HypotheticalMainSize);
            i.TargetMainSize = i.Frozen ? i.HypotheticalMainSize : i.FlexBaseSize;
        }
        double initial = Remaining();
        // Each non-terminal iteration freezes at least one constraint violation.
        while (true)
        {
            double sum = 0, weight = 0;
            foreach (var i in line)
                if (!i.Frozen) { sum += grow ? i.Grow : i.Shrink; weight += Weight(i); }
            if (sum == 0) return;
            double free = Remaining();
            if (sum < 1 && Math.Abs(initial * sum) < Math.Abs(free)) free = initial * sum;
            if (!grow) free = -Math.Abs(free);
            double violation = 0;
            foreach (var i in line)
            {
                if (i.Frozen) continue;
                double raw = i.FlexBaseSize + (weight > 0 ? free * Weight(i) / weight : 0);
                double bounded = Math.Clamp(raw, i.MinMainSize, i.MaxMainSize);
                i.TargetMainSize = (float)bounded;
                i.Violation = bounded - raw;
                violation += i.Violation;
            }
            if (Math.Abs(violation) <= 1e-7) return;
            foreach (var i in line)
                if (!i.Frozen && Math.Sign(i.Violation) == Math.Sign(violation)) i.Frozen = true;
        }
    }

    static string Alignment(Style item, Style parent)
    {
        var align = item.Get("align-self");
        if (align is "" or "auto") align = parent.Get("align-items", "stretch");
        return align == "normal" ? "stretch" : align;
    }

    float Flex(Node node, Style parent, float x, float y, float width, string? link, float height, List<Positioned> pending)
    {
        string direction = parent.Get("flex-direction", "row");
        bool column = direction.StartsWith("column", StringComparison.Ordinal);
        bool reverse = direction.EndsWith("reverse", StringComparison.Ordinal);
        bool wrapReverse = parent.Get("flex-wrap") == "wrap-reverse";
        bool wrap = parent.Get("flex-wrap") is "wrap" or "wrap-reverse";
        bool rtl = parent.Get("direction") == "rtl";
        if (rtl && !column) reverse = !reverse;
        bool flipCross = wrapReverse ^ (column && rtl);
        float main = column ? height : width;
        float mainGap = parent.Px(column ? "row-gap" : "column-gap", width, parent.Px("gap", width));
        float crossGap = parent.Px(column ? "column-gap" : "row-gap", width, parent.Px("gap", width));
        string before = column ? "top" : "left", after = column ? "bottom" : "right";
        string crossBefore = column ? "left" : "top", crossAfter = column ? "right" : "bottom";
        if (reverse) (before, after) = (after, before);
        if (flipCross) (crossBefore, crossAfter) = (crossAfter, crossBefore);
        var children = FormattingChildren(node, parent);
        foreach (var (n, st) in children.Where(c => Floating(c.st)))
            (st.Get("position") == "fixed" ? viewport : pending).Add(new(n, st, x, y, link));
        var items = new List<FlexItem>();
        foreach (var (n, st) in children.Where(c => !Floating(c.st)).OrderBy(c => int.TryParse(c.st.Get("order"), out int order) ? order : 0))
        {
            var item = new FlexItem(n, st);
            float extra = st.Px("padding-" + before, width) + st.Px("padding-" + after, width) + BorderSpec.Get(st, before).Pixels(width, st.Size) + BorderSpec.Get(st, after).Pixels(width, st.Size);
            item.MainPaddingAndBorder = extra;
            float Outer(float v) => st.Get("box-sizing") == "border-box" ? Math.Max(extra, v) : v + extra;
            string basis = st.Get("flex-basis", "auto");
            item.Grow = Factor(st.Get("flex-grow"), 0);
            item.Shrink = Factor(st.Get("flex-shrink"), 1);
            if (basis is "" or "auto") basis = st.Get(column ? "height" : "width", "auto");
            float intrinsic;
            if (column && flexHeights.TryGetValue((n,width,height),out var cached))
                intrinsic = cached;
            else if (column)
            {
                var probe = CopyStyle(st);
                probe.Remove("height");
                probe.Remove("min-height");
                probe.Remove("max-height");
                probe.Remove("margin-top");
                probe.Remove("margin-bottom");
                int fixedCount = viewport.Count;
                int first = Items.Count;
                var saved = pending.Count;
                intrinsic = Block(n, probe, x, 0, width, null, height, pending);
                flexHeights[(n,width,height)] = intrinsic;
                for (int k = first; k < Items.Count; k++) motion.Remove(k);
                Items.RemoveRange(first, Items.Count - first);
                viewport.RemoveRange(fixedCount, viewport.Count - fixedCount);
                pending.RemoveRange(saved, pending.Count - saved);
            }
            else intrinsic = ContentWidth(n, st, 8192, false) + extra;
            item.FlexBaseSize = basis is "auto" or "content" or "max-content" || basis.EndsWith('%') && main <= 0 ? intrinsic :
                basis == "min-content" && !column ? ContentWidth(n, st, width, true) + extra :
                Style.Length(basis, main, st.Size, intrinsic - extra) + (st.Get("box-sizing") == "border-box" ? 0 : extra);
            string minKey = column ? "min-height" : "min-width", maxKey = column ? "max-height" : "max-width";
            bool autoMin = st.Get(minKey) is "" or "auto";
            item.MinMainSize = autoMin ? (st.Get("overflow") is "auto" or "hidden" or "scroll" ? extra :
                column ? intrinsic : ContentWidth(n, st, width, true) + extra) : Outer(st.Px(minKey, main));
            string specified = st.Get(column ? "height" : "width");
            if (autoMin && specified is not ("" or "auto")) item.MinMainSize = Math.Min(item.MinMainSize, Outer(Style.Length(specified, main, st.Size, item.MinMainSize)));
            item.MaxMainSize = st.Get(maxKey) is "" or "none" ? 8192 : Outer(st.Px(maxKey, main, 8192));
            if (autoMin) item.MinMainSize = Math.Min(item.MinMainSize, item.MaxMainSize);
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
        float Arrange(FlexItem item, float? forcedCross)
        {
            var st = CopyStyle(item.Style);
            foreach (var side in new[] { "top", "bottom", "left", "right" }) st.Remove("margin-" + side);
            string axis = column ? "height" : "width", other = column ? "width" : "height";
            float crossLimit = column ? width : height;
            float crossAvail = Math.Max(0, crossLimit - item.CrossBefore - item.CrossAfter);
            bool stretch = Alignment(st, parent) == "stretch" && !item.CrossAutoBefore && !item.CrossAutoAfter;
            bool autoCross = st.Get(other) is "" or "auto";
            float inset = st.Get("box-sizing") == "border-box" ? 0 :
                st.Px("padding-" + crossBefore, width) + st.Px("padding-" + crossAfter, width)
                + BorderSpec.Get(st, crossBefore).Pixels(width, st.Size) + BorderSpec.Get(st, crossAfter).Pixels(width, st.Size);
            static string Px(float n) => n.ToString(CultureInfo.InvariantCulture) + "px";
            if (!autoCross && inset > 0 && !st.Get(other).EndsWith('%'))
                st[other] = Px(st.Px(other, crossLimit) + inset);
            if (autoCross && stretch && !wrap && crossLimit > 0) st[other] = Px(crossAvail);
            else if (autoCross && column)
                st[other] = Px(Math.Min(crossAvail, ContentWidth(item.Node, st, width, false) + inset));
            st["box-sizing"] = "border-box";
            st.Remove("min-" + axis);
            st.Remove("max-" + axis);
            st[axis] = Px(item.TargetMainSize);
            if (forcedCross.HasValue) st[other] = Px(forcedCross.Value);
            item.First = Items.Count;
            item.PendingFirst = pending.Count;
            float h = Block(item.Node, st, x, y, column ? width : item.TargetMainSize, link, height, pending);
            item.PendingEnd = pending.Count;
            item.End = Items.Count;
            return column ? (item.First < item.End ? Items[item.First].W : crossAvail) : h;
        }

        int drawStart = Items.Count, pendingStart = pending.Count, fixedStartIndex = viewport.Count;
        List<float> crossSizes = [];
        foreach (var line in lines)
        {
            float space = Math.Max(0, mainGap * (line.Count - 1));
            float target = main > 0 ? main - space : line.Sum(i => i.OuterHypotheticalMainSize);
            ResolveFlex(line, target);
            float cross = 0;
            foreach (var item in line)
            {
                item.HypotheticalCrossSize = Arrange(item, null);
                item.UsedCrossSize = item.HypotheticalCrossSize;
                cross = Math.Max(cross, item.HypotheticalCrossSize + item.CrossBefore + item.CrossAfter);
            }
            if (column) cross = Math.Max(cross, 0);
            crossSizes.Add(cross);
        }
        float naturalCross = crossSizes.Sum() + crossGap * (lines.Count - 1);
        float crossAvailable = column ? width : height;
        if (!wrap && crossAvailable > 0) crossSizes[0] = crossAvailable;
        float crossFree = wrap ? Math.Max(0, crossAvailable - naturalCross) : 0;
        string alignContent = parent.Get("align-content", "stretch");
        if (wrap && crossAvailable > 0 && alignContent == "stretch")
            for (int i = 0; i < crossSizes.Count; i++) crossSizes[i] += crossFree / lines.Count;
        // Once wrapped lines have a used cross size, percentage descendants and
        // nested formatting contexts must see that size during layout.
        bool relayout = false;
        if (wrap || crossAvailable <= 0)
        {
            for (int row = 0; row < lines.Count; row++)
            foreach (var item in lines[row])
            {
                string key = column ? "width" : "height";
                if (Alignment(item.Style,parent) != "stretch" || item.CrossAutoBefore || item.CrossAutoAfter ||
                    item.Style.Get(key) is not ("" or "auto")) continue;
                float min = item.Style.Px("min-" + key, crossAvailable);
                float max = Math.Max(min, item.Style.Px("max-" + key, crossAvailable, 8192));
                item.UsedCrossSize = Math.Clamp(crossSizes[row] - item.CrossBefore - item.CrossAfter, min, max);
                relayout |= Math.Abs(item.UsedCrossSize - item.HypotheticalCrossSize) > .001f;
            }
        }
        if (relayout)
        {
            for (int k = drawStart; k < Items.Count; k++) motion.Remove(k);
            Items.RemoveRange(drawStart, Items.Count - drawStart);
            pending.RemoveRange(pendingStart, pending.Count - pendingStart);
            viewport.RemoveRange(fixedStartIndex, viewport.Count - fixedStartIndex);
            foreach (var item in items)
            {
                bool changed = Math.Abs(item.UsedCrossSize - item.HypotheticalCrossSize) > .001f;
                item.UsedCrossSize = Arrange(item, changed ? item.UsedCrossSize : null);
            }
        }
        float crossExtra = alignContent switch { "space-between" when lines.Count > 1 => crossFree / (lines.Count - 1), "space-around" => crossFree / lines.Count, "space-evenly" => crossFree / (lines.Count + 1), _ => 0 };
        float crossPos = alignContent switch { "center" => crossFree / 2, "end" or "flex-end" => crossFree, "space-around" => crossExtra / 2, "space-evenly" => crossExtra, _ => 0 };
        for (int row = 0; row < lines.Count; row++)
        {
            var line = lines[row];
            float actual = line.Sum(i => i.TargetMainSize + i.Before + i.After) + mainGap * (line.Count - 1);
            float free = main > 0 ? main - actual : 0;
            int autos = line.Sum(i => (i.AutoBefore ? 1 : 0) + (i.AutoAfter ? 1 : 0));
            float auto = autos > 0 ? Math.Max(0, free) / autos : 0;
            if (autos > 0 && free > 0) free = 0;
            string justify = parent.Get("justify-content");
            if (free < 0 && (justify.StartsWith("space-") || justify.StartsWith("safe "))) justify = "flex-start";
            if (justify is "start" or "end" && direction.EndsWith("reverse")) justify = justify == "start" ? "flex-end" : "flex-start";
            float extra = justify switch { "space-between" when line.Count > 1 => free / (line.Count - 1), "space-around" => free / line.Count, "space-evenly" => free / (line.Count + 1), _ => 0 };
            float pos = justify switch { "center" => free / 2, "end" or "flex-end" => free, "space-around" => extra / 2, "space-evenly" => extra, _ => 0 };
            float crossAt = flipCross ? (crossAvailable > 0 ? crossAvailable : naturalCross) - crossPos - crossSizes[row] : crossPos;
            foreach (var item in line)
            {
                pos += item.Before + (item.AutoBefore ? auto : 0);
                float lineMain = main > 0 ? main : actual;
                float mainAt = reverse ? lineMain - pos - item.TargetMainSize : pos;
                float spare = crossSizes[row] - item.UsedCrossSize - item.CrossBefore - item.CrossAfter;
                string align = Alignment(item.Style, parent);
                float crossOffset = item.CrossBefore + (item.CrossAutoBefore ? Math.Max(0, spare) / (item.CrossAutoAfter ? 2 : 1) :
                    item.CrossAutoAfter ? 0 : align switch { "center" => spare / 2, "end" or "flex-end" => spare, _ => 0 });
                if (flipCross) crossOffset = crossSizes[row] - crossOffset - item.UsedCrossSize;
                float dx = column ? crossAt + crossOffset : mainAt;
                float dy = column ? mainAt : crossAt + crossOffset;
                Move(item.First, item.End, dx, dy);
                for (int k = item.PendingFirst; k < item.PendingEnd; k++)
                    pending[k] = pending[k] with { X = pending[k].X + dx, Y = pending[k].Y + dy };
                pos += item.TargetMainSize + item.After + (item.AutoAfter ? auto : 0) + mainGap + extra;
            }
            crossPos += crossSizes[row] + crossGap + crossExtra;
        }
        return column ? Math.Max(main > 0 ? main : 0, lines.Max(l => l.Sum(i => i.TargetMainSize + i.Before + i.After) + mainGap * (l.Count - 1))) :
            Math.Max(naturalCross, crossAvailable > 0 && parent.Get("display") == "inline-flex" ? naturalCross : 0);
    }
}
