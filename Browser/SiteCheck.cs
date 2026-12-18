using Kit;
using System.Drawing.Imaging;
using System.Net;
namespace Kittensurf;

// Windows-only smoke check. Use the same control, fonts, bitmap painter,
// text editor and navigation callback as an ordinary tab. Never send the form.
sealed partial class Surface
{
    internal static int CheckSites()
    {
        string folder = Path.Combine(Environment.CurrentDirectory, "site-check-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(folder);
        using var log = new StreamWriter(Path.Combine(folder, "results.txt")) { AutoFlush = true };
        int failures = 0;
        foreach (var (host, key) in new[] { ("www.bing.com", "q"), ("www.bilibili.com", ""), ("www.baidu.com", "wd") })
        {
            try
            {
                using var page = Task.Run(() => Loader.Load(new Uri("https://" + host), default, webScript: true, viewportWidth: 1366, viewportHeight: 768)).GetAwaiter().GetResult();
                var pictures = Task.Run(() => page.DecodeImages(default)).GetAwaiter().GetResult();
                using var view = new Surface { Size = new(1366, 768) };
                view.CreateControl();
                view.LoadPage(page, pictures);
                void Settle()
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (clock.ElapsedMilliseconds < 3000)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(20);
                    }
                }
                Settle();
                using var image = new Bitmap(view.Width, view.Height);
                using (var g = Graphics.FromImage(image))
                    view.PaintPage(g);
                image.Save(Path.Combine(folder, host + ".png"), ImageFormat.Png);
                var scene = view.Scene!;
                var visible = scene.Items.Where(d => d.X >= 0 && d.Y >= 0 && d.X + d.W <= view.Width && d.Y + d.H <= view.Height).ToList();
                var links = visible.Select(d => d.Link).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().Count();
                var covers = visible.Where(d => d.Image != null && d.Link?.Contains("/video/") == true && d.W > 80 && d.H > 45).ToArray();
                bool ok;
                int decodedCovers = covers.Count(d => d.Image != null && view.images.ContainsKey(d.Image));
                if (key == "")
                    ok = decodedCovers >= 3 && covers.Select(d => d.X).Distinct().Count() >= 2 && covers.All(d => scene.Pick(d.X + d.W / 2, d.Y + d.H / 2, 0, true)?.Link == d.Link);
                else
                {
                    string? destination = null;
                    view.Follow = (url, _) => destination = url;
                    var field = visible.First(d => Forms.Field(d.Node) && d.Node["name"] == key && d.W >= 160 && d.H >= 20);
                    var hit = scene.Pick(field.X + field.W / 2, field.Y + field.H / 2, 0);
                    ok = hit?.Node == field.Node && view.Activate(field.Node) && view.editor != null;
                    if (ok)
                    {
                        view.editor!.Text = "中文 a&b";
                        view.EndEdit(true);
                        view.Submit(field.Node);
                        ok = destination != null && new Uri(destination).Query.TrimStart('?').Split('&').Contains(key + "=" + WebUtility.UrlEncode("中文 a&b"));
                    }
                }
                ok &= page.Sheet.Count > 0 && links >= 2;
                log.WriteLine($"{host}  {page.Title}  rules={page.Sheet.Count}  links={links}  pictures={view.images.Count}  covers={covers.Length}  decoded-covers={decodedCovers}  structural={(ok ? "PASS" : "FAIL")}");
                if (key == "")
                {
                    view.Size = new(2040, 1115);
                    page.ResizeViewport(2040, 1115);
                    view.Reflow();
                    Settle();
                    using var wide = new Bitmap(view.Width, view.Height);
                    using (var g = Graphics.FromImage(wide))
                        view.PaintPage(g);
                    wide.Save(Path.Combine(folder, host + "-2040x1115.png"), ImageFormat.Png);
                    var wideCovers = view.Scene!.Items.Where(d => d.Image != null &&
                        d.Link?.Contains("/video/") == true && d.W >= 80 && d.H >= 45 &&
                        d.X >= 0 && d.Y >= 0 && d.X + d.W <= view.Width && d.Y + d.H <= view.Height).ToArray();
                    int rows = wideCovers.GroupBy(d => MathF.Round(d.Y)).Select(g => g.Count()).DefaultIfEmpty().Max();
                    log.WriteLine($"{host}  viewport=2040x1115 covers={wideCovers.Length} max-per-row={rows}");
                }
                if (!ok)
                    failures++;
            }
            catch (Exception ex) { log.WriteLine($"{host}  FAIL  {ex.Message}"); failures++; }
        }
        return failures;
    }
}
