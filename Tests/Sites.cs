using Kit;
using System.Net;

// Live network diagnostics, separate from deterministic regression tests.
// No clicks or searches are sent. Use conservative estimates for glyph advances.
static class Sites
{
    public static async Task<int> Run(bool trace, bool scripts = false)
    {
        int failed = 0;
        foreach (var (host, key) in new[] { ("www.baidu.com", "wd"), ("www.bing.com", "q"), ("www.bilibili.com", "") })
        {
            try
            {
                var p = await Loader.Load(new Uri("https://" + host), default, webScript: scripts);
                var images = await p.DecodeImages(default);
                Console.WriteLine($"{host} -> {p.Url.Host} | {p.Title} | {p.Dom.Tree().Count()} nodes | {p.Sheet.Count} rules | {images.Count}/{p.Images.Count} decoded | {p.Log.Count} messages");
                if (trace || scripts)
                    foreach (var msg in p.Log.Take(4))
                        Console.WriteLine(msg[..Math.Min(160, msg.Length)]);
                bool passed = true;
                foreach (var (w, h) in new[] { (1366, 768), (1024, 720), (800, 600) })
                {
                    var scene = new Layout(p.Sheet, (str, s) => str.Sum(c => c > 255 ? 1f : 0.55f) * s.Size,
                         src => images.TryGetValue(src, out var im) ? (im.Width, im.Height) : (0, 0));
                    scene.Run(p.Dom, w, h);
                    var view = scene.Items.Where(d => d.Y < h && d.X < w && d.X + d.W > 0 && d.Y + d.H > 0 && d.W > 0 && d.H > 0).ToArray();
                    var links = view.Where(d => !string.IsNullOrEmpty(d.Link)).Select(d => d.Link).Distinct().Count();
                    Console.Write($"  {w}x{h} | links={links} images={view.Count(d => d.Image != null)} ");
                    if (key == "")
                    {
                        int cards = view.Where(d => d.Link?.Contains("/video/") == true).Select(d => d.Link).Distinct().Count();
                        var covers = view.Where(d => d.Image != null && d.Link?.Contains("/video/") == true && d.W >= 80 && d.H >= 45 && d.Y + d.H <= h && d.X + d.W <= w).ToArray();
                        int hits = covers.Count(d => scene.Pick(d.X + d.W / 2, d.Y + d.H / 2, 0, true)?.Link == d.Link);
                        int cols = covers.GroupBy(d => MathF.Round(d.Y)).Select(group => group.Select(d => d.X).Distinct().Count()).DefaultIfEmpty().Max();
                        Console.WriteLine($"video links={cards} complete covers={covers.Length} columns={cols} hits={hits}");
                        passed &= p.Sheet.Count > 0 && cards >= 3 && hits >= 3 && hits == covers.Length && cols >= 2;
                    }
                    else if (view.FirstOrDefault(d => Forms.Field(d.Node) && d.Node["name"] == key) is { } input && Forms.Ancestor(input.Node, "form") is { } form)
                    {
                        if (key == "wd")
                        {
                            var submit = view.FirstOrDefault(d => Forms.Kind(d.Node) == "submit" && Forms.Ancestor(d.Node, "form") == form);
                            bool adjacent = submit != null && Math.Abs(submit.Y - input.Y) < 4 && Math.Abs(input.X + input.W - submit.X) < 4 && scene.Pick(submit.X + submit.W / 2, submit.Y + submit.H / 2, 0)?.Node == submit.Node;
                            Console.Write($"button aligned & hit={adjacent} ");
                            passed &= adjacent && view.Any(d => d.Image != null && d.W > 100 && d.Y + d.H <= input.Y);
                        }
                        var node = input.Node;
                        bool hit = scene.Pick(input.X + input.W / 2, input.Y + input.H / 2, 0)?.Node == node;
                        if(trace && w==1366)
                        {
                            float x=input.X+input.W/2, y=input.Y+input.H/2;
                            foreach(var d in view.Where(d=>x>=d.X&&x<d.X+d.W&&y>=d.Y&&y<d.Y+d.H).TakeLast(25))
                                Console.WriteLine($" COVER {d.Node.Tag}#{d.Node["id"]}.{d.Node["class"]} z={d.Style.Get("z-index")} pe={d.Style.Get("pointer-events")} pos={d.Style.Get("position")} opacity={d.Style.Get("opacity")}");
                        }
                        string? old = node.Attr.GetValueOrDefault("value");
                        node.Attr["value"] = "中文 a&b";
                        var target = Forms.Submit(p.BaseUrl, form);
                        if (old == null)
                            node.Attr.Remove("value");
                        else
                            node.Attr["value"] = old;
                        bool query = target.Query.TrimStart('?').Split('&').Contains(key + "=" + WebUtility.UrlEncode("中文 a&b"));
                        Console.WriteLine($"| {key}={input.X:F0},{input.Y:F0} {input.W:F0}x{input.H:F0} hit={hit} GET {target.AbsolutePath} encoded={query}");
                        passed &= input.X >= 0 && input.Y >= 0 && input.W >= 160 && input.H >= 20 && input.X + input.W <= w && input.Y + input.H <= h && hit && query && links >= 2 && p.Sheet.Count > 0;
                    }
                    else
                    {
                        Console.WriteLine("missing search field");
                        passed = false;
                    }
                    if (trace && w == 1366)
                        foreach (var d in view.Take(160))
                        {
                            Console.WriteLine($" {d.X,5:F0} {d.Y,5:F0} {d.W,5:F0} {d.H,5:F0} {d.Node.Tag}#{d.Node["id"]}.{d.Node["class"]} {d.Text} {d.Style.Get("color")} {new string(d.Style.Get("background-color").Take(25).ToArray())} {d.Style.Get("position")} {d.Style.Get("display")}");
                        }
                }
                Console.WriteLine(passed ? "PASS structural checks" : "FAIL structural checks");
                if (!passed)
                    failed++;
            }
            catch (Exception ex) { Console.WriteLine(host + " " + ex.Message); failed++; }
        }
        return failed;
    }
}
