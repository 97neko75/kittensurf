using Kit;

static class Release085
{
    public static async Task Run(Action<bool, string> check)
    {
        var dom = Html.Document("""
            <main><div id="a:b" class="x y" data-x="a > b" lang="en-US"></div>
            <div class="next"><span>child</span></div><p data-n="ABC"></p></main>
            """);
        var a = dom.Find("a:b")!;
        check(Css.Test(a, @"#a\:b.x[data-x='a > b']"), "escaped identifier and quoted combinator");
        check(Css.Test(a, @"#a\3a b[lang|=en]"), "hex escape with terminator");
        check(Css.Test(a, "div:has(+ .next > span)"), "relative sibling selector");
        check(Css.Query(dom, "[data-n=abc i]") != null && Css.Query(dom, "[data-n=abc s]") == null, "attribute flags");
        foreach (string invalid in new[] { "[x=]", "[x==y]", "[x~]", "[x='a' q]", "div..x", "div > > p", "#123" })
            check(!Css.IsValidSelector(invalid), "invalid selector " + invalid);

        var page = Page.From(new("kit://test/"), """
            <style>
            #f{display:flex;width:300px;gap:10px;align-items:center}
            #a{flex:1;min-width:0;height:20px}#b{flex:2;min-width:0;height:40px}
            #g{display:grid;width:300px;grid-template-columns:100px 1fr;gap:10px}
            </style>
            <div id=f><img id=pic src=photo><div id=a></div><div id=b></div></div>
            <div id=g>label<img id=gp src=photo></div>
            """);
        var scene = new Layout(page.Sheet, (t, s) => t.Length * s.Size / 2, k => k == "photo" ? (40, 20) : (0, 0));
        scene.Run(page.Dom, 600, 400);
        Draw D(string id) => scene.Items.First(d => d.Node["id"] == id);
        check(D("pic").X < D("a").X && D("a").X < D("b").X, "flex includes replaced items");
        check(D("b").W > D("a").W && Math.Abs(D("a").W + D("b").W - 240) < 1, "flex distributes free space");
        check(D("gp").X > D("g").X && D("gp").Y == D("g").Y, "grid includes anonymous text and image");
        var svg = Html.Document("<svg><defs><symbol id=s viewBox='0 0 10 10'><rect width='10' height='10'/></symbol></defs></svg><svg id=v viewBox='0 0 20 20'><use href='#s' width=20 height=20 /></svg>");
        var shapes = VectorArt.Build(svg.Find("v")!, new Css(""), new Style());
        check(shapes.Count == 1 && shapes[0].Paths[0].Points.Any(p => p.X == 20), "SVG symbol use and viewBox");

        var clipPage = Page.From(new("kit://test/"), """
            <div id=clip style="width:50px;height:20px;overflow:hidden"><div id=child style="width:100px;height:40px"></div></div>
            """);
        var clipped = new Layout(clipPage.Sheet, (t, s) => t.Length * 8);
        clipped.Run(clipPage.Dom, 300, 200);
        var child = clipped.Items.First(d => d.Node["id"] == "child");
        check(clipped.Pick(child.X + 75, child.Y + 5, 0)?.Node != child.Node &&
            clipped.Pick(child.X + 10, child.Y + 5, 0)?.Node == child.Node, "overflow clipping and hit testing");
        byte[] icon = System.Text.Encoding.UTF8.GetBytes("<svg width='10' height='10' viewBox='0 0 10 10'><rect width='10' height='10' fill='red'/></svg>");
        var raster = await Worker.Image(icon, default);
        check(raster.Width == 10 && raster.Height == 10 && raster.Pixels.Take(4).SequenceEqual(new byte[] { 0, 0, 255, 255 }),
            "SVG image worker raster");
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string html = Path.Combine(dir.FullName, "index.html");
            await File.WriteAllTextAsync(html, """
                <link rel=stylesheet href=theme.css>
                <div id=box></div>
                <script>
                const box=document.getElementById('box');
                box.dataset.color=getComputedStyle(box).color;
                box.dataset.media=String(matchMedia('(min-width: 700px)').matches);
                box.dataset.url=new URL('/x?q=1','https://example.org/').href;
                box.addEventListener('custom',e=>{box.dataset.detail=String(e.detail);e.preventDefault()});
                box.dataset.result=String(box.dispatchEvent(new CustomEvent('custom',{detail:42,cancelable:true})));
                box.dataset.type=String(box instanceof HTMLElement);
                </script>
                """);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "theme.css"),
                "@import 'inner.css' screen; @media(min-width:700px){#box{background-image:url('pic.png')}}");
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "inner.css"), "#box{color:green}");
            await File.WriteAllBytesAsync(Path.Combine(dir.FullName, "pic.png"),
                Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgZGJmAQAAGQAL51pGpAAAAABJRU5ErkJggg=="));
            using var loaded = await Loader.Load(new Uri(html), default, localScript: true, viewportWidth: 800);
            var box = loaded.Dom.Find("box")!;
            check(box["data-color"] == "green" && box["data-media"] == "true", "computed external CSS and viewport");
            check(box["data-url"] == "https://example.org/x?q=1" && box["data-type"] == "true", "JS URL and element prototype");
            check(box["data-detail"] == "42" && box["data-result"] == "false", "JS custom event dispatch");
            var bg = CssResources.ImageUrl(loaded.Sheet.Compute(box, null).Get("background-image"));
            check(bg != null && loaded.Images.ContainsKey(bg), "stylesheet relative background image");
        }
        finally { dir.Delete(true); }
        var moduleDir = Directory.CreateTempSubdirectory();
        try
        {
            string html = Path.Combine(moduleDir.FullName, "index.html");
            await File.WriteAllTextAsync(html, """
                <div id=result></div>
                <script nomodule>document.getElementById('result').dataset.legacy='executed';</script>
                <script type=module src=main.js></script>
                <script type=module>import { value } from './dep.js'; document.getElementById('result').dataset.inline=String(value);</script>
                """);
            await File.WriteAllTextAsync(Path.Combine(moduleDir.FullName, "main.js"),
                "import { value } from './dep.js'; document.getElementById('result').textContent=String(value);");
            await File.WriteAllTextAsync(Path.Combine(moduleDir.FullName, "dep.js"), "export const value=42;");
            using var modules = await Loader.Load(new Uri(html), default, localScript: true);
            var result = modules.Dom.Find("result")!;
            check(result.Content == "42" && result["data-inline"] == "42",
                "external and inline ES modules " + string.Join(" ", modules.Log));
            check(result["data-legacy"] == "", "nomodule scripts are skipped when modules are supported");
        }
        finally { moduleDir.Delete(true); }
        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
        using (var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0))
        {
            listener.Start();
            var address = new Uri($"http://127.0.0.1:{((System.Net.IPEndPoint)listener.LocalEndpoint).Port}/");
            var server = Task.Run(async () =>
            {
                for (int i = 0; i < 3; i++)
                {
                    using var socket = await listener.AcceptTcpClientAsync(stop.Token);
                    using var stream = socket.GetStream();
                    using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
                    string request = (await reader.ReadLineAsync(stop.Token)) ?? "";
                    string headers = "";
                    while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 } line) headers += line + "\n";
                    bool data = request.Contains("/data ");
                    string body = data ? headers : """
                        <div id=result></div><script>
                        const out=document.getElementById('result');
                        out.dataset.visible=document.cookie;
                        document.cookie='kitClient=yes; Path=/';
                        localStorage.setItem('count', String(Number(localStorage.getItem('count') || 0)+1));
                        out.dataset.count=localStorage.getItem('count');
                        if (!location.pathname.includes('again'))
                          fetch('/data').then(r=>r.text()).then(t=>{out.dataset.sent=String(t.includes('kitClient=yes'));});
                        </script>
                        """;
                    byte[] bytes = System.Text.Encoding.UTF8.GetBytes(body);
                    string cookie = i == 0 ? "Set-Cookie: kitVisible=yes; Path=/\r\nSet-Cookie: kitHidden=yes; Path=/; HttpOnly\r\n" : "";
                    await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 200 OK\r\nContent-Type: {(data ? "text/plain" : "text/html")}\r\n{cookie}Content-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"), stop.Token);
                    await stream.WriteAsync(bytes, stop.Token);
                }
            }, stop.Token);
            using var first = await Loader.Load(address, stop.Token, webScript: true);
            for (int i = 0; i < 300 && first.Scheduled; i++)
            { first.Advance(i * 10); await Task.Delay(10, stop.Token); }
            var result = first.Dom.Find("result")!;
            check(result["data-visible"].Contains("kitVisible=yes") && !result["data-visible"].Contains("kitHidden"),
                "document cookie hides HttpOnly");
            check(result["data-sent"] == "true", "script cookie sent with same-origin fetch");
            using var again = await Loader.Load(new Uri(address, "again"), stop.Token, webScript: true);
            check(again.Dom.Find("result")?["data-count"] == "2", "origin storage survives navigation");
            await server;
        }
        check(!Loader.ScriptAllowed(new("https://www.bilibili.com/"), new("https://hdslb.com.evil.test/a.js")) &&
            !Loader.ScriptAllowed(new("https://www.bilibili.com/"), new("http://s1.hdslb.com/a.js")) &&
            Loader.ScriptAllowed(new("https://www.bilibili.com/"), new("https://s1.hdslb.com/a.js")), "script CDN policy");
        using var preview = new MemoryStream();
        ScenePreview.Write(preview, scene, page.Sheet, page.Images, 600, 400);
        check(preview.Length > 100 && System.Text.Encoding.UTF8.GetString(preview.ToArray()).Contains("<svg"), "SVG scene preview");
    }
}
