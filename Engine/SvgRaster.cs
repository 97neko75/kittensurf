using System.Numerics;
using System.Text;

namespace Kit;

// Rasterizes the same bounded SVG geometry used for inline vectors. This runs
// inside the image worker for network images.
public static class SvgRaster
{
    public static bool LooksLikeSvg(byte[] bytes)
    {
        if (bytes.Length < 5 || bytes.Length > 2000000) return false;
        string prefix = Encoding.UTF8.GetString(bytes, 0, Math.Min(1024, bytes.Length)).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        return prefix.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) ||
            prefix.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) && prefix.Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }
    public static Raster Decode(byte[] bytes)
    {
        var root = Html.Document(Encoding.UTF8.GetString(bytes));
        var svg = root.Tree().FirstOrDefault(n => n.Tag == "svg") ?? throw new InvalidDataException("无 SVG 根元素");
        var box = VectorArt.Box(svg);
        int width = (int)Math.Clamp(Style.Length(svg["width"], box.Width, 16, box.Width), 1, 1024);
        int height = (int)Math.Clamp(Style.Length(svg["height"], box.Height, 16, box.Height), 1, 1024);
        int w = width * 2, h = height * 2;
        byte[] pixels = new byte[w * h * 4];
        var sheet = new Css(string.Join("\n", root.Tree().Where(n => n.Tag == "style").Select(n => n.Content)));
        var style = sheet.Compute(svg, null);
        var shapes = VectorArt.Build(svg, sheet, style);
        float scale = Math.Min(w / box.Width, h / box.Height);
        float ox = (w - box.Width * scale) / 2 - box.X * scale;
        float oy = (h - box.Height * scale) / 2 - box.Y * scale;
        Vector2 Map(Vector2 p) => new(p.X * scale + ox, p.Y * scale + oy);
        void Blend(int x, int y, int color, float opacity)
        {
            if (x < 0 || y < 0 || x >= w || y >= h) return;
            int at = (y * w + x) * 4;
            float a = ((uint)color >> 24) / 255f * Math.Clamp(opacity, 0, 1);
            float old = pixels[at + 3] / 255f;
            float outA = a + old * (1 - a);
            if (outA <= 0) return;
            for (int c = 0; c < 3; c++)
                pixels[at + c] = (byte)Math.Clamp((int)MathF.Round((((color >> (c * 8)) & 255) * a +
                    pixels[at + c] * old * (1 - a)) / outA), 0, 255);
            pixels[at + 3] = (byte)Math.Clamp((int)MathF.Round(outA * 255), 0, 255);
        }
        int work = 0;
        foreach (var shape in shapes)
        {
            var paths = shape.Paths.Select(p => (points: p.Points.Select(Map).ToArray(), p.Closed)).ToArray();
            if (CssColor.TryArgb(shape.Fill, out int fill) && shape.Fill != "none")
            {
                for (int y = 0; y < h; y++)
                {
                    float scan = y + .5f;
                    List<(float x, int direction)> crossings = [];
                    foreach (var (points, _) in paths)
                    {
                        if ((work += points.Length) > 40000000) throw new InvalidDataException("SVG 绘制超限");
                        for (int i = 0; i < points.Length; i++)
                        {
                            var a = points[i]; var b = points[(i + 1) % points.Length];
                            if ((a.Y <= scan && b.Y > scan) || (b.Y <= scan && a.Y > scan))
                                crossings.Add((a.X + (scan - a.Y) * (b.X - a.X) / (b.Y - a.Y), b.Y > a.Y ? 1 : -1));
                        }
                    }
                    crossings.Sort((a, b) => a.x.CompareTo(b.x));
                    int winding = 0;
                    float start = 0;
                    foreach (var (x, direction) in crossings)
                    {
                        bool wasInside = shape.EvenOdd ? (winding & 1) != 0 : winding != 0;
                        winding += direction;
                        bool inside = shape.EvenOdd ? (winding & 1) != 0 : winding != 0;
                        if (!wasInside && inside) start = x;
                        if (wasInside && !inside)
                            for (int px = Math.Max(0, (int)MathF.Ceiling(start - .5f)); px < Math.Min(w, (int)MathF.Ceiling(x - .5f)); px++)
                                Blend(px, y, fill, shape.Opacity);
                    }
                }
            }
            if (shape.Width > 0 && CssColor.TryArgb(shape.Stroke, out int stroke) && shape.Stroke != "none")
            {
                float radius = Math.Clamp(shape.Width * scale / 2, .5f, 256);
                foreach (var (points, closed) in paths)
                for (int i = 0; i < points.Length - (closed ? 0 : 1); i++)
                {
                    var a = points[i]; var b = points[(i + 1) % points.Length]; var delta = b - a;
                    float len = delta.LengthSquared();
                    int x0 = Math.Clamp((int)MathF.Floor(Math.Min(a.X, b.X) - radius), 0, w);
                    int x1 = Math.Clamp((int)MathF.Ceiling(Math.Max(a.X, b.X) + radius), 0, w);
                    int y0 = Math.Clamp((int)MathF.Floor(Math.Min(a.Y, b.Y) - radius), 0, h);
                    int y1 = Math.Clamp((int)MathF.Ceiling(Math.Max(a.Y, b.Y) + radius), 0, h);
                    if ((work += (x1 - x0) * (y1 - y0)) > 40000000) throw new InvalidDataException("SVG 绘制超限");
                    for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        var p = new Vector2(x + .5f, y + .5f);
                        float t = len > 0 ? Math.Clamp(Vector2.Dot(p - a, delta) / len, 0, 1) : 0;
                        if (Vector2.DistanceSquared(p, a + delta * t) <= radius * radius) Blend(x, y, stroke, shape.Opacity);
                    }
                }
            }
        }
        byte[] result = new byte[Raster.Size(width, height)];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int dest = (y * width + x) * 4;
            int[] offsets = [((y * 2) * w + x * 2) * 4, ((y * 2) * w + x * 2 + 1) * 4,
                ((y * 2 + 1) * w + x * 2) * 4, ((y * 2 + 1) * w + x * 2 + 1) * 4];
            int alpha = offsets.Sum(i => (int)pixels[i + 3]);
            if (alpha == 0) continue;
            for (int c = 0; c < 3; c++) result[dest + c] = (byte)(offsets.Sum(i => pixels[i + c] * pixels[i + 3]) / alpha);
            result[dest + 3] = (byte)((alpha + 2) / 4);
        }
        return new(width, height, result);
    }
}
