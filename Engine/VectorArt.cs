using System.Numerics;
using System.Globalization;
using System.Text.RegularExpressions;
namespace Kit;

public record Contour(Vector2[] Points, bool Closed);
public record VectorShape(List<Contour> Paths, string Fill, string Stroke, float Width, bool EvenOdd, float Opacity);
public static class VectorArt
{
    static readonly Regex Token = new(@"[a-zA-Z]|[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?", RegexOptions.NonBacktracking);
    static readonly Regex Transform = new(@"(translate|scale|matrix|rotate)\(([^()]*)\)", RegexOptions.NonBacktracking);
    static float Number(string token)
    {
        if (!float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) || !float.IsFinite(f) || Math.Abs(f) > 100000)
            throw new FormatException();
        return f;
    }
    static float[] Values(string value) => Token.Matches(value).Take(7).Select(m => Number(m.Value)).ToArray();
    public static (float X, float Y, float Width, float Height) Box(Node svg)
    {
        try
        {
            if (Values(svg["viewbox"]) is [var x, var y, >= 0.01f and var w, >= 0.01f and var h])
                return (x, y, w, h);
        }
        catch (FormatException) { }
        return (0, 0, Math.Max(1, Style.Length(svg["width"], 300, 16, 300)), Math.Max(1, Style.Length(svg["height"], 150, 16, 150)));
    }
    static Matrix3x2 Matrix(string value)
    {
        var result = Matrix3x2.Identity;
        foreach (Match match in Transform.Matches(value).Take(16))
        {
            var a = Values(match.Groups[2].Value);
            if (a.Length == 0)
                continue;
            var m = match.Groups[1].Value switch
            {
                "translate" => Matrix3x2.CreateTranslation(a[0], a.ElementAtOrDefault(1)),
                "scale" => Matrix3x2.CreateScale(a[0], a.Length > 1 ? a[1] : a[0]),
                "rotate" => Matrix3x2.CreateRotation(a[0] * MathF.PI / 180, new(a.ElementAtOrDefault(1), a.ElementAtOrDefault(2))),
                "matrix" when a.Length == 6 => new Matrix3x2(a[0], a[1], a[2], a[3], a[4], a[5]),
                _ => Matrix3x2.Identity
            };
            result = m * result;
        }
        return result;
    }
    // SVG endpoint arcs converted to center coordinates in a unit circle.
    static void Arc(Vector2 a, Vector2 b, float rx, float ry, float degrees, bool large, bool sweep, Action<Vector2> add)
    {
        rx = MathF.Abs(rx);
        ry = MathF.Abs(ry);
        if (rx < 0.001f || ry < 0.001f || a == b)
        {
            add(b);
            return;
        }
        var frame = Matrix3x2.CreateScale(rx, ry) * Matrix3x2.CreateRotation(degrees * MathF.PI / 180);
        if (!Matrix3x2.Invert(frame, out var inv))
        {
            add(b);
            return;
        }
        var u = Vector2.Transform((a - b) / 2, inv);
        float length = u.Length();
        if (length > 1)
        {
            frame = Matrix3x2.CreateScale(length) * frame;
            u /= length;
        }
        var center = new Vector2(-u.Y, u.X) * (large == sweep ? -1 : 1) * MathF.Sqrt(Math.Max(0, 1 / u.LengthSquared() - 1));
        float start = MathF.Atan2(u.Y - center.Y, u.X - center.X);
        float delta = MathF.Atan2(-u.Y - center.Y, -u.X - center.X) - start;
        if (sweep && delta < 0)
            delta += MathF.Tau;
        if (!sweep && delta > 0)
            delta -= MathF.Tau;
        for (int i = 1; i < 32; i++)
        {
            float angle = start + delta * i / 32;
            add((a + b) / 2 + Vector2.Transform(center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)), frame));
        }
        add(b);
    }
    static List<Contour> Geometry(Node n, Matrix3x2 matrix, Action charge)
    {
        List<Contour> paths = [];
        List<Vector2> line = [];
        void Add(Vector2 p)
        {
            charge();
            var v = Vector2.Transform(p, matrix);
            if (!(v.LengthSquared() < 1e12f))
                throw new FormatException();
            line.Add(v);
        }
        void End(bool closed)
        {
            if (line.Count >= 2)
                paths.Add(new(line.ToArray(), closed));
            line.Clear();
        }
        float F(string key) => Style.Signed(n[key], 100, 16, 0);
        switch (n.Tag)
        {
            case "rect":
                var x = F("x");
                var y = F("y");
                var w = F("width");
                var h = F("height");
                if (w > 0 && h > 0)
                {
                    Add(new(x, y));
                    Add(new(x + w, y));
                    Add(new(x + w, y + h));
                    Add(new(x, y + h));
                    End(true);
                }
                break;
            case "circle":
            case "ellipse":
                float rx = F(n.Tag == "circle" ? "r" : "rx"), ry = F(n.Tag == "circle" ? "r" : "ry");
                var center = new Vector2(F("cx"), F("cy"));
                if (rx > 0 && ry > 0)
                    for (int i = 0; i < 64; i++)
                    {
                        float angle = MathF.Tau * i / 64;
                        Add(center + new Vector2(rx * MathF.Cos(angle), ry * MathF.Sin(angle)));
                    }
                End(true);
                break;
            case "line":
                Add(new(F("x1"), F("y1")));
                Add(new(F("x2"), F("y2")));
                End(false);
                break;
            case "polygon":
            case "polyline":
            case "path":
                var data = n.Tag == "path" ? n["d"] : "M" + n["points"];
                if (data.Length > 65536)
                    break;
                var tokens = Token.Matches(data).Select(m => m.Value).ToArray();
                int pos = 0;
                float Read() => pos < tokens.Length ? Number(tokens[pos++]) : throw new FormatException();
                Vector2 point = default, start = default, control = default;
                char cmd = ' ', previous = ' ';
                while (pos < tokens.Length)
                {
                    if (char.IsAsciiLetter(tokens[pos][0]))
                        cmd = tokens[pos++][0];
                    var old = point;
                    var offset = char.IsLower(cmd) ? old : Vector2.Zero;
                    Vector2 Pair() => offset + new Vector2(Read(), Read());
                    var kind = char.ToUpperInvariant(cmd);
                    if (line.Count == 0 && kind != 'M')
                        Add(old);
                    switch (kind)
                    {
                        case 'M':
                            End(false);
                            Add(start = point = Pair());
                            cmd = cmd == 'm' ? 'l' : 'L';
                            break;
                        case 'L':
                            Add(point = Pair());
                            break;
                        case 'H':
                            Add(point = new(offset.X + Read(), old.Y));
                            break;
                        case 'V':
                            Add(point = new(old.X, offset.Y + Read()));
                            break;
                        case 'Z':
                            End(true);
                            point = start;
                            cmd = ' ';
                            break;
                        case 'A':
                            float ax = Read(), ay = Read(), rot = Read();
                            bool large = Read() != 0, sweep = Read() != 0;
                            Arc(old, point = Pair(), ax, ay, rot, large, sweep, Add);
                            break;
                        case 'C':
                        case 'S':
                        case 'Q':
                        case 'T':
                            bool cubic = kind is 'C' or 'S';
                            bool reflect = cubic ? previous is 'C' or 'S' : previous is 'Q' or 'T';
                            var first = kind is 'C' or 'Q' ? Pair() : reflect ? 2 * old - control : old;
                            control = cubic ? Pair() : first;
                            point = Pair();
                            for (int i = 1; i <= 16; i++)
                            {
                                float t = i / 16f, u = 1 - t;
                                Add(cubic ? u * u * u * old + 3 * u * u * t * first + 3 * u * t * t * control + t * t * t * point : u * u * old + 2 * u * t * first + t * t * point);
                            }
                            break;
                        default:
                            throw new FormatException();
                    }
                    previous = kind;
                }
                End(n.Tag == "polygon");
                break;
        }
        return paths;
    }
    public static List<VectorShape> Build(Node svg, Css sheet, Style style)
    {
        List<VectorShape> shapes = [];
        int budget = 32768, remaining = 2048;
        var root = svg;
        while (root.Parent != null) root = root.Parent;
        var ids = root.DocumentTree().Where(n => n["id"] != "").GroupBy(n => n["id"])
            .ToDictionary(g => g.Key, g => g.First());
        HashSet<Node> references = [];
        void Charge()
        {
            if (--budget < 0)
                throw new FormatException();
        }
        void Walk(Node n, Style parent, Matrix3x2 transform, string fill, string stroke, float width, bool even, float opacity, bool referenced = false)
        {
            if (--remaining < 0 || budget <= 0)
                return;
            try
            {
                var s = n == svg ? style : sheet.Compute(n, parent);
                if (s.Get("display") == "none" || s.Get("visibility") == "hidden")
                    return;
                string Prop(string key, string fallback) => s.Get(key, n.Attr.GetValueOrDefault(key, fallback));
                transform = Matrix(n["transform"]) * transform;
                fill = Prop("fill", fill);
                stroke = Prop("stroke", stroke);
                width = Style.Length(Prop("stroke-width", ""), 100, 16, width);
                even = Prop("fill-rule", even ? "evenodd" : "nonzero") == "evenodd";
                opacity *= Math.Clamp(Style.Length(Prop("opacity", ""), 1, 16, 1), 0, 1);
                if (n.Tag == "use")
                {
                    string href = n["href"] != "" ? n["href"] : n["xlink:href"];
                    if (!href.StartsWith('#') || !ids.TryGetValue(href[1..], out var target) || !references.Add(target))
                        return;
                    try
                    {
                        float x = Style.Signed(n["x"], 100, 16, 0), y = Style.Signed(n["y"], 100, 16, 0);
                        var shift = Matrix3x2.CreateTranslation(x, y);
                        if (target.Tag is "symbol" or "svg")
                        {
                            var box = Box(target);
                            float w = Style.Length(n["width"], box.Width, 16, box.Width);
                            float h = Style.Length(n["height"], box.Height, 16, box.Height);
                            float scale = Math.Min(w / box.Width, h / box.Height);
                            shift = Matrix3x2.CreateTranslation(-box.X, -box.Y) * Matrix3x2.CreateScale(scale) *
                                Matrix3x2.CreateTranslation(x + (w - box.Width * scale) / 2, y + (h - box.Height * scale) / 2);
                        }
                        Walk(target, s, shift * transform, fill, stroke, width, even, opacity, true);
                    }
                    finally { references.Remove(target); }
                    return;
                }
                if (n.Tag is "defs" or "symbol" && !referenced) return;
                if (n.Tag is "g" or "svg" or "a" or "symbol")
                {
                    foreach (var child in n.Children)
                    {
                        if (remaining <= 0 || budget <= 0)
                            break;
                        Walk(child, s, transform, fill, stroke, width, even, opacity);
                    }
                    return;
                }
                var paths = Geometry(n, transform, Charge);
                string Resolve(string paint) => paint.Equals("currentColor", StringComparison.OrdinalIgnoreCase) ? s.Get("color", "black") : paint;
                if (paths.Count > 0)
                    shapes.Add(new(paths, Resolve(fill), Resolve(stroke), width, even, opacity));
            }
            catch (FormatException) { }
        }
        Walk(svg, style, Matrix3x2.Identity, "black", "none", 1, false, 1);
        return shapes;
    }
}
