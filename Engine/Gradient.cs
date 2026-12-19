using System.Globalization;
namespace Kit;

// Direction uses CSS degrees (0 up, 90 right). Stop positions are fractions.
public record Gradient(float Degrees, string[] Colors, float[] Stops)
{
    internal static bool Angle(string token, out float angle)
    {
        angle = 0;
        string unit = token.EndsWith("turn") ? "turn" : token.EndsWith("deg") ? "deg" : token.EndsWith("rad") ? "rad" : "";
        if (!float.TryParse(token[..(token.Length - unit.Length)], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !float.IsFinite(value))
            return false;
        angle = (value * (unit switch
        {
            "turn" => 360,
            "rad" => 180 / MathF.PI,
            _ => 1
        })) % 360;
        return float.IsFinite(angle);
    }
    public static Gradient? Parse(string css)
    {
        if (css.Length > 2048 || !css.StartsWith("linear-gradient(") || !css.EndsWith(')'))
            return null;
        var args = ComputedValues.Split(css[16..^1], ',').Select(t => t.Trim()).ToArray();
        if (args.Length is < 2 or > 17)
            return null;
        float angle = args[0] switch
        {
            "to right" => 90,
            "to bottom" => 180,
            "to left" => 270,
            "to top" => 0,
            "to bottom right" => 135,
            "to top right" => 45,
            "to bottom left" => 225,
            "to top left" => 315,
            _ => float.NaN
        };
        int first = 0;
        if (!float.IsNaN(angle) || Angle(args[0], out angle))
            first = 1;
        else
            angle = 180;
        int count = args.Length - first;
        if (count < 2)
            return null;
        string[] colors = new string[count];
        float[] positions = new float[count];
        int previous = 0;
        for (int i = 0; i < count; i++)
        {
            var parts = ComputedValues.Split(args[first + i], ' ').ToArray();
            if (parts.Length is < 1 or > 2)
                return null;
            colors[i] = parts[0];
            if (parts.Length == 1 && i > 0 && i < count - 1)
                continue;
            float pos = i == 0 ? 0 : 1;
            if (parts.Length == 2)
            {
                if (!parts[1].EndsWith('%') || !float.TryParse(parts[1][..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct) || !float.IsFinite(pct))
                    return null;
                pos = Math.Clamp(pct / 100, 0, 1);
            }
            if (i > 0)
            {
                if (pos <= positions[previous])
                    return null;
                for (int k = previous + 1; k < i; k++)
                    positions[k] = positions[previous] + (pos - positions[previous]) * (k - previous) / (i - previous);
            }
            positions[i] = pos;
            previous = i;
        }
        if (positions[0] > 0)
        {
            colors = [colors[0], .. colors];
            positions = [0, .. positions];
        }
        if (positions[^1] < 1)
        {
            colors = [.. colors, colors[^1]];
            positions = [.. positions, 1];
        }
        return new(angle, colors, positions);
    }
}
