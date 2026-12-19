using Kit;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text;
using LayoutTree = Kit.Layout;
namespace Kittensurf;

sealed partial class Surface : Control
{
    public Page? Document;
    public LayoutTree? Scene;
    public Action<string, bool>? Follow;
    public Action<string>? HoverLink;
    public int Offset;
    public float Zoom = 1;
    readonly Dictionary<(float, FontStyle, string), Font> fonts = [];
    readonly Dictionary<string, Bitmap> images = [];
    readonly StringFormat format = (StringFormat)StringFormat.GenericTypographic.Clone();
    readonly List<(int first, int last)> hits = [];
    int current = -1;
    string search = "";
    readonly System.Windows.Forms.Timer animation = new() { Interval = 25 };
    readonly System.Windows.Forms.Timer resizeTimer = new() { Interval = 120 };
    readonly System.Windows.Forms.Timer imageTimer = new() { Interval = 75 };
    CancellationTokenSource imageCancellation = new();
    bool loadingImages;
    readonly System.Diagnostics.Stopwatch clock = new();
    readonly Dictionary<(string, Font), float> cache = [];
    public Surface()
    {
        resizeTimer.Tick += (_, _) =>
        {
            resizeTimer.Stop();
            if (Document == null || Width <= 0 || Height <= 0) return;
            if (Document.ResizeViewport(Width / Zoom, Height / Zoom)) Reflow();
        };
        imageTimer.Tick += async (_, _) =>
        {
            imageTimer.Stop();
            await UpdateImages();
        };
        animation.Tick += (_, _) =>
        {
            if (!Visible || Document == null)
                return;
            if (Document.Advance(clock.Elapsed.TotalMilliseconds))
            {
                ClearCanvas();
                if (Document.LayoutDirty)
                    Reflow();
                else
                    Invalidate();
            }
            if (Scene?.Animated == true)
                Invalidate();
            animation.Enabled = Visible && (Document.Scheduled || Scene?.Animated == true);
        };
        VisibleChanged += (_, _) => animation.Enabled = Visible && (Document?.Scheduled == true || Scene?.Animated == true);
        DoubleBuffered = !useVulkan;
        SetStyle(ControlStyles.Opaque, true);
        BackColor = Color.White;
        TabStop = true;
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
    }
    public void LoadPage(Page page, Dictionary<string, Raster>? decoded = null)
    {
        EndEdit(false);
        imageCancellation.Cancel();
        imageCancellation.Dispose();
        imageCancellation = new CancellationTokenSource();
        loadingImages = false;
        hovered = null;
        defaults.Clear();
        foreach (var field in page.Dom.Tree().Where(x => Forms.Field(x) || x.Tag == "option"))
            defaults[field] = (field.Attr.GetValueOrDefault("value"), field.Attr.ContainsKey("checked"), field.Attr.ContainsKey("selected"));
        if (!ReferenceEquals(Document, page))
            Document?.Dispose();
        Document = page;
        clock.Restart();
        page.EventTime = () => clock.Elapsed.TotalMilliseconds;
        ClearCanvas();
        ResetFonts();
        Offset = 0;
        search = "";
        ClearImages();
        if (decoded != null)
            foreach (var (key, raster) in decoded)
                images[key] = ImageCodec.FromPixels(raster);
        Reflow();
        JumpTo(page.Url);
    }
    void QueueImages()
    {
        if (!IsDisposed && Document != null)
        {
            imageTimer.Stop();
            imageTimer.Start();
        }
    }
    async Task UpdateImages()
    {
        var page = Document;
        var scene = Scene;
        if (page == null || scene == null || loadingImages || IsDisposed) return;
        loadingImages = true;
        var token = imageCancellation.Token;
        try
        {
            // Visible resources are queued first. Other images follow so an image
            // load event can reveal content that starts out hidden.
            var near = scene.Items.Where(d => d.Y + d.H >= Offset - Height / Zoom &&
                d.Y <= Offset + 2 * Height / Zoom).ToArray();
            var keys = near.SelectMany(d => new[] { d.Image, CssResources.ImageUrl(d.Style.Get("background-image")) })
                .Concat(page.Dom.DocumentTree().Where(n => n.Tag == "img").Select(n => n.ImageSource))
                .Where(key => !string.IsNullOrWhiteSpace(key) && !images.ContainsKey(key!))
                .Select(key => key!).Distinct(StringComparer.Ordinal).Take(512).ToArray();
            var loaded = await page.LoadAdditionalImagesAsync(keys, token);
            if (token.IsCancellationRequested || IsDisposed || !ReferenceEquals(Document, page)) return;
            foreach (var (key, raster) in loaded)
            {
                if (!images.ContainsKey(key)) images[key] = ImageCodec.FromPixels(raster);
            }
            bool changed = false;
            foreach (var node in page.Dom.DocumentTree().Where(n => n.Tag == "img").ToArray())
                if (images.TryGetValue(node.ImageSource, out var bitmap))
                    changed |= page.NotifyImageReady(node, bitmap.Width, bitmap.Height);
            if (loaded.Count > 0 || changed) Reflow();
            else if (keys.Any(page.CanLoadAdditionalImage)) QueueImages();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (ReferenceEquals(Document, page) && page.Log.Count < 64) page.Log.Add("动态图片 " + ex.Message); }
        finally { if (!token.IsCancellationRequested && ReferenceEquals(Document, page)) loadingImages = false; }
    }
    public void JumpTo(Uri u)
    {
        if (Document != null)
        {
            var id = u.Fragment.Length > 1 ? Uri.UnescapeDataString(u.Fragment[1..]) : "";
            bool changed = false;
            foreach (var n in Document.Dom.DocumentTree())
            {
                bool target = id != "" && n["id"] == id;
                if (n.Target != target)
                {
                    n.Target = target;
                    changed = true;
                }
            }
            if (changed)
                Reflow();
        }
        if (u.Fragment.Length > 1 && Scene != null && Scene.Anchors.TryGetValue(Uri.UnescapeDataString(u.Fragment[1..]), out float y))
            ScrollTo((int)y);
    }
    Font Face(Style s)
    {
        var f = FontStyle.Regular;
        if (s.Get("font-weight") is "bold" or "600" or "700" or "800" or "900")
            f |= FontStyle.Bold;
        if (s.Get("font-style") == "italic")
            f |= FontStyle.Italic;
        if (s.Get("text-decoration") == "underline")
            f |= FontStyle.Underline;
        var k = (MathF.Round(s.Size * Zoom * 2) / 2, f, s.Get("font-family").ToLowerInvariant() switch
        {
            "monospace" or "consolas" => "Consolas",
            "serif" or "georgia" => "Georgia",
            "sans-serif" or "system-ui" => "Segoe UI",
            _ => "Microsoft YaHei UI"
        });
        if (!fonts.TryGetValue(k, out var font))
            fonts[k] = font = new Font(k.Item3, k.Item1, f, GraphicsUnit.Pixel);
        return font;
    }
    public void Reflow()
    {
        if (Document == null || Width < 1)
            return;
        if (cache.Count > 30000)
            cache.Clear();
        using var g = CreateGraphics();
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        float Measure(string word, Style s)
        {
            var key = (word, Face(s));
            if (!cache.TryGetValue(key, out var w))
                cache[key] = w = g.MeasureString(word, key.Item2, PointF.Empty, format).Width;
            return w;
        }
        var tree = new LayoutTree(Document.Sheet, (t, s) => Measure(t, s) / Zoom, key => images.TryGetValue(key, out var b) ? (b.Width, b.Height) : (0, 0));
        tree.Run(Document.Dom, Width / Zoom, Height / Zoom);
        vectors.Clear();
        Scene = tree;
        animation.Enabled = Visible && (tree.Animated || Document.Scheduled);
        hits.Clear();
        current = -1;
        Find(search, 0);
        ScrollTo(Offset);
    }
    public int MaxScroll => Math.Max(0, (int)Math.Ceiling((Scene?.Height ?? 0) - Height / Zoom));
    public void ScrollTo(int y)
    {
        Offset = Math.Clamp(y, 0, MaxScroll);
        if (Scene != null)
            Scene.ScrollOffset = Offset;
        PlaceEditor();
        QueueImages();
        Invalidate();
    }
    public string Find(string term, int step)
    {
        if (Scene == null)
            return "";
        if (search != term || step == 0)
        {
            hits.Clear();
            current = -1;
            search = term;
            if (search.Length > 0)
            {
                var str = new StringBuilder();
                List<int> map = [];
                for (int i = 0; i < Scene.Items.Count; i++)
                {
                    var d = Scene.Items[i];
                    if (d.Text == null)
                        continue;
                    if (map.Count > 0)
                    {
                        var prev = Scene.Items[map[^1]];
                        if (d.X > prev.X + prev.W + 1 || d.Y >= prev.Y + prev.H)
                        {
                            str.Append(' ');
                            map.Add(i);
                        }
                    }
                    str.Append(d.Text);
                    foreach (char _ in d.Text)
                        map.Add(i);
                }
                string full = str.ToString();
                for (int i = 0; (i = full.IndexOf(term, i, StringComparison.OrdinalIgnoreCase)) >= 0; i += term.Length)
                    hits.Add((map[i], map[i + term.Length - 1]));
            }
        }
        if (hits.Count == 0)
        {
            Invalidate();
            return "0 / 0";
        }
        current = current < 0 ? 0 : (current + step + hits.Count) % hits.Count;
        ScrollTo((int)Scene.Items[hits[current].first].Y - 45);
        return $"{current + 1} / {hits.Count}";
    }
    static Color Parse(string s, Color fallback)
    {
        if (CssColor.TryArgb(s, out int argb))
            return Color.FromArgb(argb);
        if (s.Length is 0 or > 40)
            return fallback;
        try
        {
            var c = ColorTranslator.FromHtml(s);
            return c.IsEmpty || c.IsNamedColor && !c.IsKnownColor ? fallback : c;
        }
        catch { return fallback; }
    }
    (Color top, Color bottom) BackgroundColors()
    {
        string value = Scene?.Items.FirstOrDefault(d => d.Node.Tag == "body")?.Style.Get("background-color") ?? "";
        if (value.StartsWith("linear-gradient(") && value.EndsWith(')'))
        {
            var stops = value[16..^1].Split(',', StringSplitOptions.TrimEntries);
            if (stops.Length == 2)
                return (Parse(stops[0], Color.White), Parse(stops[1], Color.White));
        }
        var c = Parse(value, Color.White);
        return (c, c);
    }
    public uint FilterMode
    {
        get; private set;
    }
    public string CycleFilter()
    {
        FilterMode = (FilterMode + 1) % 3;
        Invalidate();
        return FilterMode switch
        {
            1 => "暖色",
            2 => "灰度",
            _ => "原色"
        };
    }
    public void PaintPage(Graphics g)
    {
        if (FilterMode == 0 || Width < 1 || Height < 1)
        {
            PaintNormal(g);
            return;
        }
        using var bitmap = new Bitmap(Width, Height);
        using (var raw = Graphics.FromImage(bitmap))
            PaintNormal(raw);
        var matrix = new System.Drawing.Imaging.ColorMatrix();
        if (FilterMode == 1)
        {
            matrix.Matrix00 = .91f;
            matrix.Matrix11 = .79f;
            matrix.Matrix22 = .60f;
        }
        else
        {
            matrix.Matrix00 = matrix.Matrix01 = matrix.Matrix02 = .2126f;
            matrix.Matrix10 = matrix.Matrix11 = matrix.Matrix12 = .7152f;
            matrix.Matrix20 = matrix.Matrix21 = matrix.Matrix22 = .0722f;
        }
        using var attributes = new System.Drawing.Imaging.ImageAttributes();
        attributes.SetColorMatrix(matrix);
        g.DrawImage(bitmap, ClientRectangle, 0, 0, Width, Height, GraphicsUnit.Pixel, attributes);
    }
    void PaintNormal(Graphics g)
    {
        var (top, bottom) = BackgroundColors();
        if (top == bottom || Height < 1)
            g.Clear(top);
        else
        {
            using var bg = new LinearGradientBrush(new Point(0, 0), new Point(0, Height), top, bottom);
            g.FillRectangle(bg, ClientRectangle);
        }
        ForegroundPage(g);
    }
    void ForegroundPage(Graphics g)
    {

        if (Scene == null)
            return;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(Color.White);
        var time = clock.Elapsed.TotalMilliseconds;
        foreach (int i in Scene.Visible(Offset, Offset + Height / Zoom, time))
        {
            var savedItem = g.Save();
            try
            {
            if (Scene.Clip(i) is { } clip)
                g.SetClip(new RectangleF(clip.X * Zoom, (clip.Y - Offset) * Zoom, clip.W * Zoom, clip.H * Zoom), CombineMode.Intersect);
            var (d, opacity) = Scene.At(i, time);
            opacity *= Math.Min(1, d.Style.Px("opacity", 1, 1));
            if (opacity == 0)
                continue;
            Color Alpha(Color c) => Color.FromArgb((int)(c.A * Math.Clamp(opacity, 0, 1)), c);

            if (d.Y + d.H < Offset || d.Y > Offset + Height / Zoom || d.W <= 0 || d.H <= 0)
                continue;
            var rect = new RectangleF(d.X * Zoom, (d.Y - Offset) * Zoom, d.W * Zoom, d.H * Zoom);
            if (d.Image != null && images.TryGetValue(d.Image, out var img))
            {
                PaintImage(g, img, rect, d.Style, opacity);
                continue;
            }
            var s = d.Style;
            var gradient = d.Text == null ? Gradient.Parse(s.Get("background-color")) : null;
            if ((d.Node.Tag != "body" || gradient != null) && s.ContainsKey("background-color") && (d.Text == null || s.Get("display") == "inline"))
            {
                brush.Color = Alpha(Parse(s.Get("background-color"), Color.Transparent));
                var radii = s.Get("border-radius").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                float r = Math.Min(Math.Min(rect.Width, rect.Height) / 2, radii.Length > 0 ? Style.Length(radii[0], d.W, s.Size, 0) * Zoom : 0);
                void Fill(Brush paint)
                {
                    if (r > 0)
                        g.FillRoundedRectangle(paint, rect, new SizeF(r, r));
                    else
                        g.FillRectangle(paint, rect);
                }
                if (gradient != null && rect.Width >= 1 && rect.Height >= 1)
                {
                    float radians = gradient.Degrees * MathF.PI / 180;
                    float dx = MathF.Sin(radians), dy = -MathF.Cos(radians);
                    float span = (Math.Abs(dx) * rect.Width + Math.Abs(dy) * rect.Height) / 2;
                    var cx = rect.X + rect.Width / 2;
                    var cy = rect.Y + rect.Height / 2;
                    var stops = gradient.Colors.Select(c => Alpha(Parse(c, Color.Transparent))).ToArray();
                    using var paint = new LinearGradientBrush(new PointF(cx - dx * span, cy - dy * span), new PointF(cx + dx * span, cy + dy * span), stops[0], stops[^1]);
                    paint.InterpolationColors = new ColorBlend { Colors = stops, Positions = gradient.Stops };
                    Fill(paint);
                }
                else
                    Fill(brush);
            }
            if (d.Text == null && CssResources.ImageUrl(s.Get("background-image")) is { } bgKey &&
                images.TryGetValue(bgKey, out var background))
                PaintBackground(g, background, rect, s, opacity);
            if (d.Text == null)
                PaintBorders(g, rect, s, Alpha);
            if (Forms.Field(d.Node))
                PaintField(g, d, rect);
            if (d.Node.Tag == "svg" && d.Content)
                PaintVector(g, d, rect, Alpha);
            if (d.Node.Tag == "canvas" && d.Content)
                Canvas(g, d.Node, rect);
            if (d.Text == null)
                continue;
            if (current >= 0 && i >= hits[current].first && i <= hits[current].last)
                g.FillRectangle(Brushes.Gold, rect);
            var font = Face(s);
            brush.Color = Alpha(Parse(s.Get("color"), Color.FromArgb(29, 38, 45)));
            g.DrawString(d.Text, font, brush, new PointF(rect.X, rect.Y + (rect.Height - font.GetHeight(g)) / 2), format);
            }
            finally { g.Restore(savedItem); }
        }
        if (Document != null && !Scene.Items.Any(d => d.Text?.Trim().Length > 0 || d.Image != null || Forms.Field(d.Node) || d.Node.Tag is "canvas" or "svg") && Document.Dom.Tree().Any(n => n.Tag == "script"))
        {
            using var note = new SolidBrush(Color.FromArgb(45, 57, 74));
            g.FillRectangle(Brushes.White, 0, 0, Width, 94);
            g.DrawString(Document.Title + "\n没有可显示的静态内容。此页可能需要脚本或网站验证。", Font, note, new RectangleF(18, 18, Math.Max(1, Width - 36), 72));
        }
        if (MaxScroll > 0)
        {
            float h = Math.Clamp(Height * Height / (Scene.Height * Zoom), Math.Min(24, Height), Height);
            brush.Color = Color.FromArgb(110, 74, 94, 99);
            g.FillRectangle(brush, Width - 7, (Height - h) * Offset / MaxScroll, 5, h);
        }
    }
    void PaintBorders(Graphics g, RectangleF rect, Style style, Func<Color, Color> alpha)
    {
        string[] sides = ["top", "right", "bottom", "left"];
        var specs = sides.Select(side => BorderSpec.Get(style, side)).ToArray();
        float[] widths = specs.Select(b => b.Pixels(rect.Width / Zoom, style.Size) * Zoom).ToArray();
        Color ColorFor(BorderSpec b) => alpha(Parse(b.Color.Equals("currentcolor", StringComparison.OrdinalIgnoreCase)
            ? style.Get("color", "black") : b.Color, Color.Black));
        if (widths.All(w => w <= 0)) return;
        if (specs.All(b => b == specs[0]) && widths[0] > 0)
        {
            using var pen = new Pen(ColorFor(specs[0]), Math.Clamp(widths[0], .1f, 100));
            if (specs[0].Kind == "dashed") pen.DashStyle = DashStyle.Dash;
            if (specs[0].Kind == "dotted") pen.DashStyle = DashStyle.Dot;
            pen.Alignment = PenAlignment.Inset;
            float radius = Math.Min(Math.Min(rect.Width, rect.Height) / 2,
                Style.Length(style.Get("border-radius").Split(' ')[0], rect.Width / Zoom, style.Size, 0) * Zoom);
            if (radius > 0) g.DrawRoundedRectangle(pen, rect, new SizeF(radius, radius));
            else g.DrawRectangle(pen, rect);
            return;
        }
        for (int i = 0; i < 4; i++)
        {
            if (widths[i] <= 0) continue;
            using var pen = new Pen(ColorFor(specs[i]), Math.Clamp(widths[i], .1f, 100));
            if (specs[i].Kind == "dashed") pen.DashStyle = DashStyle.Dash;
            if (specs[i].Kind == "dotted") pen.DashStyle = DashStyle.Dot;
            float half = widths[i] / 2;
            switch (i)
            {
                case 0: g.DrawLine(pen, rect.Left, rect.Top + half, rect.Right, rect.Top + half); break;
                case 1: g.DrawLine(pen, rect.Right - half, rect.Top, rect.Right - half, rect.Bottom); break;
                case 2: g.DrawLine(pen, rect.Left, rect.Bottom - half, rect.Right, rect.Bottom - half); break;
                case 3: g.DrawLine(pen, rect.Left + half, rect.Top, rect.Left + half, rect.Bottom); break;
            }
        }
    }
    void PaintImage(Graphics g, Image image, RectangleF box, Style style, float opacity)
    {
        var saved = g.Save();
        try
        {
            float radius = Style.Length(style.Get("border-radius").Split(' ')[0], box.Width / Zoom, style.Size, 0) * Zoom;
            radius = Math.Min(radius, Math.Min(box.Width, box.Height) / 2);
            if (radius > 0)
            {
                using var path = new GraphicsPath();
                float d = radius * 2;
                path.AddArc(box.Left, box.Top, d, d, 180, 90);
                path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
                path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
                path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.SetClip(path, CombineMode.Intersect);
            }
            else g.SetClip(box, CombineMode.Intersect);
            string fit = style.Get("object-fit", "fill");
            float w = box.Width, h = box.Height;
            if (fit is "cover" or "contain" or "none" or "scale-down")
            {
                float scale = fit == "cover" ? Math.Max(w / image.Width, h / image.Height) :
                    fit == "none" ? Zoom : Math.Min(w / image.Width, h / image.Height);
                if (fit == "scale-down") scale = Math.Min(Zoom, scale);
                w = image.Width * scale; h = image.Height * scale;
            }
            var position = style.Get("object-position", "50% 50%").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            float Pos(string value, float spare) => value switch
            {
                "left" or "top" => 0, "right" or "bottom" => spare, "center" => spare / 2,
                _ when value.EndsWith('%') => Style.Signed(value, spare, style.Size, 0),
                _ => Style.Signed(value, spare / Zoom, style.Size, 0) * Zoom
            };
            float x = box.X + Pos(position.ElementAtOrDefault(0) ?? "50%", box.Width - w);
            float y = box.Y + Pos(position.ElementAtOrDefault(1) ?? "50%", box.Height - h);
            if (opacity >= 1) g.DrawImage(image, new RectangleF(x, y, w, h));
            else
            {
                using var attributes = new System.Drawing.Imaging.ImageAttributes();
                var matrix = new System.Drawing.Imaging.ColorMatrix { Matrix33 = Math.Clamp(opacity, 0, 1) };
                attributes.SetColorMatrix(matrix);
                var dest = Rectangle.Round(new RectangleF(x, y, w, h));
                if (dest.Width > 0 && dest.Height > 0)
                    g.DrawImage(image, dest, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
            }
        }
        finally { g.Restore(saved); }
    }
    void PaintBackground(Graphics g, Image image, RectangleF box, Style style, float opacity)
    {
        if (box.Width <= 0 || box.Height <= 0 || image.Width <= 0 || image.Height <= 0) return;
        float w = image.Width * Zoom, h = image.Height * Zoom;
        string size = style.Get("background-size", "auto");
        if (size is "cover" or "contain")
        {
            float scale = size == "cover" ? Math.Max(box.Width / w, box.Height / h) : Math.Min(box.Width / w, box.Height / h);
            w *= scale; h *= scale;
        }
        else if (size != "auto")
        {
            var parts = size.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            float a = Style.Length(parts.ElementAtOrDefault(0) ?? "", box.Width / Zoom, style.Size, image.Width) * Zoom;
            float b = Style.Length(parts.ElementAtOrDefault(1) ?? "auto", box.Height / Zoom, style.Size, image.Height) * Zoom;
            if (parts.Length == 0) return;
            bool autoW = parts[0] == "auto", autoH = parts.Length < 2 || parts[1] == "auto";
            w = autoW && !autoH ? b * image.Width / image.Height : a;
            h = autoH && !autoW ? a * image.Height / image.Width : b;
        }
        if (w < .5f || h < .5f || !float.IsFinite(w + h)) return;
        var pos = style.Get("background-position", "0% 0%").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string px = pos.ElementAtOrDefault(0) ?? "0%", py = pos.ElementAtOrDefault(1) ?? "50%";
        if (px is "top" or "bottom") (px, py) = ("50%", px);
        float Position(string value, float spare) => value switch
        {
            "center" => spare / 2, "right" or "bottom" => spare, "left" or "top" => 0,
            _ when value.EndsWith('%') => Style.Signed(value, spare, style.Size, 0),
            _ => Style.Signed(value, spare / Zoom, style.Size, 0) * Zoom
        };
        float x = box.X + Position(px, box.Width - w), y = box.Y + Position(py, box.Height - h);
        string repeat = style.Get("background-repeat", "repeat");
        bool repeatX = repeat is "repeat" or "repeat-x", repeatY = repeat is "repeat" or "repeat-y";
        if (repeatX) x -= MathF.Ceiling((x - box.Left) / w) * w;
        if (repeatY) y -= MathF.Ceiling((y - box.Top) / h) * h;
        var saved = g.Save();
        try
        {
            g.SetClip(box, CombineMode.Intersect);
            using var attributes = new System.Drawing.Imaging.ImageAttributes();
            var matrix = new System.Drawing.Imaging.ColorMatrix { Matrix33 = Math.Clamp(opacity, 0, 1) };
            attributes.SetColorMatrix(matrix);
            int count = 0;
            for (float yy = y; yy < box.Bottom && count < 4096; yy += h)
            {
                for (float xx = x; xx < box.Right && count < 4096; xx += w)
                {
                    var dest = Rectangle.Round(new RectangleF(xx, yy, w, h));
                    if (dest.Width > 0 && dest.Height > 0)
                        g.DrawImage(image, dest, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
                    count++;
                    if (!repeatX) break;
                }
                if (!repeatY) break;
            }
        }
        finally { g.Restore(saved); }
    }
    bool useVulkan = !Environment.GetCommandLineArgs().Contains("--software");
    Vulkan? vk;
    public string Backend => vk != null ? "Vulkan compute + GDI+" : "CPU";
    protected override void OnHandleDestroyed(EventArgs e)
    {
        vk?.Dispose();
        vk = null;
        base.OnHandleDestroyed(e);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (useVulkan && Width > 0 && Height > 0 && Document != null)
        {
            try
            {
                if (vk?.Size != ClientSize)
                {
                    vk?.Dispose();
                    vk = new();
                    vk.Init(Handle, ClientSize);
                }
                var (top, bottom) = BackgroundColors();
                vk.Frame(g => { g.Clear(Color.Transparent); ForegroundPage(g); }, (uint)top.ToArgb(), (uint)bottom.ToArgb(), FilterMode);
                return;
            }
            catch (Exception ex)
            {
                Document.Log.Add("Vulkan fallback: " + ex.Message);
                vk?.Dispose();
                vk = null;
                useVulkan = false;
                DoubleBuffered = true;
            }
        }
        PaintPage(e.Graphics);
    }
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Document != null && Width > 0)
        {
            Reflow();
            resizeTimer.Stop();
            resizeTimer.Start();
        }
    }
    string? Link(MouseEventArgs e) => Scene?.Pick(e.X / Zoom, e.Y / Zoom + Offset, clock.Elapsed.TotalMilliseconds, true)?.Link;
    bool dragging;
    Node? pressed;
    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (e.Button == MouseButtons.Left && e.X >= Width - 12 && MaxScroll > 0)
        {
            dragging = Capture = true;
            OnMouseMove(e);
            return;
        }
        if (e.Button == MouseButtons.Right && Document != null)
        {
            var menu = new ContextMenuStrip();
            if (Link(e) is { } href && Uri.TryCreate(Document.BaseUrl, href, out var url))
            {
                menu.Items.Add("在新标签打开", null, (_, _) => Follow?.Invoke(href, true));
                menu.Items.Add("复制链接", null, (_, _) => CopyText(url.AbsoluteUri));
            }
            menu.Items.Add("复制页面地址", null, (_, _) => CopyText(Document.Url.AbsoluteUri));
            menu.Items.Add("复制可见文本", null, (_, _) => CopyText(VisibleText()));
            menu.Closed += (_, _) => menu.Dispose();
            menu.Show(this, e.Location);
            return;
        }
        if (e.Button == MouseButtons.Left)
        {
            pressed = Scene?.Pick(e.X / Zoom, e.Y / Zoom + Offset, clock.Elapsed.TotalMilliseconds)?.Node;
            if (pressed?.Tag == "#") pressed = pressed.Parent;
            if (pressed != null) Capture = true;
            return;
        }
        if (e.Button == MouseButtons.Middle && Link(e) is string link)
            Follow?.Invoke(link, true);
    }
    void ClickAt(MouseEventArgs e, Node target)
    {
        var hit = Scene?.Pick(e.X / Zoom, e.Y / Zoom + Offset, clock.Elapsed.TotalMilliseconds);
        if (hit == null) return;
        if (Activate(target)) return;
        if (Document?.Click(target) == true)
        {
            var href = hit.Link;
            bool canceled = Document.DefaultPrevented;
            ClearCanvas();
            Reflow();
            if (!canceled && href != null)
                Follow?.Invoke(href, ModifierKeys.HasFlag(Keys.Control));
            return;
        }
        if (Link(e) is string link)
            Follow?.Invoke(link, ModifierKeys.HasFlag(Keys.Control));
    }
    static void CopyText(string value)
    {
        if (value.Length == 0)
            return;
        try
        {
            Clipboard.SetText(value);
        }
        catch (System.Runtime.InteropServices.ExternalException) { System.Media.SystemSounds.Beep.Play(); }
    }
    string VisibleText()
    {
        var text = new StringBuilder();
        Draw? prior = null;
        if (Scene == null)
            return "";
        var stamp = clock.Elapsed.TotalMilliseconds;
        foreach (int index in Scene.Visible(Offset, Offset + Height / Zoom, stamp))
        {
            var item = Scene.At(index, stamp).item;
            if (item.Text == null || item.Y + item.H < Offset || item.Y > Offset + Height / Zoom)
                continue;
            if (prior != null)
            {
                if (item.Y >= prior.Y + prior.H || item.X < prior.X)
                    text.AppendLine();
                else if (item.X > prior.X + prior.W + 1)
                    text.Append(' ');
            }
            text.Append(item.Text);
            prior = item;
        }
        return text.ToString();
    }
    internal void TestClick(int x, int y)
    {
        var e = new MouseEventArgs(MouseButtons.Left, 1, x, y, 0);
        OnMouseDown(e);
        OnMouseUp(e);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragging) { dragging = Capture = false; pressed = null; return; }
        if (e.Button != MouseButtons.Left) return;
        var down = pressed;
        pressed = null;
        Capture = false;
        var up = Scene?.Pick(e.X / Zoom, e.Y / Zoom + Offset, clock.Elapsed.TotalMilliseconds)?.Node;
        if (up?.Tag == "#") up = up.Parent;
        if (down != null && down == up) ClickAt(e, down);
    }
    Node? hovered;
    void Hover(Node? node)
    {
        if (Document?.Sheet.UsesHover != true)
            return;
        if (node?.Tag == "#")
            node = node.Parent;
        if (node == hovered)
            return;
        for (var p = hovered; p != null; p = p.Parent)
            p.Hovered = false;
        hovered = node;
        for (var p = node; p != null; p = p.Parent)
            p.Hovered = true;
        Reflow();
    }
    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Hover(null);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging)
        {
            ScrollTo((int)(MaxScroll * (e.Y / (float)Math.Max(1, Height))));
            return;
        }
        var link = Link(e);
        var node = Scene?.Pick(e.X / Zoom, e.Y / Zoom + Offset, clock.Elapsed.TotalMilliseconds)?.Node;
        Hover(node);
        while (node != null && node.Tag is not ("button" or "summary" or "input" or "select" or "textarea") && node["onclick"] == "")
            node = node.Parent;
        Cursor = link == null && node == null ? Cursors.Default : Cursors.Hand;
        HoverLink?.Invoke(link ?? "");
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (ModifierKeys.HasFlag(Keys.Control))
            ScalePage(Math.Sign(e.Delta));
        else
            ScrollTo(Offset - e.Delta * 3 / 4);
    }
    void ResetFonts()
    {
        cache.Clear();
        foreach (var f in fonts.Values)
            f.Dispose();
        fonts.Clear();
    }
    public void ScalePage(int by)
    {
        EndEdit(true);
        ResetFonts();
        Zoom = by == 0 ? 1 : Math.Clamp(Zoom + by * .1f, .5f, 2.5f);
        Reflow();
        resizeTimer.Stop();
        resizeTimer.Start();
    }
    void ClearImages()
    {
        foreach (var b in images.Values)
            b.Dispose();
        images.Clear();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            EndEdit(false);
            Document?.Dispose();
            imageCancellation.Cancel();
            imageCancellation.Dispose();
            imageTimer.Dispose();
            animation.Dispose();
            resizeTimer.Dispose();
            ClearCanvas();
            ClearImages();
            foreach (var f in fonts.Values)
                f.Dispose();
            format.Dispose();
        }
        base.Dispose(disposing);
    }
}
