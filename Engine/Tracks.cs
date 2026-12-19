using System.Globalization;
namespace Kit;

public static partial class Tracks
{
    public record Cell(int Index, int Row, float X, float Width, int RowSpan = 1);
    static float Scalar(string value, float fallback = 0) => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var k) && float.IsFinite(k) ? Math.Clamp(k, 0, 10000) : fallback;
    static float[] GridWidths(string spec, float em, float width, float gap, int items)
    {
        (float min, float fr) Track(string text)
        {
            float min = 0;
            if (text.StartsWith("minmax(") && text.EndsWith(')'))
            {
                var range = ComputedValues.Split(text[7..^1], ',').Select(t => t.Trim()).ToArray();
                if (range.Length == 2)
                {
                    min = Style.Length(range[0], width, em, 0);
                    text = range[1];
                }
            }
            if (text.EndsWith("fr"))
                return (min, Scalar(text[..^2], 1));
            if (text is "auto" or "max-content" or "min-content")
                return (min, 1);
            return (Math.Max(min, Style.Length(text, width, em, 0)), 0);
        }
        var tracks = new List<(float min, float fr)>();
        foreach (var word in ComputedValues.Split(spec, ' '))
        {
            if (tracks.Count >= 64)
                break;
            if (word.StartsWith('['))
                continue;
            if (!word.StartsWith("repeat(") || !word.EndsWith(')'))
            {
                tracks.Add(Track(word));
                continue;
            }
            var args = ComputedValues.Split(word[7..^1], ',').Select(t => t.Trim()).ToArray();
            if (args.Length != 2)
                continue;
            var group = ComputedValues.Split(args[1], ' ').Take(64).Select(Track).ToArray();
            if (group.Length == 0)
                continue;
            int repeats;
            if (args[0] is "auto-fit" or "auto-fill")
            {
                float stride = group.Sum(x => Math.Max(1, x.min) + gap);
                repeats = (int)Math.Floor((width + gap) / stride);
                if (args[0] == "auto-fit")
                    repeats = Math.Min(repeats, (items + group.Length - 1) / group.Length);
            }
            else if (!int.TryParse(args[0], out repeats))
                continue;
            for (int i = 0; i < Math.Clamp(repeats, 1, 64) && tracks.Count < 64; i++)
                tracks.AddRange(group.Take(64 - tracks.Count));
        }
        if (tracks.Count == 0)
            tracks.Add((0, 1));
        float[] sizes = tracks.Select(t => t.min).ToArray();
        float free = width - gap * (tracks.Count - 1);
        var flexible = new HashSet<int>();
        for (int i = 0; i < tracks.Count; i++)
        {
            if (tracks[i].fr > 0)
                flexible.Add(i);
            else
                free -= sizes[i];
        }
        // Freeze tracks whose base size exceeds the hypothetical fraction.
        while (flexible.Count > 0)
        {
            float weight = flexible.Sum(i => tracks[i].fr);
            float fraction = Math.Max(0, free) / Math.Max(1, weight);
            var frozen = flexible.Where(i => sizes[i] > tracks[i].fr * fraction).ToArray();
            if (frozen.Length == 0)
            {
                foreach (int i in flexible)
                    sizes[i] = tracks[i].fr * fraction;
                break;
            }
            foreach (int i in frozen)
            {
                free -= sizes[i];
                flexible.Remove(i);
            }
        }
        return sizes;
    }
    public static IEnumerable<Cell> Place(Style parent, Style[] children, float width)
    {
        float gap = parent.Px("column-gap", width, parent.Px("gap", width));
        if (parent.Get("display") is "grid" or "inline-grid")
        {
            var areas = Areas(parent.Get("grid-template-areas"));
            string spec = parent.Get("grid-template-columns", areas.Length == 0 ? "1fr" : $"repeat({areas[0].Length},1fr)");
            var columns = GridWidths(spec, parent.Size, width, gap, children.Length);
            var offsets = new float[columns.Length + 1];
            for (int k = 0; k < columns.Length; k++)
                offsets[k + 1] = offsets[k] + columns[k] + gap;
            bool dense = parent.Get("grid-auto-flow").Contains("dense");
            if (areas.Length != 0 && areas[0].Length == columns.Length || dense || children.Any(s => s.ContainsKey("grid-row") || s.Get("grid-column").Contains('/') || s.ContainsKey("grid-row-start") || s.ContainsKey("grid-row-end") || s.ContainsKey("grid-column-start") || s.ContainsKey("grid-column-end") || s.Get("grid-area").Contains('/')))
            {
                foreach (var cell in PlaceAreas(areas.Length > 0 && areas[0].Length == columns.Length ? areas : [], children, offsets, gap, dense))
                    yield return cell;
                yield break;
            }
            int col = 0, rowIndex = 0;
            for (int i = 0; i < children.Length; i++)
            {
                string specifier = children[i].Get("grid-column");
                var parts = specifier.Split('/', StringSplitOptions.TrimEntries);
                int span = 1;
                if (parts[^1].StartsWith("span ") && int.TryParse(parts[^1][5..], out int length))
                    span = Math.Clamp(length, 1, columns.Length);
                if (int.TryParse(parts[0], out int startCol) && startCol > 0 && startCol <= columns.Length)
                {
                    if (startCol - 1 < col)
                        rowIndex++;
                    col = startCol - 1;
                    if (parts.Length == 2 && int.TryParse(parts[1], out int end))
                        span = Math.Clamp(end == -1 ? columns.Length - col : end - startCol, 1, columns.Length - col);
                }
                if (col + span > columns.Length)
                {
                    rowIndex++;
                    col = 0;
                }
                yield return new(i, rowIndex, offsets[col], Math.Max(0, offsets[col + span] - offsets[col] - gap));
                col += span;
            }
            yield break;
        }
        var basis = new float[children.Length];
        var grow = new float[children.Length];
        var shrink = new float[children.Length];
        for (int i = 0; i < children.Length; i++)
        {
            var s = children[i];
            var flex = s.Get("flex").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string value = s.Get("flex-basis", flex.Length >= 3 ? flex[2] : s.Get("width"));
            basis[i] = Style.Length(value, width, s.Size, 0);
            grow[i] = Scalar(s.Get("flex-grow", flex.FirstOrDefault() ?? ""), value == "" ? 1 : 0);
            shrink[i] = Scalar(s.Get("flex-shrink", flex.ElementAtOrDefault(1) ?? ""), 1) * basis[i];
        }
        int row = 0;
        for (int start = 0; start < children.Length; row++)
        {
            int end = start;
            float used = 0, g = 0, sh = 0;
            while (end < children.Length)
            {
                float next = used + basis[end] + (end > start ? gap : 0);
                if (end > start && next > width && parent.Get("flex-wrap") == "wrap")
                    break;
                used = next;
                g += grow[end];
                sh += shrink[end];
                end++;
            }
            float free = width - used, spare = g == 0 ? Math.Max(0, free) : 0;
            string justify = parent.Get("justify-content");
            int count = end - start;
            float extra = justify switch
            {
                "space-between" when count > 1 => spare / (count - 1),
                "space-around" => spare / count,
                "space-evenly" => spare / (count + 1),
                _ => 0
            };
            float x = justify switch
            {
                "center" => spare / 2,
                "flex-end" or "end" => spare,
                "space-around" => extra / 2,
                "space-evenly" => extra,
                _ => 0
            };
            for (int i = start; i < end; i++)
            {
                float w = Math.Max(1, basis[i] + (free >= 0 ? (g > 0 ? free * grow[i] / g : 0) : (sh > 0 ? free * shrink[i] / sh : 0)));
                yield return new(i, row, x, w);
                x += w + gap + extra;
            }
            start = end;
        }
    }
}
