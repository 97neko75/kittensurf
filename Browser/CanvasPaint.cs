using Kit;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
namespace Kittensurf;

sealed partial class Surface
{
    readonly Dictionary<Node, Bitmap> canvases = [];
    void ClearCanvas()
    {
        foreach (var b in canvases.Values)
            b.Dispose();
        canvases.Clear();
    }
    void Canvas(Graphics output, Node n, RectangleF dest)
    {
        if (n.Canvas == null)
            return;
        if (!canvases.TryGetValue(n, out var bmp))
        {
            int width = (int)Math.Clamp(Style.Length(n["width"], 300, 16, 300), 1, 2048);
            int height = (int)Math.Clamp(Style.Length(n["height"], 150, 16, 150), 1, 2048);
            if (canvases.Values.Sum(b => b.Width * b.Height) + width * height > 12000000)
                return;
            bmp = canvases[n] = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var op in n.Canvas.Commands)
            {
                var a = op.Args;
                var t = op.Matrix;
                if (!t.IsIdentity && Math.Abs(t.GetDeterminant()) < 0.000001f)
                    continue;
                using var transform = new Matrix(t.M11, t.M12, t.M21, t.M22, t.M31, t.M32);
                g.Transform = transform;
                var color = Parse(op.Color, Color.Black);
                using var brush = new SolidBrush(Color.FromArgb((int)(color.A * op.Alpha), color));
                using var pen = new Pen(brush, op.Width);
                switch (op.Kind)
                {
                    case "fillRect":
                        g.FillRectangle(brush, a[0], a[1], a[2], a[3]);
                        break;
                    case "strokeRect":
                        g.DrawRectangle(pen, a[0], a[1], a[2], a[3]);
                        break;
                    case "clearRect":
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.FillRectangle(Brushes.Transparent, a[0], a[1], a[2], a[3]);
                        g.CompositingMode = CompositingMode.SourceOver;
                        break;
                    case "fillText":
                        using (var font = new Font("Microsoft YaHei UI", op.Width, GraphicsUnit.Pixel))
                            g.DrawString(op.Text, font, brush, a[0], a[1] - op.Width, format);
                        break;
                    case "fill":
                    case "stroke":
                        PointF[] points = new PointF[a.Length / 2];
                        for (int i = 0; i < points.Length; i++)
                            points[i] = new(a[i * 2], a[i * 2 + 1]);
                        if (op.Kind == "stroke")
                            g.DrawLines(pen, points);
                        else if (points.Length >= 3)
                            g.FillPolygon(brush, points);
                        break;
                }
            }
        }
        output.DrawImage(bmp, dest);
    }
}
