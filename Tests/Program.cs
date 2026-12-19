using Kit;
using System.Net;
using System.Net.Sockets;
using System.Text;
if (args is ["--image-worker"]) return Worker.MainLoop(ImageDecoding.Decode);
if (args is ["--session-worker"]) return Worker.SessionLoop();
if (args is ["--script-worker"]) return Worker.MainLoop(scripts: true);
if (args is ["--module-scan-worker"]) return Worker.MainLoop(modules: true);
if (args is ["--parse-worker"]) return Worker.MainLoop();
if (args is ["--gpu"]) { bool ok = Kittensurf.Vulkan.Probe(); Console.WriteLine($"Vulkan pixel verification: {ok}"); return ok ? 0 : 1; }
if (args.Length is 3 or 5 && args[0] == "--preview")
{
    string address = args[1], destination = args[2];
    int width = args.Length == 5 ? Math.Clamp(int.Parse(args[3]), 1, 4096) : 1366;
    int height = args.Length == 5 ? Math.Clamp(int.Parse(args[4]), 1, 4096) : 768;
    using var page = await Loader.Load(Loader.Address(address), default, localScript: true, webScript: true, viewportWidth: width, viewportHeight: height);
    if(Environment.GetEnvironmentVariable("KIT_PREVIEW_CLICK") is {Length:>0} targets)
        foreach(var id in targets.Split(','))
            if(page.Dom.Find(id) is not {} node||!page.Click(node))throw new InvalidOperationException("Click failed: "+id);
    // Match the browser's event loop before capturing the display list.
    var settle = System.Diagnostics.Stopwatch.StartNew();
    while (page.Scheduled && settle.ElapsedMilliseconds < 3000)
    {
        page.Advance(settle.Elapsed.TotalMilliseconds);
        await Task.Delay(16);
    }
    var images = await page.DecodeImages(default);
    using var regular = PreviewFont.Open("Regular");
    using var bold = PreviewFont.Open("Bold");
    float MeasurePreview(string text, Style style)
    {
        var font = style.Get("font-weight") is "bold" or "600" or "700" or "800" ? bold : regular;
        if (font == null || text.Any(c => c > 255))
            return text.EnumerateRunes().Sum(r => r.Value > 255 ? 1f : .55f) * style.Size;
        font.Size = style.Size;
        return font.MeasureText(text);
    }
    var scene = new Layout(page.Sheet, MeasurePreview,
        key => images.TryGetValue(key, out var raster) ? (raster.Width, raster.Height) : (0, 0));
    scene.Run(page.Dom, width, height);
    using var imageDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    for (int imageBatch = 0; imageBatch < 3; imageBatch++)
    {
        var keys = scene.Items.Where(d => d.Y < height && d.Y + d.H > 0)
            .SelectMany(d => new[] { d.Image, CssResources.ImageUrl(d.Style.Get("background-image")) })
            .Where(key => !string.IsNullOrWhiteSpace(key) && !images.ContainsKey(key!))
            .Select(key => key!).Distinct().ToArray();
        Dictionary<string, Raster> added;
        try { added = await page.LoadAdditionalImagesAsync(keys, imageDeadline.Token); }
        catch (OperationCanceledException) { break; }
        foreach (var (key, raster) in added) images[key] = raster;
        bool changed = false;
        foreach (var node in page.Dom.DocumentTree().Where(n => n.Tag == "img").ToArray())
            if (images.TryGetValue(node.ImageSource, out var raster))
                changed |= page.NotifyImageReady(node, raster.Width, raster.Height);
        if (added.Count == 0 && !changed) break;
        scene = new Layout(page.Sheet, MeasurePreview,
            key => images.TryGetValue(key, out var raster) ? (raster.Width, raster.Height) : (0, 0));
        scene.Run(page.Dom, width, height);
    }
    using var file = File.Create(destination);
    ScenePreview.Write(file, scene, page.Sheet, page.Images, width, height, decoded: images);
    Console.WriteLine($"Preview {destination}; {scene.Items.Count} display items");
    foreach (var message in page.Log.Take(12)) Console.WriteLine(message);
    if (Environment.GetEnvironmentVariable("KIT_INSPECT_DIR") is { Length: > 0 } inspect)
    {
        Directory.CreateDirectory(inspect);
        File.WriteAllText(Path.Combine(inspect, "source.html"), page.Source);
        File.WriteAllLines(Path.Combine(inspect, "boxes.txt"), scene.Items
            .Where(d => d.Text == null && d.Image == null && !d.Content && d.Y < height && d.W > 1 && d.H > 1)
            .Select(d => $"{d.X,6:F0} {d.Y,6:F0} {d.W,6:F0} {d.H,6:F0} {d.Node.Tag}#{d.Node["id"]}.{d.Node["class"]} display={d.Style.Get("display")} pos={d.Style.Get("position")} width={d.Style.Get("width")} height={d.Style.Get("height")}"));
        File.WriteAllLines(Path.Combine(inspect, "scripts.txt"), page.Dom.Tree().Where(n => n.Tag == "script")
            .Select(n => $"type={n["type"]} src={n["src"]} {string.Join(" ", n.Attr.Keys)}"));
        File.WriteAllLines(Path.Combine(inspect, "log.txt"), page.Log);
    }
    return 0;
}
if (args.Contains("--html-corpus")) return Compatibility.HtmlCorpus();
if (args.Contains("--quickjs-compat")) return Compatibility.QuickJSExpressions();
if (args.Contains("--compat")) return Compatibility.Run();
if (args.Contains("--sites") || args.Contains("--sites-js")) return await Sites.Run(args.Contains("--trace"), args.Contains("--sites-js"));
if(args.Contains("--flex-geometry")) return Release089.Geometry();
int count = 0;
if (args.Contains("--0812")) { Release0812.Run(Check); return 0; }
if (args.Contains("--0811")) { Release0811.Run(Check); return 0; }
if (args.Contains("--0810")) { Release0810.Run(Check); return 0; }
if (args.Contains("--089")) { Release089.Run(Check); return Release089.Geometry(); }
if (args.Contains("--088")) { Release088.Run(Check); return 0; }
if (args.Contains("--085")) { await Release085.Run(Check); return 0; }
if (args.Contains("--087")) { await Release087.Run(Check); await CorsNetwork.Run(Check); return 0; }
if (args.Contains("--086")) { await Release086.Run(Check); return 0; }
if (args.Contains("--quickjs")) { await QuickJSChecks.Run(Check); return 0; }
if (args.Contains("--quickjs-network")) { await QuickJSNetwork.Run(Check); return 0; }
if (args.Contains("--standards")) { Standards.Run(Check); return 0; }
if (args.Contains("--features")) { Features.Run(Check); return 0; }
void Check(bool test, string name)
{
    if (!test)
        throw new Exception(name);
    Console.WriteLine($"PASS {++count}  {name}");
}
if (args.Contains("--display")) { DisplayChecks.Run(Check); return 0; }
if (args.Contains("--runtime")) { await RuntimeChecks.Run(Check); return 0; }
if (args.Contains("--modern")) { await Modern.Run(Check); return 0; }
var dom = Html.Parse("<!doctype html><!--hello--><P id='x' title=\"a>b\">&lt;中文&#33;<p>next<br>line<script>1 < 2</script>");
Check(dom.Find("x")?.Content == "<中文!", "entities + implicit close");
Check(dom.Find("x")?["title"] == "a>b", "quoted angle bracket");
Check(dom.Tree().Last().Data == "1 < 2", "raw script");
Check(Html.Parse("a < b").Content == "a < b", "literal less-than");
try { Html.Parse(string.Concat(Enumerable.Repeat("<div>", 120))); throw new Exception(); } catch (InvalidDataException) { Check(true, "depth cap"); }
var css = new Css("p {color:red} #x {color:blue} root p {padding:1px 2px 3px; color:green!important}");
var st = css.Compute(dom.Find("x")!, null);
Check(st.Get("color") == "green", "important");
Check(st.Get("padding-left") == "2px" && st.Get("padding-bottom") == "3px", "shorthand");
Check(Style.Length("2em", 10, 17, 0) == 34 && Style.Length("30%", 100, 10, 0) > 29, "relative units");
var home = Loader.Address("kit://home/");
var lab = Demo.Open(new("kit://lab/"));
Check(lab.Dom.Find("result")!.Content.EndsWith("42"), "script bindings");
try { using var quickRuntime = JsRuntime.Create(dom); quickRuntime.Run("window.open('x')"); throw new Exception(); } catch (InvalidDataException) { Check(true, "unknown call blocked"); }
Layout Flow(Page p, int width)
{
    var l = new Layout(p.Sheet, (word, s) => word.Length * s.Size * .55f);
    l.Run(p.Dom, width);
    return l;
}
var wide = Flow(Demo.Open(home), 1024);
Check(wide.Items.Any(i => i.Text == "kittensurf"), "home");
var tile = wide.Items.First(i => i.Link == "https://example.com/");
Check(wide.Hit(tile.X + 1, tile.Y + 1) != null, "hit test");
var small = Flow(lab, 350);
var large = Flow(lab, 950);
Check(small.Height > large.Height, "reflow");
Check(large.Anchors["grid"] < large.Anchors["end"], "anchors");
var grid = large.Items.Where(i => i.Node.Parent?["class"] == "cards" && i.Text == null).ToArray();
Check(grid.Length == 4 && grid[1].X > grid[0].X && grid[2].Y > grid[0].Y, "grid rows");
Check(!large.Items.Any(d => d.Text == "document"), "hidden script");
var hist = new History();
hist.Push(home);
hist.Push(lab.Url);
Check(hist.Move(-1) == home && hist.Forward, "back");
hist.Push(new("https://example.com"));
Check(!hist.Forward, "truncate forward");
Check(Loader.Address("example.org").Scheme == "https", "scheme default");
Check(!Loader.ResourcesAllowed(new("https://a.org"), new("https://b.org/a")), "origin");
var path = Path.GetTempFileName();
try { await File.WriteAllTextAsync(path, "<title>本地</title>"); Check((await Loader.Load(new Uri(path), default)).Title == "本地", "local UTF-8"); } finally { File.Delete(path); }
using var server = new TcpListener(IPAddress.Loopback, 0);
server.Start();
using var cancel = new CancellationTokenSource(8000);
var fixture = Task.Run(async () =>
{
    for (int i = 0; i < 4; i++)
    {
        using var socket = await server.AcceptTcpClientAsync(cancel.Token);
        using var stream = socket.GetStream();
        using var reader = new StreamReader(stream);
        var request = (await reader.ReadLineAsync())!.Split(' ')[1];
        while (!string.IsNullOrEmpty(await reader.ReadLineAsync()))
        {
        }
        var (status, type, data) = request switch
        {
            "/" => ("302 Found\r\nLocation: /page", "text/html", ""),
            "/a.css" => ("200 OK", "text/css", "p{color:green}"),
            "/i.png" => ("200 OK", "image/png", "bytes"),
            _ => ("200 OK", "text/html", "<title>网络</title><link rel=stylesheet href=a.css><p id=x>hello<img src=i.png>")
        };
        await stream.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nConnection: close\r\nContent-Length: {Encoding.UTF8.GetByteCount(data)}\r\n\r\n{data}"));
    }
});
var net = await Loader.Load(new($"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/"), cancel.Token);
await fixture;
Check(net.Title == "网络" && net.Url.AbsolutePath == "/page", "HTTP redirect");
Check(net.Sheet.Compute(net.Dom.Find("x")!, null).Get("color") == "green", "external stylesheet");
Check(net.Images["i.png"].Length == 5, "image transport");
Check(lab.Click(lab.Dom.Tree().First(n => n.Tag == "button")) && lab.Dom.Find("result")!.Content.EndsWith("43"), "click mutation");
var folder = Directory.CreateTempSubdirectory();
try
{
    string html = Path.Combine(folder.FullName, "test.html");
    await File.WriteAllTextAsync(html, "<link rel=stylesheet href=theme.css><div id=v>before</div><script>document.getElementById('v').textContent='after';</script>");
    await File.WriteAllTextAsync(Path.Combine(folder.FullName, "theme.css"), "#v{color:gold}");
    var p = await Loader.Load(new Uri(html), default);
    Check(p.Dom.Find("v")!.Content == "before", "local script default disabled");
    Check(p.Sheet.Compute(p.Dom.Find("v")!, null).Get("color") == "gold", "local sibling CSS");
    var scripted = await Loader.Load(new Uri(html), default, true);
    Check(scripted.Dom.Find("v")!.Content == "after", "local script opt in");
}
finally { folder.Delete(true); }
var linkpage = Page.From(home, "<a href='/x'><b>nested</b></a><img src='x' alt='missing'>");
var linklayout = Flow(linkpage, 300);
Check(linklayout.Items.First(i => i.Text == "nested").Link == "/x", "link inheritance");
Check(linklayout.Items.Any(i => i.Text == "missing"), "image fallback");
Check(!Loader.ResourcesAllowed(new("https://example.org"), new("http://example.org")), "scheme mismatch");
Check(!Loader.ResourcesAllowed(new("https://example.org"), new("https://example.org:8000")), "port mismatch");
var aborted = new CancellationToken(true);
try { await Loader.Load(new("http://127.0.0.1:1"), aborted); throw new Exception("not cancelled"); } catch (OperationCanceledException) { Check(true, "cancellation"); }
var calc = Html.Parse("<title>test</title><div id='a'>x</div>");
using var runtime = JsRuntime.Create(calc);
runtime.Run("/*ok*/ const n=2*(18 + 3); document.getElementById('a').textContent='a+b;=' + n; // comment");
Check(calc.Find("a")!.Content == "a+b;=42", "operator precedence and quoted separators");
runtime.Run("document.title=document.getElementById('a').textContent + ' / ' + (-2.5*4);");
Check(calc.Tree().First(x => x.Tag == "title").Content == "a+b;=42 / -10", "DOM read and decimal math");
try { runtime.Run("n=10;"); throw new Exception(); } catch (InvalidDataException) { Check(true, "constant write rejected"); }
runtime.Run("let x=" + new string('(', 80) + "1" + new string(')', 80) + "; if(x!==1)throw Error();"); Check(true,"QuickJS nested expression");
var isolated = await Worker.Parse("<main><i id=x title='hi'>猫🐈</i></main>", default);
Check(isolated.Find("x")?.Parent?.Tag == "main" && isolated.Find("x")?.Content == "猫🐈", "process DOM round trip");
try { await Worker.Parse(string.Concat(Enumerable.Repeat("<section>", 130)), default); throw new Exception("invalid parse accepted"); } catch (IOException) { Check(true, "failed worker contained"); }
Check((await Worker.Parse("<p>ok", default)).Content == "ok", "worker restart");
var studio = Demo.Open(new("kit://studio/"));
Check(studio.Log.Count == 0, "Studio script " + string.Join(",", studio.Log));
var commands = studio.Dom.Find("plot")!.Canvas!.Commands;
Check(commands.Any(c => c.Kind == "stroke" && c.Args.Length == 202), "canvas path");
Check(commands.Any(c => c.Kind == "fill" && c.Args.Length >= 128), "canvas arc");
Check(commands.Any(c => c.Kind == "fillText"), "canvas label");
int initial = commands.Count;
var firstPath = commands.First(c => c.Kind == "stroke");
Check(studio.Click(studio.Dom.Find("next")!) && studio.Dom.Find("total")!.Content == "1" && commands.Count == initial && commands.First(c => c.Kind == "stroke").Args[1] != firstPath.Args[1], "event redraw");
Check(studio.Dom.Find("phase")!.Content == "正在退潮", "branch");
studio.Click(studio.Dom.Find("next")!);
Check(studio.Dom.Find("phase")!.Content == "正在涨潮", "function state");
var studioView = Flow(studio, 1050);
Check(studioView.Animated, "keyframe binding");
int ray = studioView.Items.FindIndex(d => d.Node["class"] == "ray");
Check(studioView.At(ray, 1000).item.X == studioView.Items[ray].X + 100, "animation midpoint");
Check(studioView.At(ray, 3000).item.X == studioView.At(ray, 1000).item.X, "alternate");
Check(studioView.Items[ray].Style.Get("background-color") == "#f2af62", "inherited css variables");
var pos = studioView.At(ray, 1000).item;
Check(studioView.Pick(pos.X + 2, pos.Y + 2, 1000)?.Node == pos.Node, "motion hit test");
Check(studioView.Items.Single(d => d.Node.Tag == "canvas").H > 100, "canvas dimensions");
var elements = Html.Parse("<ul><li id='a'>one<b>bold<li data-x='b'>two<li>three</ul>");
Check(elements.Tree().Count(n => n.Parent?.Tag == "ul") == 3, "implicit list closure");
Check(Css.Query(elements, "ul > li[data-x='b']")?.Content == "two", "attribute and direct child");
Check(Css.Query(elements, "li:nth-child(even)")?.Content == "two", "nth child");
Check(Css.Query(elements, "ul > b") == null, "direct child excludes grandchild");
Check(Css.Query(elements, "li:last-child")?.Content == "three", "last child");
var rects = Tracks.Place(new Style { ["display"] = "grid", ["grid-template-columns"] = "100px 1fr 2fr", ["gap"] = "10px" }, [new(), new(), new()], 420).ToArray();
Check(rects[2].Width == 200 && rects[2].X == 220, "mixed grid");
var flex = Tracks.Place(new Style { ["display"] = "flex", ["gap"] = "10px" }, [new() { ["flex"] = "1" }, new() { ["flex"] = "3" }], 410).ToArray();
Check(flex[1].Width == 300, "flex grow");
Check(Tracks.Place(new Style { ["display"] = "flex", ["flex-wrap"] = "wrap" }, [new() { ["width"] = "150px" }, new() { ["width"] = "150px" }], 220).Last().Row == 1, "flex wrap");
var mutation = Html.Parse("<body><p id=x>ok</p></body>");
using var vm = JsRuntime.Create(mutation);
vm.Run("let el=document.createElement('div');el.id='created';el.style.backgroundColor='#abc';el.textContent='new';document.body.appendChild(el);");
Check(mutation.Find("created")?.Content == "new" && mutation.Find("created")?["style"] == "background-color: #abc", "create and style");
vm.Run("el.remove();");
Check(mutation.Find("created") == null, "remove");
try { vm.Run("while(true){}"); throw new Exception(); } catch (InvalidDataException) { Check(true, "loop budget"); }
try { vm.Run("function recurse(){recurse();}recurse();"); throw new Exception(); } catch (InvalidDataException) { Check(true, "call budget"); }
for (int i = 0; i < 200; i++) studio.Click(studio.Dom.Find("next")!);
Check(studio.Dom.Find("total")!.Content == "202" && commands.Count == initial && studio.Log.Count == 0, "200 redraws bounded");
var tables = Flow(Page.From(home, "<table><tr><th>A<th>B<tr><td>1<td>2</table>"), 400);
Check(tables.Items.Single(d => d.Text == "2").X > 190 && tables.Items.Single(d => d.Text == "2").Y > tables.Items.Single(d => d.Text == "B").Y, "table cells");
var ordered = Flow(Page.From(home, "<ol start=4><li>first<li>second</ol>"), 300);
Check(ordered.Items.Any(d => d.Text == "5"), "ordered list");
var largeHistory = new History();
for (int i = 0; i < 210; i++) largeHistory.Push(new($"https://example.org/{i}"));
Check(largeHistory.Entries.Count == 200 && largeHistory.Current == 199 && largeHistory.Move(-199).AbsolutePath == "/10", "history cap and jump");
var timed = new CancellationToken(true);
try { await Worker.Parse("stop", timed); throw new Exception(); } catch (OperationCanceledException) { Check(true, "worker cancellation"); }
var batch = await Task.WhenAll(Enumerable.Range(1, 6).Select(i => Worker.Parse($"<p>{i}</p>", default)));
Check(string.Join("", batch.Select(d => d.Content)) == "123456", "concurrent worker requests");
var packets = new TcpListener(IPAddress.Loopback, 0);
packets.Start();
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
int gets = 0;
async Task Reply(TcpClient socket)
{
    using var client = socket;
    using var stream = client.GetStream();
    using var reader = new StreamReader(stream);
    var path = (await reader.ReadLineAsync(deadline.Token))!.Split(' ')[1];
    while (!string.IsNullOrEmpty(await reader.ReadLineAsync(deadline.Token)))
    {
    }
    string body = "<link rel=stylesheet href=first.css><link rel=stylesheet href=second.css><link rel=stylesheet href=second.css><div id=x>test</div>";
    if (path != "/")
    {
        if (Interlocked.Increment(ref gets) == 2)
            both.TrySetResult();
        await both.Task.WaitAsync(deadline.Token);
        if (path == "/first.css")
            await Task.Delay(60);
        body = path == "/first.css" ? "#x{color:red}" : "#x{color:blue}";
    }
    var bytes = Encoding.UTF8.GetBytes(body);
    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: {(path == "/" ? "text/html" : "text/css")}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
    await stream.WriteAsync(bytes);
}
var served = Task.Run(async () =>
{
    List<Task> tasks = [];
    for (int i = 0; i < 3; i++)
        tasks.Add(Reply(await packets.AcceptTcpClientAsync(deadline.Token)));
    await Task.WhenAll(tasks);
});
var doc = await Loader.Load(new($"http://127.0.0.1:{((IPEndPoint)packets.LocalEndpoint).Port}/"), deadline.Token);
await served;
packets.Stop();
Check(gets == 2 && doc.Log.Count == 0, "parallel resource requests and deduplication");
Check(doc.Sheet.Compute(doc.Dom.Find("x")!, null).Get("color") == "blue", "out-of-order CSS cascade");
var workshop = Demo.Open(new("kit://workshop/"));
Check(workshop.Log.Count == 0, "workshop " + string.Join(", ", workshop.Log));
var planet = workshop.Dom.Find("planet")!.Canvas!;
Check(planet.Commands.Any(x => x.Kind == "stroke" && x.Args.Length == 130), "bezier segments");
Check(planet.Commands.Any(x => x.Alpha < 0.3f), "canvas globalAlpha");
var previousMatrix = planet.Commands.Last().Matrix;
Check(previousMatrix.M31 == 270 && previousMatrix.M32 == 144, "translation");
workshop.Click(workshop.Dom.Find("spin")!);
Check(planet.Commands.Last().Matrix != previousMatrix, "rotation");
var nameField = workshop.Dom.Find("title")!;
nameField.Attr["value"] = "晨星";
Check(workshop.Dispatch(nameField, "input") && workshop.Dom.Find("name")!.Content == "晨星", "live input binding");
var palette = workshop.Dom.Find("color")!;
Check(Forms.Value(palette) == "#ffaf82", "default option");
palette.Attr["value"] = "#76dbce";
workshop.Dispatch(palette, "change");
Check(planet.Commands.Any(x => x.Color == "#76dbce"), "select repaint");
var rings = workshop.Dom.Find("ring")!;
Forms.Check(rings, false);
workshop.Dispatch(rings, "change");
Check(!planet.Commands.Any(x => x.Kind == "stroke"), "checkbox binding");
Check(workshop.Log.Count == 0, "script clean");
var w1 = Flow(workshop, 1000);
var w2 = Flow(workshop, 550);
Check(w1.Items.First(d => d.Node["id"] == "card").X > w1.Items.First(d => d.Node.Tag == "form").X, "wide media");
Check(w2.Items.First(d => d.Node["id"] == "card").Y > w2.Items.First(d => d.Node.Tag == "form").Y, "narrow media");
Check(w2.Items.First(d => d.Node.Tag == "h1").Style.Size == 28, "media font");
Check(w2.Items.Count(d => Forms.Field(d.Node)) == 3, "field layout");
var fdoc = Html.Parse("<form action='/search'><input type=hidden name=h value=v><input name=q required><input type=checkbox name=a><input disabled name=b><select name=c><option>cat<option selected>dog</select><textarea name=t>one\ntwo</textarea><button name=go value=yes>Send</button></form>");
var form = fdoc.Children[0];
var origin = new Uri("https://example.org/start");
try { Forms.Submit(origin, form); throw new Exception(); } catch (InvalidDataException) { Check(true, "required input"); }
form.Children[1].Attr["value"] = "南 & 北";
var queryUrl = Forms.Submit(origin, form, form.Children.Last());
Check(queryUrl.AbsolutePath == "/search" && queryUrl.Query.Contains("q=%E5%8D%97+%26+%E5%8C%97"), "form encoding");
Check(queryUrl.Query.Contains("c=dog") && queryUrl.Query.Contains("t=one%0D%0Atwo"), "selected and textarea");
Check(queryUrl.Query.Contains("h=v") && !queryUrl.Query.Contains("a=") && !queryUrl.Query.Contains("b=") && queryUrl.Query.Contains("go=yes"), "successful controls");
Check(!Flow(Page.From(origin, "<input type=hidden>"), 320).Items.Any(d => d.Node.Tag == "input"), "hidden input");
foreach (var bad in new[] { "<form action='https://elsewhere.test/'>", "<form method=post>", "<form><input type=password>", "<form><input type=file>" })
{
    try
    {
        Forms.Submit(origin, Html.Parse(bad).Children[0]);
        throw new Exception();
    }
    catch (InvalidDataException) { Check(true, "submission blocked " + bad); }
}
var radios = Html.Parse("<form><input type=radio name=g checked><input type=radio name=g></form>").Children[0];
Forms.Check(radios.Children[1], true);
Check(!radios.Children[0].Attr.ContainsKey("checked") && radios.Children[1].Attr.ContainsKey("checked"), "radio group");
var ev = Page.From(home, "<input id=word value=test><div id=out></div><script>function echo(e){document.getElementById('out').textContent=e.type + e.target.value;}document.getElementById('word').addEventListener('input',echo);</script>");
ev.EnableScript();
ev.Dispatch(ev.Dom.Find("word")!, "input");
Check(ev.Dom.Find("out")!.Content == "inputtest", "event object");
var disclosure = Page.From(home, "<details><summary>Head</summary><p>Secret</p></details>");
Check(!Flow(disclosure, 400).Items.Any(d => d.Text == "Secret"), "closed disclosure");
Check(disclosure.Click(disclosure.Dom.Tree().First(d => d.Tag == "summary")) && Flow(disclosure, 400).Items.Any(d => d.Text == "Secret"), "open disclosure");
Check(Page.From(origin, "<base href='/dir/'>").BaseUrl.AbsolutePath == "/dir/", "document base");
Check(Page.From(origin, "<base href='file:///bad/'>").BaseUrl == origin, "restricted document base");
using var cacheServer = new TcpListener(IPAddress.Loopback, 0);
cacheServer.Start();
using var stopServer = new CancellationTokenSource(TimeSpan.FromSeconds(20));
var localCacheUrl = new Uri($"http://127.0.0.1:{((IPEndPoint)cacheServer.LocalEndpoint).Port}/");
int cacheGets = 0, noStore = 0, validations = 0;
var serveCache = Task.Run(async () =>
{
    while (!stopServer.IsCancellationRequested)
    {
        using var s = await cacheServer.AcceptTcpClientAsync(stopServer.Token);
        using var stream = s.GetStream();
        using var lines = new StreamReader(stream);
        var route = (await lines.ReadLineAsync())!.Split(' ')[1];
        bool conditional = false;
        while (await lines.ReadLineAsync() is { Length: > 0 } head)
            if (head.Contains("If-None-Match: \"test\"", StringComparison.OrdinalIgnoreCase))
                conditional = true;
        string body = "p{color:navy}", control = "max-age=240", status = "200 OK";
        switch (route)
        {
            case "/":
                body = "<base href='/r/'><link rel=stylesheet href=a.css><link rel=stylesheet href=b.css><link rel=stylesheet href=c.css><p>Test</p>";
                break;
            case "/r/a.css":
                cacheGets++;
                break;
            case "/r/b.css":
                noStore++;
                control = "no-store";
                break;
            case "/r/c.css":
                control = "max-age=0";
                if (conditional)
                {
                    validations++;
                    body = "";
                    status = "304 Not Modified";
                }
                else
                    body = "p{color:purple}";
                break;
            default:
                throw new Exception(route);
        }
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: {(route == "/" ? "text/html" : "text/css")}\r\nETag: \"test\"\r\nCache-Control: {control}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
    }
});
await Loader.Load(localCacheUrl, stopServer.Token);
var again = await Loader.Load(localCacheUrl, stopServer.Token);
Check(cacheGets == 1, "max-age cache hit");
Check(noStore == 2, "no-store reloaded");
Check(validations == 1 && again.Sheet.Compute(again.Dom.Tree().First(n => n.Tag == "p"), null).Get("color") == "purple", "ETag revalidate 304");
Loader.ClearCache();
await Loader.Load(localCacheUrl, stopServer.Token);
Check(cacheGets == 2, "purge cache");
stopServer.Cancel();
try { await serveCache; } catch (OperationCanceledException) { }
var sky = Demo.Open(new("kit://sky/"));
Check(sky.Log.Count == 0 && sky.Scheduled, "sky starts " + string.Join(" ", sky.Log));
var ops = sky.Dom.Find("sky")!.Canvas!.Commands;
int framesize = ops.Count;
var startPath = ops.Last().Args[0];
for (int i = 1; i <= 120; i++) if (!sky.Advance(i * 25)) throw new Exception("sky stopped " + string.Join(" ", sky.Log));
Check(ops.Count == framesize && ops.Last().Args[0] != startPath, "120 bounded frames");
Check(!sky.LayoutDirty, "paint only without reflow");
sky.Click(sky.Dom.Find("pause")!);
Check(!sky.Scheduled && !sky.Advance(3200) && sky.Dom.Find("state")!.Content == "已暂停", "frame cancellation");
sky.Click(sky.Dom.Find("speed")!);
Check(sky.Dom.Find("speed")!["class"] == "active", "classList toggle");
sky.Click(sky.Dom.Find("pause")!);
Check(sky.Scheduled && sky.Advance(3300), "resume frame");
var timerPage = Page.From(home, "<div id='v'></div><script>let i=0; function add(){i++;document.querySelector('#v').textContent=i;if(i==3){clearInterval(id);}} const id=setInterval(add,20);</script>");
timerPage.EnableScript();
Check(!timerPage.Advance(19) && timerPage.Advance(20) && timerPage.LayoutDirty, "timer and DOM invalidation");
timerPage.Advance(40);
timerPage.Advance(60);
Check(timerPage.Dom.Find("v")!.Content == "3" && !timerPage.Scheduled, "interval stop");
var listDom = Html.Parse("<body><p class='label'>A</p><p>B</p><p>C</p></body>");
using var listScript = JsRuntime.Create(listDom);
listScript.Run("let names=['one','two'];names.push('three');let i=0;const nodes=document.querySelectorAll('p');while(i<nodes.length){nodes[i].textContent=names[i].toUpperCase();i++;}");
Check(listDom.Content == "ONETWOTHREE", "array and selector iteration");
listScript.Run("let a=names.pop();names[0]='test';nodes[0].textContent=names.join('-');");
Check(listDom.Tree().First(n => n.Tag == "p").Content == "test-two", "array update");
Check(Css.Query(listDom, ".label + p")!.Content == "TWO", "adjacent sibling");
Check(Css.Query(listDom, ".label ~ p:last-child")!.Content == "THREE", "general sibling");
Check(Css.QueryAll(listDom, "p:not(.label)").Count() == 2, "not selector");
Check(Css.Query(Html.Parse("<input type=checkbox checked>"), "input:checked") != null, "checked selector");
var track4 = Tracks.Place(new Style { ["display"] = "grid", ["grid-template-columns"] = "repeat(3,1fr)", ["gap"] = "10px" }, [new() { ["grid-column"] = "span 2" }, new(), new() { ["grid-column"] = "1 / -1" }], 320).ToArray();
Check(track4[0].Width == 210 && track4[1].X == 220 && track4[2].Row == 1 && track4[2].Width == 320, "column span and full row");
var orderPage = Flow(Page.From(home, "<div style='display:flex'><b style='order:2'>A</b><b>B</b></div>"), 300);
Check(orderPage.Items.First(i => i.Text != null).Text == "B", "flex order");
var viewportPage = Flow(Page.From(home, "<div style='width:50vw;height:60px;box-sizing:border-box;padding:10px'>x</div>"), 480);
Check(viewportPage.Items.First(d => d.Node.Tag == "div") is { W: 240, H: 60 }, "viewport length and box sizing");
var lines4 = Flow(Page.From(home, "<p style='white-space:nowrap'>a b c d e f</p>"), 30);
Check(lines4.Items.Where(d => d.Text != null).Select(d => d.Y).Distinct().Count() == 1, "no wrap");
var pngRGB = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNgZGIGAAAOAAfXb+R4AAAAAElFTkSuQmCC");
Check(Raster.Png(pngRGB).Pixels.SequenceEqual(new byte[] { 3, 2, 1, 255 }), "PNG RGB");
var pngRGBA = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgZGJmAQAAGQAL51pGpAAAAABJRU5ErkJggg==");
Check(Raster.Png(pngRGBA).Pixels.SequenceEqual(new byte[] { 3, 2, 1, 4 }), "PNG RGBA");
var pngGray = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAAAAAA6fptVAAAACklEQVR4nGNgBAAAAwACS/Xd6gAAAABJRU5ErkJggg==");
Check(Raster.Png(pngGray).Pixels.SequenceEqual(new byte[] { 1, 1, 1, 255 }), "PNG Gray");
var pngGrayAlpha = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR4nGMQsQEAAGcAUfagQq8AAAAASUVORK5CYII=");
Check(Raster.Png(pngGrayAlpha).Pixels.SequenceEqual(new byte[] { 20, 20, 20, 60 }), "PNG GrayAlpha");
var pngPalette = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAMAAAAoyzS7AAAAA1BMVEUECAxhHFMlAAAAAXRSTlPI1VmS5AAAAApJREFUeJxjYAAAAAIAAUivpHEAAAAASUVORK5CYII=");
Check(Raster.Png(pngPalette).Pixels.SequenceEqual(new byte[] { 12, 8, 4, 200 }), "PNG Palette");
Check(Raster.Png(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAAAAABX3VL4AAAADklEQVR4nGPglmMwCgUAAW4AsT6IU8EAAAAASUVORK5CYII=")).Pixels.SequenceEqual(new byte[] { 11, 11, 11, 255, 30, 30, 30, 255, 50, 50, 50, 255, 85, 85, 85, 255 }), "PNG filter 0");
Check(Raster.Png(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAAAAABX3VL4AAAADklEQVR4nGPglmM0UgYAAT8AgBDMzPgAAAAASUVORK5CYII=")).Pixels.SequenceEqual(new byte[] { 11, 11, 11, 255, 30, 30, 30, 255, 50, 50, 50, 255, 85, 85, 85, 255 }), "PNG filter 1");
Check(Raster.Png(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAAAAABX3VL4AAAADklEQVR4nGPglmNSNwcAAUAAiqviE1AAAAAASUVORK5CYII=")).Pixels.SequenceEqual(new byte[] { 11, 11, 11, 255, 30, 30, 30, 255, 50, 50, 50, 255, 85, 85, 85, 255 }), "PNG filter 2");
Check(Raster.Png(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAAAAABX3VL4AAAADklEQVR4nGPglmPW1QUAAUUAh90eMBMAAAAASUVORK5CYII=")).Pixels.SequenceEqual(new byte[] { 11, 11, 11, 255, 30, 30, 30, 255, 50, 50, 50, 255, 85, 85, 85, 255 }), "PNG filter 3");
Check(Raster.Png(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAAAAABX3VL4AAAADklEQVR4nGPglmNRVwYAATIAeGFBpP0AAAAASUVORK5CYII=")).Pixels.SequenceEqual(new byte[] { 11, 11, 11, 255, 30, 30, 30, 255, 50, 50, 50, 255, 85, 85, 85, 255 }), "PNG filter 4");

var corrupt = pngRGBA.ToArray();
corrupt[^1] ^= 1;
try { Raster.Png(corrupt); throw new Exception(); } catch (InvalidDataException) { Check(true, "bad CRC"); }
try { Raster.Size(10000, 10000); throw new Exception(); } catch (InvalidDataException) { Check(true, "image area limit"); }
try { Raster.Unpack(new byte[] { 1, 0, 0, 0, 1, 0, 0, 0 }); throw new Exception(); } catch (InvalidDataException) { Check(true, "pixel packet length"); }
var imageDoc = Page.From(home, "");
imageDoc.Images["invalid"] = corrupt;
imageDoc.Images["good"] = pngRGBA;
var pictures = await imageDoc.DecodeImages(default);
Check(pictures.Count == 1 && imageDoc.Log.Count == 1, "image worker failure contained");
Check(pictures["good"].Pixels.SequenceEqual(new byte[] { 3, 2, 1, 4 }), "isolated raster output");
Check((await Worker.Image(pngPalette, default)).Pixels[3] == 200, "image worker restart");
var imgPath = Path.GetTempFileName();
try
{
    await File.WriteAllTextAsync(imgPath, "<img src='data:image/png;base64," + Convert.ToBase64String(pngRGB) + "'>");
    var pageImage = await Loader.Load(new Uri(imgPath), default);
    Check((await pageImage.DecodeImages(default)).Single().Value.Pixels[2] == 1, "data image through both workers");
}
finally { File.Delete(imgPath); }
Check(Loader.SourceCandidate("a.png 1x, b.png 2x, c.png 3x", 1.25) == "b.png", "density choice");
Check(Loader.SourceCandidate("a.png 1x, b.png 2x", 4) == "b.png", "high density fallback");
Check(Loader.SourceCandidate("bad 0w, other -1x", 1) == null, "ignore invalid srcset descriptors");
var pngFile = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png");
try
{
    await File.WriteAllBytesAsync(pngFile, pngRGBA);
    var picture = await Loader.Load(new Uri(pngFile), default);
    Check((await picture.DecodeImages(default)).Single().Value.Width == 1, "direct image document");
}
finally { File.Delete(pngFile); }
var longPage = Page.From(home, string.Concat(Enumerable.Range(0, 950).Select(i => $"<p id='p{i}'><a href='/go'>{i}</a></p>")));
var scene4 = Flow(longPage, 700);
foreach (int offset in new[] { 0, 600, 2400, 13000, 27000 })
{
    var expected = scene4.Items.Select((d, i) => (d, i)).Where(p => p.d.Y + p.d.H >= offset && p.d.Y <= offset + 560).Select(p => p.i);
    Check(scene4.Visible(offset, offset + 560, 0).SequenceEqual(expected), "viewport index " + offset);
}
var middle4 = scene4.Items.First(d => d.Text == "507");
Check(scene4.Pick(middle4.X + 1, middle4.Y + 1, 0, true)?.Text == "507", "indexed hit");
scene4.Run(Html.Parse("<p>short</p>"), 400);
Check(!scene4.Visible(3000, 3100, 0).Any(), "index rebuilt");
var jstest = Page.From(home, "<p id=v>no</p><script>function mark(){document.getElementById('v').textContent='yes';}setTimeout(mark,50);</script>");
jstest.EnableScript();
Check(!jstest.Advance(20) && jstest.Advance(50) && !jstest.Scheduled && jstest.Dom.Find("v")?.Content == "yes", "timeout fires once");
var fifth = Html.Parse("<html><head><title>a &amp; b</title><main id=m><dl><dt>A<dd>B<dt>C</dl><a id=a>A<a id=b>B</a><svg><path/><circle/></svg><textarea>\r\n&lt;ok&gt;</textarea><script>let a='</scriptXYZ>';</script><p id=p>ok</p>");
Check(fifth.Find("m")!.Parent!.Tag == "html", "implicit head closure");
Check(Css.QueryAll(fifth, "dl > dt,dl > dd").Count() == 3, "description list recovery");
Check(fifth.Find("a")!.Parent == fifth.Find("b")!.Parent, "nested anchor recovery");
Check(Css.Query(fifth, "svg > circle") != null, "foreign self-closing tags");
Check(Css.Query(fifth, "textarea")!.Content == "<ok>", "RCDATA and first newline");
Check(Css.Query(fifth, "script")!.Content.Contains("scriptXYZ") && fifth.Find("p") != null, "raw end tag boundary");
var attr = Html.Parse("<a href='https://example.test/foo bar.jpg' lang=zh-CN rel='first second'>A</a>");
foreach (var sel in new[] { "[href^='https://']", "[href$='.jpg']", "[href*='foo bar']", "[lang|=zh]", "[rel~=second]" })
    Check(Css.Query(attr, sel)?.Tag == "a", "match " + sel);
Check(Style.Length("clamp(32px,calc(50% - 2 * 4px),200px)", 300, 16, 0) == 142, "nested calc clamp");
Check(Style.Length("max(2em,min(50%,90px))", 200, 12, 0) == 90, "min max");
Check(Style.Length("calc(5px / 0)", 100, 16, 7) == 7, "invalid math fallback");
var modern = Page.From(home, """
<style>
@media screen { @media (max-width:800.5px) { #area { --base:12px; width:calc(100% - 40px); height:50vh; position:relative; margin:auto; } } }
#area>i { display:inline-block; width:100px; height:22px; font:bold 14px/20px sans-serif; }
#area>i:last-child {position:absolute;right:var(--base);bottom:10%;background-image:url('a;b');color:red!important;color:blue}
</style><div id=area><i>1</i><i>2</i><i id=pin>3</i></div><div id=next></div>
""");
var ml = new Layout(modern.Sheet, (v, s) => v.Length * s.Size);
ml.Run(modern.Dom, 800, 600);
var boxes5 = ml.Items.Where(d => d.Node.Tag == "i").ToArray();
Check(boxes5.Length == 3 && boxes5[0].X == 20 && boxes5[1].X == 120 && boxes5[0].Y == boxes5[1].Y, "inline boxes and calc width");
var pin5 = boxes5[2];
Check(pin5.X == 668 && pin5.Y == 248, "absolute bottom and inherited variable");
Check(pin5.Style.Size == 14 && pin5.Style.Get("line-height") == "20px", "font shorthand");
Check(pin5.Style.Get("color") == "red" && CssResources.ImageUrl(pin5.Style.Get("background-image")) == "a;b", "quoted semicolon and important");
Check(ml.Anchors["next"] == 300 && ml.Anchors["pin"] == 248, "viewport height, flow and anchors");
var many = new Css(string.Concat(Enumerable.Range(0, 2600).Select(i => $".k{i}{{color:red}}")) + "#m{color:lime}");
Check(many.Compute(fifth.Find("m")!, null).Get("color") == "lime", "rule index beyond 1024");
var biliUrl = new Uri("https://www.bilibili.com/");
Check(Loader.AssetAllowed(biliUrl, new("https://i0.hdslb.com/a.jpg")), "static CDN");
foreach (var blocked in new[] { "https://evilhdslb.com", "https://hdslb.com.evil.test", "https://other.test", "http://i0.hdslb.com", "https://i0.hdslb.com:7777", "https://foo@i0.hdslb.com" })
    Check(!Loader.AssetAllowed(biliUrl, new(blocked)), "reject " + blocked);
Check(!Loader.ResourcesAllowed(biliUrl, new("https://i0.hdslb.com/s")), "CDN not a form origin");
const string script5 = """
<html><body><div id=test data-item-id=initial></div>
<script type=application/json>{"hi":1}</script>
<script>
let counter=0, flag=true;
const data=JSON.parse('{"n":[1,2,3,4],"label":"cat"}');
const box=document.getElementById('test');
const next=data.n.filter(n=>n%2===0).map((n,i)=>n*2+i);
let obj={tag:data.label, next, ok:true, empty:null};
obj['tag']=obj.tag.toUpperCase();
const nope=false && missing();
const yep=flag || counter++;
const choice=yep ? obj.tag : missing();
const total=obj.empty ?? 5;
for(const x of next){counter+=x;}
document.addEventListener('DOMContentLoaded',()=>{
 box.dataset.itemId=choice;
 box.textContent=JSON.stringify({counter,total,choice,next});
 box.append(document.createTextNode('!'));
 box.setAttribute('state',document.readyState);
});
window.addEventListener('load',()=>{box.setAttribute('done',document.readyState);});
</script></body></html>
""";
var p5 = Page.From(home, script5);
p5.EnableScript();
Check(p5.Log.Count == 0, "object and callback script " + string.Join(", ", p5.Log));
var test5 = p5.Dom.Find("test")!;
Check(test5["data-item-id"] == "CAT", "object property, dataset, conditional short circuit");
Check(test5.Content == """{"counter":13,"total":5,"choice":"CAT","next":[4,9]}!""", "JSON round trip, map/filter, iteration and nullish coalescing");
Check(test5["state"] == "interactive" && test5["done"] == "complete", "DOM ready then load");
Check((await Worker.Parse(script5, default, true)).Find("test")!.Content == test5.Content, "isolated script init");
Check((await Worker.Parse(script5, default)).Find("test")!.Content == "", "network default static");
Check((await Worker.Parse("<meta http-equiv=Content-Security-Policy content='default-src none'>" + script5, default, true)).Find("test")!.Content == "", "skip inline with CSP");
var siblingDir = Directory.CreateTempSubdirectory();
try
{
    string html5 = Path.Combine(siblingDir.FullName, "main.html");
    await File.WriteAllTextAsync(html5, "<p id=p></p><script src='main.js' defer></script><script>const n=12;</script>");
    await File.WriteAllTextAsync(Path.Combine(siblingDir.FullName, "main.js"), "document.querySelector('#p').textContent=n*2;");
    Check((await Loader.Load(new(html5), default, true)).Dom.Find("p")!.Content == "24", "deferred sibling file");
    Check((await Loader.Load(new(html5), default)).Dom.Find("p")!.Content == "", "local scripts opt-in");
}
finally { siblingDir.Delete(true); }
var library5 = Demo.Open(new("kit://catalog/"));
Check(library5.Log.Count == 0 && Css.QueryAll(library5.Dom, "article").Count() == 6, "catalog init " + string.Join(", ", library5.Log));
var query5 = library5.Dom.Find("search")!;
query5.Attr["value"] = "科学";
Check(library5.Dispatch(query5, "input") && library5.Dom.Find("count")!.Content == "共 2 本", "callback closure and filter " + string.Join(", ", library5.Log));
Check(Css.QueryAll(library5.Dom, "article[data-topic=科学]").Count() == 2, "dataset selector");
query5.Attr["value"] = "none";
Check(library5.Dispatch(query5, "input") && !Css.QueryAll(library5.Dom, "article").Any(), "replaceChildren and empty state");
Check(CssColor.TryArgb("#f008", out var red5) && (uint)red5 == 0x88ff0000, "short alpha hex");
Check(CssColor.TryArgb("rgba(12, 34, 56, 0.5)", out var rgb5) && (uint)rgb5 == 0x800c2238, "rgba");
Check(CssColor.TryArgb("rgb(100% 0 0 / 50%)", out var pct5) && (uint)pct5 == 0x80ff0000, "rgb percentages");
Check(!CssColor.TryArgb("rgba(1,2,NaN,1)", out _), "reject nonfinite colors");
// One 8x8 grayscale block with DC difference zero and an immediate end-of-block.
byte[] gray5 = [255,216,255,219,0,67,0,..Enumerable.Repeat((byte)1,64),
    255,192,0,11,8,0,8,0,8,1,1,17,0,
    255,196,0,38,0,1,..new byte[16],16,1,..new byte[16],
    255,218,0,8,1,1,0,0,63,0,63,255,217];
var grayImage5 = new Jpeg(gray5).Decode();
Check(grayImage5 is { Width: 8, Height: 8 } && grayImage5.Pixels.Chunk(4).All(x => x.SequenceEqual(new byte[] { 128, 128, 128, 255 })), "baseline JPEG grayscale pixels");
try { new Jpeg(gray5[..^2]).Decode(); throw new Exception("truncated JPEG accepted"); } catch (InvalidDataException) { Check(true, "truncated JPEG scan"); }
Check((await Worker.Image(gray5, default)).Pixels.SequenceEqual(grayImage5.Pixels), "JPEG worker transfer");
var clamp5 = Flow(Page.From(home, "<div style='-webkit-line-clamp:2;width:50px'>一二三四五六七八九十一二三四五六</div>"), 200);
Check(clamp5.Items.Where(d => d.Text != null).Select(d => d.Y).Distinct().Count() == 2, "clamp card title to two lines");
using (var retryServer = new TcpListener(IPAddress.Loopback, 0))
using (var retryTime = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
{
    retryServer.Start();
    var uri = new Uri($"http://127.0.0.1:{((IPEndPoint)retryServer.LocalEndpoint).Port}/");
    var responses = Task.Run(async () =>
    {
        for (int i = 0; i < 3; i++)
        {
            using var c = await retryServer.AcceptTcpClientAsync(retryTime.Token);
            using var stream = c.GetStream();
            using var sr = new StreamReader(stream);
            while (!string.IsNullOrEmpty(await sr.ReadLineAsync(retryTime.Token)))
            {
            }
            var body = i switch
            {
                0 => "<link rel=stylesheet href=main.css><p>test</p>",
                1 => "",
                _ => "p{color:green}"
            };
            string status = i == 1 ? "503 Service Unavailable" : "200 OK";
            var mime = i == 0 ? "text/html" : "text/css";
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: {mime}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
        }
    });
    var retried = await Loader.Load(uri, retryTime.Token);
    await responses;
    Check(retried.Log.Count == 0 && retried.Sheet.Compute(Css.Query(retried.Dom, "p")!, null).Get("color") == "green", "retry transient stylesheet failure");
}
await Modern.Run(Check);
await RuntimeChecks.Run(Check);
DisplayChecks.Run(Check);
Features.Run(Check);
Advanced.Run(Check);
More.Run(Check);
Standards.Run(Check);
await QuickJSChecks.Run(Check);
await QuickJSNetwork.Run(Check);
await Release085.Run(Check);
await Release086.Run(Check);
await Release087.Run(Check);
Release088.Run(Check);
Release089.Run(Check);
Release0810.Run(Check);
Release0811.Run(Check);
Release0812.Run(Check);
Check(Release089.Geometry()==0,"Flex geometry fixtures");
await CorsNetwork.Run(Check);
return 0;
