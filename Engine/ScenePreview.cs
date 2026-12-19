using System.Globalization;
using System.Text;
using System.Xml;

namespace Kit;

// Diagnostic SVG of the engine's display list. Text uses the host SVG font
// renderer, so this is a layout preview rather than a Windows pixel capture.
public static class ScenePreview
{
    public static void Write(Stream output, Layout scene, Css sheet, IReadOnlyDictionary<string, byte[]> images,
        float width, float height, double time = 0, IReadOnlyDictionary<string, Raster>? decoded = null)
    {
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, CloseOutput = false };
        using var xml = XmlWriter.Create(output, settings);
        const string ns = "http://www.w3.org/2000/svg";
        string N(float n) => n.ToString("0.###", CultureInfo.InvariantCulture);
        void Attr(string key, string value) => xml.WriteAttributeString(key, value);
        void Start(string name) => xml.WriteStartElement(name, ns);
        string Paint(string raw, string fallback)
        {
            if (raw == "none") return "none";
            if (!CssColor.TryArgb(raw, out int argb)) return fallback;
            if ((argb >>> 24) == 0) return "none";
            return $"#{(argb >> 16) & 255:x2}{(argb >> 8) & 255:x2}{argb & 255:x2}";
        }
        void PaintAlpha(string key, string raw)
        {
            if (CssColor.TryArgb(raw, out int argb) && (argb >>> 24) != 255)
                Attr(key + "-opacity", N((argb >>> 24) / 255f));
        }
        int gradientId = 0;
        void Rect(float x, float y, float w, float h, string fill, float radius = 0)
        {
            if (w <= 0 || h <= 0) return;
            string? gradientRef = null;
            if (Gradient.Parse(fill) is { } gradient)
            {
                string id = "gradient" + ++gradientId;
                float radians = gradient.Degrees * MathF.PI / 180;
                float dx = MathF.Sin(radians) / 2, dy = -MathF.Cos(radians) / 2;
                Start("defs"); Start("linearGradient"); Attr("id", id);
                Attr("x1", N(.5f - dx)); Attr("y1", N(.5f - dy)); Attr("x2", N(.5f + dx)); Attr("y2", N(.5f + dy));
                for (int j = 0; j < gradient.Colors.Length; j++)
                {
                    Start("stop"); Attr("offset", N(gradient.Stops[j]));
                    Attr("stop-color", Paint(gradient.Colors[j], "#000000"));
                    if (CssColor.TryArgb(gradient.Colors[j], out int color))
                        Attr("stop-opacity", N((color >>> 24) / 255f));
                    xml.WriteEndElement();
                }
                xml.WriteEndElement(); xml.WriteEndElement();
                gradientRef = "url(#" + id + ")";
            }
            Start("rect"); Attr("x", N(x)); Attr("y", N(y)); Attr("width", N(w)); Attr("height", N(h));
            Attr("fill", gradientRef ?? Paint(fill, "none")); if (gradientRef == null) PaintAlpha("fill", fill);
            if (radius > 0) Attr("rx", N(radius)); xml.WriteEndElement();
        }
        Dictionary<string, byte[]> converted = [];
        void Image(string key, float x, float y, float w, float h)
        {
            if (!images.TryGetValue(key, out var data) || w <= 0 || h <= 0) return;
            if (ImageDecoding.IsWebP(data))
            {
                if (decoded == null || !decoded.TryGetValue(key, out var bitmap)) return;
                if (!converted.TryGetValue(key, out var png)) converted[key] = png = bitmap.EncodePng();
                data = png;
            }
            string mime = Raster.IsPng(data) ? "image/png" : data is [255, 216, ..] ? "image/jpeg" :
                data is [71, 73, 70, ..] ? "image/gif" : ImageDecoding.IsWebP(data) ? "image/webp" : SvgRaster.LooksLikeSvg(data) ? "image/svg+xml" : "image/bmp";
            Start("image"); Attr("x", N(x)); Attr("y", N(y)); Attr("width", N(w)); Attr("height", N(h));
            Attr("preserveAspectRatio", "none"); Attr("href", "data:" + mime + ";base64," + Convert.ToBase64String(data)); xml.WriteEndElement();
        }
        Start("svg"); Attr("width", N(width)); Attr("height", N(height)); Attr("viewBox", $"0 0 {N(width)} {N(height)}");
        Rect(0, 0, width, height, "white");
        if (scene.Items.FirstOrDefault(d => d.Node.Tag == "body" && d.Text == null) is { } body)
            Rect(0, 0, width, height, body.Style.Get("background-color", "none"));
        foreach (int i in scene.Visible(0, height, time))
        {
            var (d, alpha) = scene.At(i, time);
            if (d.W <= 0 || d.H <= 0 || d.X >= width || d.X + d.W <= 0 || alpha <= 0) continue;
            var s = d.Style;
            Start("g");
            Attr("opacity", N(Math.Clamp(alpha * s.Px("opacity", 1, 1), 0, 1)));
            if (scene.Clip(i) is { } clip)
            {
                string id = "clip" + i;
                Attr("clip-path", "url(#" + id + ")");
                Start("defs"); Start("clipPath"); Attr("id", id);
                Rect(clip.X, clip.Y, clip.W, clip.H, "white");
                xml.WriteEndElement(); xml.WriteEndElement();
            }
            if (d.Image != null) Image(d.Image, d.X, d.Y, d.W, d.H);
            else if (d.Text != null)
            {
                Start("text"); Attr("x", N(d.X)); Attr("y", N(d.Y + (d.H - s.Size) / 2 + s.Size * .82f));
                Attr("font-size", N(s.Size)); Attr("font-family", "Arial, sans-serif");
                Attr("fill", Paint(s.Get("color"), "#1d262d")); PaintAlpha("fill", s.Get("color"));
                if (s.Get("font-weight") is "bold" or "600" or "700" or "800") Attr("font-weight", "bold");
                xml.WriteAttributeString("xml", "space", null, "preserve");
                string clean = new(d.Text.Where(c => XmlConvert.IsXmlChar(c) || char.IsSurrogate(c)).ToArray());
                xml.WriteString(clean); xml.WriteEndElement();
            }
            else
            {
                if (d.Node.Tag != "body") Rect(d.X, d.Y, d.W, d.H, s.Get("background-color", "none"),
                    Style.Length(s.Get("border-radius").Split(' ')[0], d.W, s.Size, 0));
                if (CssResources.ImageUrl(s.Get("background-image")) is { } bg)
                    Image(bg, d.X, d.Y, d.W, d.H);
                if(Forms.Field(d.Node) && d.W>14 && d.H>0)
                {
                    var caption=Forms.Caption(d.Node);
                    var color=Forms.Disabled(d.Node)||Forms.Value(d.Node)==""&&d.Node["placeholder"]!=""?"#777777":s.Get("color");
                    int max=Math.Max(1,(int)((d.W-14)/Math.Max(1,s.Size*.55f)));
                    if(caption.Length>max)caption=string.Concat(caption.EnumerateRunes().Take(max-1))+"…";
                    Start("text");Attr("x",N(d.X+7));Attr("y",N(d.Y+d.H/2+s.Size*.32f));
                    Attr("font-size",N(s.Size));Attr("font-family","Arial, sans-serif");Attr("fill",Paint(color,"#1d262d"));
                    xml.WriteString(new string(caption.Where(c=>XmlConvert.IsXmlChar(c)||char.IsSurrogate(c)).ToArray()));
                    xml.WriteEndElement();
                }
                if (d.Content && d.Node.Tag == "svg")
                {
                    var box = VectorArt.Box(d.Node);
                    float scale = Math.Min(d.W / box.Width, d.H / box.Height);
                    float x = d.X + (d.W - box.Width * scale) / 2, y = d.Y + (d.H - box.Height * scale) / 2;
                    foreach (var shape in VectorArt.Build(d.Node, sheet, s))
                    {
                        Start("path");
                        string Point(System.Numerics.Vector2 p) => N(x + (p.X - box.X) * scale) + " " + N(y + (p.Y - box.Y) * scale);
                        Attr("d", string.Join(" ", shape.Paths.Select(c => "M " + string.Join(" L ", c.Points.Select(Point)) + (c.Closed ? " Z" : ""))));
                        Attr("fill", Paint(shape.Fill, "none")); PaintAlpha("fill", shape.Fill);
                        Attr("stroke", Paint(shape.Stroke, "none")); PaintAlpha("stroke", shape.Stroke);
                        Attr("stroke-width", N(shape.Width * scale)); Attr("opacity", N(shape.Opacity)); xml.WriteEndElement();
                    }
                }
            }
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
    }
}
