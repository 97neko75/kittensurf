using Kit;
using System.Drawing.Drawing2D;
namespace Kittensurf;

sealed partial class Surface
{
    readonly Dictionary<Node, List<VectorShape>> vectors = [];
    void PaintVector(Graphics g, Draw d, RectangleF rect, Func<Color, Color> alpha)
    {
        if (rect.Width <= 0 || rect.Height <= 0 || Document == null)
            return;
        var box = VectorArt.Box(d.Node);
        float k = Math.Min(rect.Width / box.Width, rect.Height / box.Height);
        var x = rect.Left + (rect.Width - box.Width * k) / 2;
        var y = rect.Top + (rect.Height - box.Height * k) / 2;
        var saved = g.Save();
        try
        {
            g.SetClip(rect, CombineMode.Intersect);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (!vectors.TryGetValue(d.Node, out var shapes))
                vectors[d.Node] = shapes = VectorArt.Build(d.Node, Document.Sheet, d.Style);
            foreach (var shape in shapes)
            {
                using var path = new GraphicsPath(shape.EvenOdd ? FillMode.Alternate : FillMode.Winding);
                foreach (var contour in shape.Paths)
                {
                    var points = contour.Points.Select(p => new PointF(x + (p.X - box.X) * k, y + (p.Y - box.Y) * k)).ToArray();
                    if (points.Any(p => Math.Abs(p.X) > 1000000 || Math.Abs(p.Y) > 1000000))
                        continue;
                    path.StartFigure();
                    path.AddLines(points);
                    if (contour.Closed)
                        path.CloseFigure();
                }
                if (path.PointCount == 0)
                    continue;
                Color Paint(string paint)
                {
                    var c = alpha(Parse(paint, Color.Transparent));
                    return Color.FromArgb((int)(c.A * shape.Opacity), c);
                }
                if (shape.Fill != "none")
                {
                    using var brush = new SolidBrush(Paint(shape.Fill));
                    g.FillPath(brush, path);
                }
                if (shape.Stroke != "none" && shape.Width > 0)
                {
                    using var pen = new Pen(Paint(shape.Stroke), Math.Clamp(shape.Width * k, 0.01f, 1024));
                    g.DrawPath(pen, path);
                }
            }
        }
        finally { g.Restore(saved); }
    }
}
