using System.Globalization;
using System.Text.RegularExpressions;
namespace Kit;

public readonly record struct Frame(float X, float Y, float Opacity);
public sealed class Motion
{
    readonly Dictionary<string, SortedDictionary<float, Frame>> tracks = [];
    static readonly Regex Keyframes = new(@"@keyframes\s+([\w-]+)\s*\{((?:[^{}]*\{[^{}]*\})+\s*)\}", RegexOptions.NonBacktracking);
    static readonly Regex Step = new(@"(from|to|[\d.]+%)\s*\{([^{}]*)\}", RegexOptions.NonBacktracking);
    static readonly Regex Part = new(@"(translateX|translateY|opacity)\s*[:(]\s*(-?[\d.]+)", RegexOptions.NonBacktracking);
    static float Number(string text, float fallback = 0) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && float.IsFinite(n) ? Math.Clamp(n, -8192, 8192) : fallback;
    public string Extract(string css) => Keyframes.Replace(css, m =>
    {
        var track = new SortedDictionary<float, Frame>();
        foreach (Match step in Step.Matches(m.Groups[2].Value))
        {
            var label = step.Groups[1].Value;
            float t = label switch
            {
                "from" => 0,
                "to" => 1,
                _ => Number(label.TrimEnd('%')) / 100
            };
            float x = 0, y = 0, a = 1;
            foreach (Match p in Part.Matches(step.Groups[2].Value))
            {
                var value = Number(p.Groups[2].Value);
                switch (p.Groups[1].Value)
                {
                    case "translateX":
                        x = value;
                        break;
                    case "translateY":
                        y = value;
                        break;
                    case "opacity":
                        a = Math.Clamp(value, 0, 1);
                        break;
                }
            }
            track[t] = new(x, y, a);
            if (track.Count >= 64)
                break;
        }
        if (track.Count > 0 && tracks.Count < 128)
            tracks[m.Groups[1].Value] = track;
        return "";
    });
    public Func<double, Frame>? Bind(string spec)
    {
        if (string.IsNullOrEmpty(spec))
            return null;
        var parts = spec.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var name = parts.FirstOrDefault(tracks.ContainsKey);
        if (name == null)
            return null;
        var track = tracks[name];
        var duration = parts.FirstOrDefault(v => v.Length > 1 && char.IsAsciiDigit(v[0]) && v.EndsWith('s')) ?? "0s";
        float ms = duration.EndsWith("ms") ? Number(duration[..^2]) : Number(duration[..^1]) * 1000;
        if (ms <= 0)
            return null;
        bool alternate = parts.Contains("alternate"), repeat = parts.Contains("infinite"), keep = parts.Contains("forwards"), linear = parts.Contains("linear");
        return time =>
        {
            double phase = Math.Max(0, time) / ms;
            if (!repeat && phase >= 1)
                return keep ? track.Last().Value : new(0, 0, 1);
            float t = (float)(phase % 1);
            if (alternate && Math.Floor(phase) % 2 == 1)
                t = 1 - t;
            float prev = 0;
            Frame from = new(0, 0, 1);
            foreach (var (at, to) in track)
            {
                if (t <= at)
                {
                    float k = at == prev ? 1 : (t - prev) / (at - prev);
                    if (!linear)
                        k = k * k * (3 - 2 * k);
                    return new(from.X + (to.X - from.X) * k, from.Y + (to.Y - from.Y) * k, from.Opacity + (to.Opacity - from.Opacity) * k);
                }
                prev = at;
                from = to;
            }
            return from;
        };
    }
}
