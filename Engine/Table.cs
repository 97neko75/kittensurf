using System.Globalization;
using System.Text.RegularExpressions;

namespace Kit;

public sealed partial class Layout
{
    record TableCell(Node Node, Style Style, int Row, int Col, int Rows, int Cols);
    float Table(Node table, Style style, float x, float y, float width, string? link, float basis, List<Positioned> pending)
    {
        List<(Node node, Style style)> rows = [];
        foreach (var child in table.Children)
        {
            var cs = sheet.Compute(child, style);
            if (child.Tag == "caption" && cs.Get("display") != "none")
                y += Block(child, cs, x, y, width, link, basis, pending);
            else if (child.Tag == "tr" && cs.Get("display") != "none")
                rows.Add((child, cs));
            else if (child.Tag is "thead" or "tbody" or "tfoot" && cs.Get("display") != "none")
                foreach (var row in child.Children.Where(n => n.Tag == "tr"))
                {
                    var rs = sheet.Compute(row, cs);
                    if (rs.Get("display") != "none") rows.Add((row, rs));
                }
            if (rows.Count >= 512) break;
        }
        if (rows.Count == 0) return 0;
        List<TableCell> cells = [];
        HashSet<int> occupied = [];
        int columns = 0;
        for (int r = 0; r < rows.Count; r++)
        {
            int c = 0;
            foreach (var node in rows[r].node.Children.Where(n => n.Tag is "td" or "th"))
            {
                var st = sheet.Compute(node, rows[r].style);
                if (st.Get("display") == "none") continue;
                int Span(string name, int max) => int.TryParse(node[name], out int n) ? Math.Clamp(n, 1, max) : 1;
                int cols = Span("colspan", 64), height = node["rowspan"] == "0" ? rows.Count - r : Span("rowspan", rows.Count - r);
                bool Free(int col) => Enumerable.Range(0, height).All(d => Enumerable.Range(0, cols).All(k => !occupied.Contains((r + d) * 64 + col + k)));
                while (c + cols <= 64 && !Free(c)) c++;
                if (c + cols > 64) break;
                for (int dy = 0; dy < height; dy++)
                    for (int dx = 0; dx < cols; dx++) occupied.Add((r + dy) * 64 + c + dx);
                cells.Add(new(node, st, r, c, height, cols));
                c += cols;
                columns = Math.Max(columns, c);
            }
        }
        if (columns == 0) return 0;
        float gap = style.Get("border-collapse") == "collapse" ? 0 : style.Px("border-spacing", width, 2);
        gap = Math.Clamp(gap, 0, 32);
        float[] min = new float[columns], max = new float[columns];
        foreach (var cell in cells.OrderBy(c => c.Cols))
        {
            var st = cell.Style;
            float extra = st.Px("padding-left", width) + st.Px("padding-right", width) + 2 * Border(st, width);
            string text = cell.Node.Content;
            float longest = 0;
            foreach (string word in Regex.Split(text[..Math.Min(text.Length, 4096)], @"\s+"))
                if (word.Length > 0) longest = Math.Max(longest, measure(word, st));
            float natural = measure(text[..Math.Min(text.Length, 4096)], st);
            float specified = st.Px("width", width, Style.Length(cell.Node["width"], width, st.Size, 0));
            float lo = Math.Max(longest + extra, specified);
            float hi = Math.Max(lo, natural + extra);
            void Grow(float[] sizes, float target)
            {
                float existing = Enumerable.Range(cell.Col, cell.Cols).Sum(i => sizes[i]) + gap * (cell.Cols - 1);
                float add = Math.Max(0, target - existing) / cell.Cols;
                for (int i = cell.Col; i < cell.Col + cell.Cols; i++) sizes[i] += add;
            }
            Grow(min, lo);
            for (int i = 0; i < columns; i++) max[i] = Math.Max(max[i], min[i]);
            Grow(max, hi);
        }
        float available = Math.Max(1, width - gap * (columns + 1));
        float minTotal = min.Sum(), maxTotal = max.Sum();
        float[] widths = (float[])min.Clone();
        if (available > minTotal)
        {
            float need = maxTotal - minTotal;
            float portion = need > 0 ? Math.Min(1, (available - minTotal) / need) : 0;
            for (int i = 0; i < columns; i++) widths[i] += (max[i] - min[i]) * portion;
            float spare = Math.Max(0, available - widths.Sum());
            for (int i = 0; i < columns; i++) widths[i] += spare / columns;
        }
        float[] offsets = new float[columns + 1];
        for (int i = 0; i < columns; i++) offsets[i + 1] = offsets[i] + widths[i] + gap;
        int rowBg = Items.Count;
        foreach (var row in rows) Items.Add(new(row.node, row.style, x + gap, 0, offsets[^1] - gap, 0, null, link));
        List<(TableCell cell, int first, int end, float height)> rendered = [];
        float[] heights = new float[rows.Count];
        foreach (var cell in cells)
        {
            var st = new Style { Variables = cell.Style.Variables };
            foreach (var pair in cell.Style) st[pair.Key] = pair.Value;
            st.Remove("width");
            int first = Items.Count;
            float h = Block(cell.Node, st, x + gap + offsets[cell.Col], 0,
                offsets[cell.Col + cell.Cols] - offsets[cell.Col] - gap, link, basis, pending);
            rendered.Add((cell, first, Items.Count, h));
            if (cell.Rows == 1) heights[cell.Row] = Math.Max(heights[cell.Row], h);
        }
        foreach (var part in rendered.Where(p => p.cell.Rows > 1).OrderBy(p => p.cell.Rows))
        {
            float current = Enumerable.Range(part.cell.Row, part.cell.Rows).Sum(r => heights[r]) + gap * (part.cell.Rows - 1);
            float add = Math.Max(0, part.height - current) / part.cell.Rows;
            for (int r = part.cell.Row; r < part.cell.Row + part.cell.Rows; r++) heights[r] += add;
        }
        float[] ys = new float[rows.Count + 1];
        ys[0] = y + gap;
        for (int r = 0; r < rows.Count; r++)
        {
            Items[rowBg + r] = Items[rowBg + r] with { Y = ys[r], H = heights[r] };
            ys[r + 1] = ys[r] + heights[r] + gap;
        }
        foreach (var part in rendered)
        {
            if (part.first == part.end) continue;
            float full = ys[part.cell.Row + part.cell.Rows] - ys[part.cell.Row] - gap;
            float spare = Math.Max(0, full - part.height);
            float dy = part.cell.Style.Get("vertical-align", "middle") switch
            { "top" => 0, "bottom" => spare, _ => spare / 2 };
            Move(part.first, part.end, 0, ys[part.cell.Row]);
            Items[part.first] = Items[part.first] with { H = Items[part.first].H + spare };
            if (dy != 0) Move(part.first + 1, part.end, 0, dy);
        }
        return ys[^1] - y;
    }
}
