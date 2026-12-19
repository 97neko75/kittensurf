using Kit;
using System.Net;
namespace Kittensurf;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--image-worker"])
            return Worker.MainLoop(ImageCodec.Decode);
        if (args is ["--session-worker"])
            return Worker.SessionLoop();
        if (args is ["--script-worker"])
            return Worker.MainLoop(scripts: true);
        if (args is ["--module-scan-worker"]) return Worker.MainLoop(modules: true);
        if (args is ["--parse-worker"])
            return Worker.MainLoop();
        ApplicationConfiguration.Initialize();
        if (args.Contains("--check-sites"))
            return Surface.CheckSites();
        if (args.Contains("--check-gpu"))
        {
            try
            {
                return Vulkan.Probe() ? 0 : 7;
            }
            catch { return 8; }
        }
        if (args.Contains("--check-worker"))
        {
            try
            {
                if (Worker.Parse("<p id=x>ok</p>", default).GetAwaiter().GetResult().Find("x")?.Content != "ok")
                    return 6;
                var testImage = Worker.Image(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgZGJmAQAAGQAL51pGpAAAAABJRU5ErkJggg=="), default).GetAwaiter().GetResult();
                return testImage.Pixels.SequenceEqual(new byte[] { 3, 2, 1, 4 }) ? 0 : 10;
            }
            catch { return 5; }
        }
        if (args.Contains("--check-quickjs"))
        {
            try
            {
                var uri = new Uri(Path.Combine(AppContext.BaseDirectory, "Examples", "test.html"));
                using var page = Loader.Load(uri, default, localScript: true).GetAwaiter().GetResult();
                using var view = new Surface { Size = new(400, 300) };
                view.CreateControl();
                view.LoadPage(page);
                var box = view.Scene!.Items.Single(d => d.Node["id"] == "app" && d.Text == null);
                int x = (int)(box.X + 50), y = (int)(box.Y + 50);
                using var bitmap = new Bitmap(400, 300);
                void Paint() { using var g = Graphics.FromImage(bitmap); view.PaintPage(g); }
                Paint();
                if (bitmap.GetPixel(x, y).ToArgb() != Color.Blue.ToArgb()) return 21;
                if (!page.Log.Any(s => s.Contains("JS 跑起来了！"))) return 22;
                view.TestClick(x, y);
                Paint();
                return bitmap.GetPixel(x, y).ToArgb() == Color.Red.ToArgb() ? 0 : 23;
            }
            catch { return 24; }
        }
        if (args.Contains("--check"))
        {
            try
            {
                using var view = new Surface { Size = new(1100, 720) };
                view.CreateControl();
                view.LoadPage(Demo.Open(new("kit://lab/")));
                using var bmp = new Bitmap(1100, 720);
                using (var g = Graphics.FromImage(bmp))
                    view.PaintPage(g);
                if (view.Scene!.Items.Count < 40 || view.Find("42", 1) == "0 / 0" || bmp.GetPixel(400, 100).ToArgb() == Color.White.ToArgb())
                    return 2;
                view.Width = 480;
                view.ScalePage(1);
                if (view.MaxScroll <= 0)
                    return 3;
                view.Size = new(1100, 720);
                view.ScalePage(0);
                var studio = Demo.Open(new("kit://studio/"));
                view.LoadPage(studio);
                using (var g = Graphics.FromImage(bmp))
                    view.PaintPage(g);
                if (studio.Log.Count != 0 || !view.Scene!.Animated || !studio.Click(studio.Dom.Find("next")!) || studio.Dom.Find("total")!.Content != "1")
                    return 4;
                var workshop = Demo.Open(new("kit://workshop/"));
                view.LoadPage(workshop);
                using (var g = Graphics.FromImage(bmp))
                    view.PaintPage(g);
                if (workshop.Log.Count != 0 || !view.CheckEditor())
                    return 9;
                var pulse = Demo.Open(new("kit://pulse/"));
                view.LoadPage(pulse);
                if (!pulse.Click(pulse.Dom.Find("next")!) || pulse.Dom.Find("level")!.Content != "91")
                    return 13;
                view.Reflow();
                using (var g = Graphics.FromImage(bmp))
                    view.PaintPage(g);
                var board = Demo.Open(new("kit://board/"));
                view.LoadPage(board);
                using (var g = Graphics.FromImage(bmp))
                    view.PaintPage(g);
                if (board.Log.Count > 0 || view.Scene!.Items.Count(d => d.Node.Tag == "article") != 3)
                    return 12;
                var sky = Demo.Open(new("kit://sky/"));
                view.LoadPage(sky);
                if (!sky.Advance(16) || sky.Log.Count > 0)
                    return 11;
                for (int i = 0; i < 3; i++)
                {
                    using var g = Graphics.FromImage(bmp);
                    view.PaintPage(g);
                    view.CycleFilter();
                }
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        var first=args.FirstOrDefault(a => !a.StartsWith("--"));
        Application.Run(args.Contains("--compat-web") ? new CompatibilityWindow(first) : new Window(first));
        return 0;
    }
}
class BrowserTab : TabPage
{
    public Surface View = new() { Dock = DockStyle.Fill };
    public History Stack = new();
    public CancellationTokenSource? Loading;
    public string Address = "", Info = "";
    public BrowserTab()
    {
        Controls.Add(View);
        Text = "加载中…";
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            Loading?.Cancel();
        base.Dispose(disposing);
    }
}
class Window : Form
{
    readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    readonly ToolStrip bar = new() { GripStyle = ToolStripGripStyle.Hidden, Padding = new(6, 5, 6, 5), BackColor = Color.FromArgb(234, 242, 238) };
    readonly ToolStrip find = new() { GripStyle = ToolStripGripStyle.Hidden, Visible = false };
    readonly ToolStripTextBox address = new() { AutoSize = false, Width = 280, BorderStyle = BorderStyle.FixedSingle };
    readonly ToolStripTextBox term = new() { AutoSize = false, Width = 240 };
    readonly ToolStripLabel result = new();
    readonly ToolStripStatusLabel status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripButton back, forward, star;
    readonly ToolStripDropDownButton favorites = new("收藏夹");
    readonly string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "kittensurf", "favorites.txt");
    readonly List<string> closed = [];
    readonly List<string> saved = [];
    BrowserTab? Active => tabs.SelectedTab as BrowserTab;
    public Window(string? first)
    {
        Text = "kittensurf";
        ClientSize = new(1150, 780);
        MinimumSize = new(680, 450);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10);
        var footer = new StatusStrip();
        footer.Items.Add(status);
        Controls.AddRange([tabs, find, bar, footer]);
        ToolStripButton Add(ToolStrip strip, string title, Action run)
        {
            var b = new ToolStripButton(title) { DisplayStyle = ToolStripItemDisplayStyle.Text, AutoToolTip = false };
            b.Click += (_, _) => run();
            strip.Items.Add(b);
            return b;
        }
        back = Add(bar, "←", () => Travel(-1));
        forward = Add(bar, "→", () => Travel(1));
        Add(bar, "刷新", Reload);
        Add(bar, "主页", () => Go("kit://home/"));
        bar.Items.Add(address);
        Add(bar, "前往", () => Go(address.Text));
        Add(bar, "兼容打开", () => new CompatibilityWindow(address.Text).Show());
        star = Add(bar, "☆", Favorite);
        bar.Items.Add(favorites);
        Add(bar, "＋", () => New());
        Add(bar, "关闭", CloseTab);
        var menu = new ToolStripDropDownButton("菜单");
        bar.Items.Add(menu);
        void Item(string label, Action f) => menu.DropDownItems.Add(label, null, (_, _) => f());
        Item("打开 HTML   Ctrl+O", Open);
        Item("响应式排版演示 · Orbit", () => New(Path.Combine(AppContext.BaseDirectory, "Examples", "orbit.html")));
        Item("查找   Ctrl+F", Search);
        Item("全屏   F11", Fullscreen);
        Item("查找标签页   Ctrl+Shift+A", TabSearch);
        Item("保存视口 PNG   Ctrl+Shift+S", Snapshot);
        Item("切换显示滤镜   F8", Filter);
        Item("星图实验室", () => New("kit://sky/"));
        Item("检查文档   F12", Inspect);
        Item("交互画板", () => New("kit://workshop/"));
        Item("查看源码   Ctrl+U", Source);
        Item("放大", () => Active?.View.ScalePage(1));
        Item("缩小", () => Active?.View.ScalePage(-1));
        Item("重置缩放", () => Active?.View.ScalePage(0));
        Item("本页历史   Ctrl+H", ShowHistory);
        Item("恢复关闭标签   Ctrl+Shift+T", Reopen);
        Item("潮汐观测站", () => New("kit://studio/"));
        Item("排版实验室", () => New("kit://lab/"));
        Item("清空资源缓存", () => { Loader.ClearCache(); status.Text = "资源缓存已清空"; });
        Item("页面信息", () => MessageBox.Show((Active?.Info ?? "") + "  " + Active?.View.Backend + "\n" + string.Join("\n", Active?.View.Document?.Log ?? []), "kittensurf"));
        void Fit() => address.Width = Math.Max(110, bar.ClientSize.Width - bar.Items.Cast<ToolStripItem>().Where(i => i != address).Sum(i => i.Width + i.Margin.Horizontal) - 45);
        bar.Resize += (_, _) => Fit();
        address.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Go(address.Text); } };
        find.Items.Add(term);
        find.Items.Add(result);
        void Match(int delta) => result.Text = Active?.View.Find(term.Text, delta);
        Add(find, "上一个", () => Match(-1));
        Add(find, "下一个", () => Match(1));
        Add(find, "关闭", HideFind);
        term.TextChanged += (_, _) => Match(0);
        term.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Match(e.Shift ? -1 : 1); } };
        tabs.SelectedIndexChanged += (_, _) => { Sync(); if (find.Visible) Match(0); };
        tabs.MouseDown += (_, e) => { if (e.Button == MouseButtons.Middle) for (int i = 0; i < tabs.TabCount; i++) if (tabs.GetTabRect(i).Contains(e.Location)) { tabs.SelectedIndex = i; CloseTab(); break; } };
        try
        {
            if (File.Exists(file))
                saved.AddRange(File.ReadLines(file).Take(1000));
        }
        catch (IOException) { }
        RefreshMenu();
        Shown += (_, _) => { Fit(); New(first ?? "kit://home/"); };
    }
    void Sync()
    {
        if (Active is not { } t)
            return;
        address.Text = t.Address;
        back.Enabled = t.Stack.Back;
        forward.Enabled = t.Stack.Forward;
        star.Text = saved.Contains(t.Address) ? "★" : "☆";
        status.Text = t.Info;
        Text = t.Text + "  ·  kittensurf";
    }
    void RefreshMenu()
    {
        favorites.DropDownItems.Clear();
        foreach (string url in saved)
            favorites.DropDownItems.Add(url.Replace("&", "&&"), null, (_, _) => Go(url));
        if (saved.Count == 0)
            favorites.DropDownItems.Add("按 Ctrl+D 收藏当前页").Enabled = false;
    }
    void Favorite()
    {
        if (Active is not { } t || t.Address == "")
            return;
        if (!saved.Remove(t.Address))
            saved.Add(t.Address);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllLines(file, saved);
        }
        catch (Exception e) { MessageBox.Show(e.Message); }
        RefreshMenu();
        Sync();
    }
    void Open()
    {
        using var dlg = new OpenFileDialog { Filter = "网页与图片|*.html;*.htm;*.txt;*.png;*.jpg;*.jpeg;*.bmp;*.gif" };
        if (dlg.ShowDialog() == DialogResult.OK)
            Go(dlg.FileName);
    }
    void Search()
    {
        find.Visible = true;
        term.Focus();
        term.SelectAll();
    }
    void HideFind()
    {
        find.Visible = false;
        Active?.View.Find("", 0);
        Active?.View.Focus();
    }
    FormWindowState previous;
    Rectangle restore;
    void Fullscreen()
    {
        if (FormBorderStyle != FormBorderStyle.None)
        {
            previous = WindowState;
            restore = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            var screen = Screen.FromControl(this);
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = screen.Bounds;
            bar.Visible = false;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = restore;
            WindowState = previous;
            bar.Visible = true;
        }
    }
    void Inspect()
    {
        if (Active?.View is not { Document: { } page, Scene: { } scene } view)
            return;
        var dlg = new Form { Text = "文档检查器 · " + page.Title, Size = new(880, 610) };
        var split = new SplitContainer { Dock = DockStyle.Fill, Width = 840, SplitterDistance = 340 };
        var tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false };
        var details = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false };
        TreeNode Describe(Node n)
        {
            var item = new TreeNode(n.Tag + (n["id"] == "" ? "" : "#" + n["id"])) { Tag = n };
            if (n.Children.Count != 0)
                item.Nodes.Add("…");
            return item;
        }
        tree.BeforeExpand += (_, e) =>
        {
            if (e.Node is not { Tag: Node n } branch)
                return;
            branch.Nodes.Clear();
            foreach (var child in n.Children.Take(2000))
                branch.Nodes.Add(Describe(child));
        };
        tree.AfterSelect += (_, e) =>
        {
            if (e.Node?.Tag is not Node n)
                return;
            var d = scene.Items.FirstOrDefault(x => x.Node == n);
            var lines = new List<string> { n.Tag, n.Data, "", "Attributes" };
            lines.AddRange(n.Attr.Select(k => k.Key + " = " + k.Value));
            if (d != null)
            {
                lines.Add($"Box {d.X:F1}, {d.Y:F1}  {d.W:F1} × {d.H:F1}");
                lines.AddRange(d.Style.Select(k => k.Key + " = " + k.Value));
                if (!view.IsDisposed && view.Scene == scene)
                    view.ScrollTo((int)d.Y - 36);
            }
            details.Lines = lines.ToArray();
        };
        tree.Nodes.Add(Describe(page.Dom));
        tree.Nodes[0].Expand();
        split.Panel1.Controls.Add(tree);
        split.Panel2.Controls.Add(details);
        dlg.Controls.Add(split);
        dlg.Show(this);
    }
    void Source()
    {
        if (Active?.View.Document is not { } page)
            return;
        var f = new Form { Text = "源码  ·  " + page.Url, Size = new(900, 650) };
        f.Controls.Add(new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false, Font = new("Consolas", 11), Text = page.Source });
        f.Show(this);
    }
    void New(string url = "kit://home/")
    {
        var tab = new BrowserTab();
        tabs.TabPages.Add(tab);
        tabs.SelectedTab = tab;
        tab.View.HoverLink = s => { if (Active == tab) status.Text = s == "" ? tab.Info : s; };
        tab.View.Follow = (href, newTab) =>
        {
            if (tab.View.Document is not { } doc || !Uri.TryCreate(doc.BaseUrl, href, out var u))
                return;
            if (u.Scheme is not ("http" or "https" or "kit" or "file") || u.IsFile && !doc.Url.IsFile || u.IsUnc)
                return;
            if (newTab)
                New(u.AbsoluteUri);
            else
                Go(u.AbsoluteUri);
        };
        Go(url);
    }
    void CloseTab()
    {
        if (Active is { } t)
        {
            if (t.Address != "")
            {
                closed.Add(t.Address);
                if (closed.Count > 20)
                    closed.RemoveAt(0);
            }
            tabs.TabPages.Remove(t);
            t.Dispose();
        }
        if (tabs.TabCount == 0)
            Close();
    }
    void Reopen()
    {
        if (closed.Count == 0)
            return;
        var url = closed[^1];
        closed.RemoveAt(closed.Count - 1);
        New(url);
    }
    void Filter()
    {
        if (Active != null)
            status.Text = "当前显示 · " + Active.View.CycleFilter();
    }
    void Snapshot()
    {
        if (Active?.View is not { Document: not null } view)
            return;
        using var dlg = new SaveFileDialog { Filter = "PNG|*.png", FileName = "kittensurf-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png" };
        if (dlg.ShowDialog(this) != DialogResult.OK || view.IsDisposed)
            return;
        try
        {
            using var bmp = new Bitmap(view.Width, view.Height);
            using (var g = Graphics.FromImage(bmp))
                view.PaintPage(g);
            bmp.Save(dlg.FileName, System.Drawing.Imaging.ImageFormat.Png);
            status.Text = "已保存 " + dlg.FileName;
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "kittensurf"); }
    }
    void TabSearch()
    {
        using var dialog = new Form { Text = "查找标签页", Size = new(690, 430), StartPosition = FormStartPosition.CenterParent };
        var search = new TextBox { Dock = DockStyle.Top, PlaceholderText = "输入页面标题或地址" };
        var list = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
        var ok = new Button { Text = "切换", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
        dialog.Controls.AddRange([list, search, ok]);
        dialog.AcceptButton = ok;
        List<BrowserTab> matches = [];
        void RefreshList()
        {
            list.Items.Clear();
            matches.Clear();
            foreach (BrowserTab tab in tabs.TabPages)
            {
                var line = tab.Text + "   " + tab.Address;
                if (!line.Contains(search.Text, StringComparison.OrdinalIgnoreCase))
                    continue;
                matches.Add(tab);
                list.Items.Add(line);
            }
            if (matches.Count != 0)
                list.SelectedIndex = 0;
        }
        search.TextChanged += (_, _) => RefreshList();
        dialog.Shown += (_, _) => search.Focus();
        list.DoubleClick += (_, _) => dialog.DialogResult = DialogResult.OK;
        RefreshList();
        if (dialog.ShowDialog(this) == DialogResult.OK && list.SelectedIndex >= 0)
            tabs.SelectedTab = matches[list.SelectedIndex];
    }
    void ShowHistory()
    {
        if (Active is not { } tab || tab.Stack.Current < 0)
            return;
        using var dialog = new Form { Text = "标签页历史", StartPosition = FormStartPosition.CenterParent, ClientSize = new(640, 440), Font = Font, MinimizeBox = false };
        var list = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
        var open = new Button { Text = "转到所选页面", Dock = DockStyle.Bottom, Height = 38, DialogResult = DialogResult.OK };
        dialog.Controls.Add(list);
        dialog.Controls.Add(open);
        dialog.AcceptButton = open;
        list.DoubleClick += (_, _) => dialog.DialogResult = DialogResult.OK;
        foreach (var uri in tab.Stack.Entries)
            list.Items.Add(uri.AbsoluteUri);
        list.SelectedIndex = tab.Stack.Current;
        if (dialog.ShowDialog(this) == DialogResult.OK && list.SelectedIndex >= 0)
            Travel(list.SelectedIndex - tab.Stack.Current);
    }
    protected override void WndProc(ref Message m)
    {
        // WM_APPCOMMAND from multimedia keyboards and browser mouse buttons.
        if (m.Msg == 0x319)
        {
            int command = (int)((m.LParam.ToInt64() >> 16) & 0xfff);
            if (command is 1 or 2 or 3 or 4 or 7)
            {
                switch (command)
                {
                    case 1:
                        Travel(-1);
                        break;
                    case 2:
                        Travel(1);
                        break;
                    case 3:
                        Reload();
                        break;
                    case 4:
                        Active?.Loading?.Cancel();
                        break;
                    case 7:
                        Go("kit://home/");
                        break;
                }
                m.Result = 1;
                return;
            }
        }
        base.WndProc(ref m);
    }
    void Travel(int step)
    {
        if (Active is { } t && (step < 0 ? t.Stack.Back : t.Stack.Forward))
            Go(t.Stack.Move(step).AbsoluteUri, false);
    }
    void Reload()
    {
        if (Active is { } t)
            Go(t.Address, false);
    }
    async void Go(string input, bool push = true)
    {
        if (Active is not { } t)
            return;
        Uri url;
        try
        {
            url = Loader.Address(input);
        }
        catch (Exception e) { status.Text = e.Message; return; }
        t.Loading?.Cancel();
        if (push && t.Loading == null && t.View.Document is { } current && current.Url == url && t.Address != url.AbsoluteUri && url.Fragment != "")
        {
            t.Loading = null;
            t.View.Visible = true;
            t.Address = url.AbsoluteUri;
            t.Stack.Push(url);
            t.View.JumpTo(url);
            Sync();
            return;
        }
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        using var load = new CancellationTokenSource();
        t.Loading = load;
        var token = load.Token;
        t.Address = url.AbsoluteUri;
        t.View.Visible = false;
        t.Info = "正在加载…";
        Sync();
        t.View.Focus();
        try
        {
            double density = DeviceDpi / 96.0 * t.View.Zoom;
            float viewportWidth = Math.Max(1, t.View.ClientSize.Width / t.View.Zoom);
            float viewportHeight = Math.Max(1, t.View.ClientSize.Height / t.View.Zoom);
            var page = await Task.Run(() => Loader.Load(url, token, !Environment.GetCommandLineArgs().Contains("--no-local-script"), density, !Environment.GetCommandLineArgs().Contains("--no-web-script"), viewportWidth, viewportHeight), token);
            Dictionary<string, Raster> decoded;
            try
            {
                token.ThrowIfCancellationRequested();
                if (t.IsDisposed)
                    return;
                decoded = await Task.Run(() => page.DecodeImages(token), token);
                token.ThrowIfCancellationRequested();
                if (t.IsDisposed || t.Loading != load)
                    return;
                t.View.LoadPage(page, decoded);
            }
            finally { if (t.View.Document != page) page.Dispose(); }
            t.Address = page.Url.AbsoluteUri;
            var title = page.Title.Replace("&", "&&").Replace("\n", " ").Trim();
            t.Text = title.Length == 0 ? "kittensurf" : title[..Math.Min(28, title.Length)];
            t.Info = $"{elapsed.ElapsedMilliseconds} ms · {(url.Scheme == "kit" ? "内置" : "独立 HTML 进程")}   /   {page.Dom.Tree().Count()} 节点   ·   {decoded.Count} 图片   ·   {page.Log.Count} 加载记录   ·   {page.Url.Host}";
        }
        catch (Exception ex)
        {
            if (t.Loading != load || t.IsDisposed)
                return;
            t.Text = "加载未完成";
            t.Info = token.IsCancellationRequested ? "已停止" : ex.Message;
            t.View.LoadPage(Page.From(url, "<body style='padding:42px'><h1>加载未完成</h1><p>" + WebUtility.HtmlEncode(t.Info) + "</p><p>按 F5 重试，或按 Alt + ← 后退。</p></body>"));
        }
        finally
        {
            if (t.Loading == load && !t.IsDisposed)
            {
                t.Loading = null;
                t.View.Visible = true;
                if (t == Active)
                    t.View.Focus();
                if (push)
                    t.Stack.Push(new Uri(t.Address));
                if (t == Active)
                    Sync();
            }
        }
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (Active is not { } t)
            return base.ProcessCmdKey(ref msg, key);
        var v = t.View;
        if (v.Editing && key == Keys.Escape)
            return base.ProcessCmdKey(ref msg, key);
        switch (key)
        {
            case Keys.F8:
                Filter();
                break;
            case Keys.Control | Keys.Shift | Keys.S:
                Snapshot();
                break;
            case Keys.Control | Keys.Shift | Keys.A:
                TabSearch();
                break;
            case Keys.F11:
                Fullscreen();
                break;
            case Keys.F12:
                Inspect();
                break;
            case Keys.Escape when FormBorderStyle == FormBorderStyle.None:
                Fullscreen();
                break;
            case Keys.Control | Keys.L:
                if (!bar.Visible)
                    Fullscreen();
                address.Focus();
                address.SelectAll();
                break;
            case Keys.Control | Keys.H:
                ShowHistory();
                break;
            case Keys.Control | Keys.Shift | Keys.T:
                Reopen();
                break;
            case Keys.Control | Keys.T:
                New();
                break;
            case Keys.Control | Keys.W:
                CloseTab();
                break;
            case Keys.Control | Keys.O:
                Open();
                break;
            case Keys.Control | Keys.F:
                Search();
                break;
            case Keys.Control | Keys.U:
                Source();
                break;
            case Keys.Control | Keys.D:
                Favorite();
                break;
            case Keys.Control | Keys.Tab:
                tabs.SelectedIndex = (tabs.SelectedIndex + 1) % tabs.TabCount;
                break;
            case Keys.Control | Keys.R:
            case Keys.F5:
                Reload();
                break;
            case Keys.Alt | Keys.Left:
                Travel(-1);
                break;
            case Keys.Alt | Keys.Right:
                Travel(1);
                break;
            case Keys.Escape:
                if (find.Visible)
                    HideFind();
                else
                {
                    t.Loading?.Cancel();
                    Sync();
                    v.Focus();
                }
                break;
            case Keys.Control | Keys.Add:
            case Keys.Control | Keys.Oemplus:
                v.ScalePage(1);
                break;
            case Keys.Control | Keys.Subtract:
            case Keys.Control | Keys.OemMinus:
                v.ScalePage(-1);
                break;
            case Keys.Control | Keys.D0:
                v.ScalePage(0);
                break;
            case Keys.Home when v.Focused:
                v.ScrollTo(0);
                break;
            case Keys.End when v.Focused:
                v.ScrollTo(v.MaxScroll);
                break;
            case Keys.PageDown:
            case Keys.Space when v.Focused:
                v.ScrollTo(v.Offset + (int)(v.Height / v.Zoom * .88));
                break;
            case Keys.PageUp:
                v.ScrollTo(v.Offset - (int)(v.Height / v.Zoom * .88));
                break;
            case Keys.Down when v.Focused:
                v.ScrollTo(v.Offset + 42);
                break;
            case Keys.Up when v.Focused:
                v.ScrollTo(v.Offset - 42);
                break;
            default:
                return base.ProcessCmdKey(ref msg, key);
        }
        return true;
    }
}
