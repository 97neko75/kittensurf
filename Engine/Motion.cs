using System.Globalization;
using System.Text.RegularExpressions;
namespace Kit;

public readonly record struct Frame(float X, float Y, float Opacity);
public sealed class Motion
{
    readonly Dictionary<string, SortedDictionary<float, Frame>> tracks = [];
    static readonly Regex Part = new(@"(translateX|translateY|opacity)\s*[:(]\s*(-?[\d.]+)", RegexOptions.NonBacktracking);
    static float Number(string text, float fallback = 0) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && float.IsFinite(n) ? Math.Clamp(n, -8192, 8192) : fallback;
    internal void Define(string name,IEnumerable<LibCss.Entry> events)
    {
        var track=new SortedDictionary<float,Frame>();
        string label="";
        float x=0,y=0,a=1;
        int depth=0;
        foreach(var e in events)
        {
            if(e.Event==6){depth++;continue;}
            if(e.Event==7){
                if(--depth==1)
                {
                    foreach(var part in label.Split(','))
                    {
                        var key=part.Trim();
                        float t=key switch{"from"=>0,"to"=>1,_ when key.EndsWith('%')=>Number(key[..^1],-1)/100,_=>-1};
                        if(t>=0&&t<=1&&track.Count<64)track[t]=new(x,y,a);
                    }
                    x=y=0;a=1;
                }
                continue;
            }
            if(e.Event is not (8 or 9 or 10))continue;
            if(depth==1){label=e.Text;continue;}
            if(depth!=2||LibCss.Property(e) is not {} prop)continue;
            if(prop.Key=="opacity")a=Math.Clamp(Number(prop.Value,1),0,1);
            if(prop.Key!="transform")continue;
            foreach(Match p in Part.Matches(prop.Value))
            {
                float value=Number(p.Groups[2].Value);
                if(p.Groups[1].Value=="translateX")x=value;
                if(p.Groups[1].Value=="translateY")y=value;
            }
        }
        if(track.Count>0&&tracks.Count<128)tracks[name]=track;
    }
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
