using System.Globalization;

namespace Kit;

public static partial class Tracks
{
    internal readonly record struct RowTrack(float Min, float Max, float Flex);

    // Expand explicit and implicit row lists before distributing item sizes.
    internal static RowTrack[] GridRows(Style grid, int count, float height)
    {
        float Unit(string value, float fallback)
        {
            value = value.Trim();
            if (value.EndsWith('%') && height <= 0) return fallback;
            return Style.Length(value, height, grid.Size, fallback);
        }
        RowTrack Parse(string text)
        {
            text = text.Trim().ToLowerInvariant();
            if (text.StartsWith("minmax(") && text.EndsWith(')'))
            {
                var range = ComputedValues.Split(text[7..^1], ',').Select(x => x.Trim()).ToArray();
                if (range.Length == 2)
                {
                    float minimum = range[0] is "auto" or "min-content" or "max-content" ? 0 : Unit(range[0], 0);
                    var maximum = Parse(range[1]);
                    return new(minimum, Math.Max(minimum, maximum.Max), maximum.Flex);
                }
            }
            if (text.EndsWith("fr") && float.TryParse(text[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out float fr) && fr > 0 && float.IsFinite(fr))
                return new(0, float.PositiveInfinity, Math.Min(fr, 10000));
            if (text is "" or "auto" or "min-content" or "max-content" || text.EndsWith('%') && height <= 0)
                return new(0, float.PositiveInfinity, 0);
            float fixedSize = Unit(text, -1);
            return fixedSize >= 0 ? new(fixedSize, fixedSize, 0) : new(0, float.PositiveInfinity, 0);
        }
        List<RowTrack> Expand(string source)
        {
            List<RowTrack> result = [];
            foreach (var word in ComputedValues.Split(source, ' '))
            {
                if (result.Count >= 256) break;
                if (word.StartsWith('[')) continue;
                if (word.StartsWith("repeat(") && word.EndsWith(')'))
                {
                    var args = ComputedValues.Split(word[7..^1], ',').Select(x => x.Trim()).ToArray();
                    if (args.Length == 2 && int.TryParse(args[0], out int repetitions))
                    {
                        var group = ComputedValues.Split(args[1], ' ').Where(x => !x.StartsWith('[')).Select(Parse).ToArray();
                        for (int i = 0; i < Math.Clamp(repetitions, 0, 256) && result.Count < 256; i++)
                            result.AddRange(group.Take(256 - result.Count));
                    }
                }
                else result.Add(Parse(word));
            }
            return result;
        }
        var explicitRows = Expand(grid.Get("grid-template-rows"));
        var implicitRows = Expand(grid.Get("grid-auto-rows"));
        if (implicitRows.Count == 0) implicitRows.Add(Parse("auto"));
        var result = new RowTrack[count];
        for (int i = 0; i < count; i++)
            result[i] = i < explicitRows.Count ? explicitRows[i] : implicitRows[(i - explicitRows.Count) % implicitRows.Count];
        return result;
    }
}
