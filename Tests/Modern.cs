using Kit;
static class Modern
{
    public static async Task Run(Action<bool, string> test)
    {
        var board = Demo.Open(new("kit://board/"));
        void Verify(bool ok, string label) => test(ok && board.Log.Count == 0, label + " " + string.Join(" ", board.Log));
        var dom = board.Dom;
        Verify(dom.Find("progress")!.Content == "已完成 1 / 3 项", "board initial");
        var cards = dom.Find("cards")!;
        var first = cards.Children.First();
        board.Click(Css.Query(first, ".toggle")!);
        Verify(dom.Find("progress")!.Content == "已完成 0 / 3 项", "board delegated toggle");
        board.Click(Css.Query(cards, ".remove")!);
        Verify(cards.Children.Count == 2, "board delegated removal");
        var entry = dom.Find("entry")!;
        board.Dispatch(entry, "submit");
        Verify(board.DefaultPrevented && !dom.Find("message")!.Attr.ContainsKey("hidden") && cards.Children.Count == 2, "board blocks invalid input");
        dom.Find("name")!.Attr["value"] = " <code> 输入 ";
        board.Dispatch(entry, "submit");
        Verify(cards.Children.Count == 3 && Css.Query(cards, "h2")?.Content == "<code> 输入" && Css.Query(cards, "code") == null, "board add literal text");
        var layout = new Layout(board.Sheet, (text, s) => text.Length * s.Size);
        foreach (var w in new[] { 1100, 375 })
        {
            layout.Run(dom, w, 700);
            var tiles = layout.Items.Where(d => d.Node.Tag == "article").ToArray();
            Verify(tiles.Length == 3 && tiles.Select(t => t.X).Distinct().Count() == (w > 800 ? 3 : 1), "board responsive " + w);
        }
        var markup = Html.Parse("<table><td>one<td>two<tr><td>three</table>");
        test(Css.QueryAll(markup, "table>tbody>tr").Count() == 2, "HTML implicit table rows and group");
        test(Css.QueryAll(markup, "tbody > tr:first-child > td").Count() == 2, "HTML inferred cells");
        var tree = Html.Parse("<section id=box><em>0</em><b>A</b><b class=x>B</b><b>C</b><b>D</b><b>E</b></section>");
        string Find(string selector) => string.Concat(Css.QueryAll(tree, selector).Select(n => n.Content));
        foreach (var (selector, expected) in new[]{
            ("b:nth-of-type(-n+2)","AB"),("b:nth-last-of-type(2n)","BD"),("b:nth-child(2n + 1)","BD"),
            ("b:nth-last-child(2)","D"),("b:first-of-type","A"),("b:last-of-type","E"),("em:only-of-type","0"),
            ("section:only-child","0ABCDE"),("section:has(> b.x) em","0"),("section:has(> i) em",""),
            ("b:not(.x, :last-child)","ACD"),("b:is(.x, :last-child)","BE"),(":where(b, i).x","B")})
            test(Find(selector) == expected, selector);
        var box = tree.Find("box")!;
        var sheet = new Css("""
        section{color:blue} :where(#box){color:red}
        :is(#box,.other){font-size:22px} section{font-size:13px}
        @media (max-width:20em), screen and (min-height:600px) and (orientation:landscape) { section{padding:10px} }
        @media (orientation:portrait){@media(max-width:40rem){section{margin:12px}}}
        @media print {section{display:none}}
        """);
        var style = sheet.Compute(box, null);
        test(style.Get("color") == "blue" && style.Size == 22, "zero where and maximum is specificity");
        test(style.Get("padding-left") == "10px" && style.Get("display") == "block", "media landscape branch");
        sheet.Viewport = 400;
        sheet.ViewportHeight = 700;
        style = sheet.Compute(box, null);
        test(style.Get("margin-top") == "12px" && style.Get("padding-left") == "", "nested portrait rem query");
        sheet.Viewport = 280;
        test(sheet.Compute(box, null).Get("padding-left") == "10px", "media comma is OR");
        box.Hovered = true;
        box.Children[0].Focused = true;
        test(Css.Test(box, ":hover:focus-within") && Css.Test(box.Children[0], ":focus"), "focus and hover states");
        var grid = new Style { ["display"] = "grid", ["gap"] = "10px", ["grid-template-columns"] = "repeat(auto-fit, minmax(120px, 1fr))" };
        var cells = Tracks.Place(grid, [new(), new()], 500).ToList();
        test(cells[0].Width == 245 && cells[1].X == 255, "grid auto-fit collapse empty columns");
        grid["grid-template-columns"] = "repeat(auto-fill, minmax(120px, 1fr))";
        test(Tracks.Place(grid, [new()], 500).First().Width == 160, "grid auto-fill reserves tracks");
        grid["grid-template-columns"] = "minmax(180px, 1fr) 2fr";
        test(Tracks.Place(grid, [new(), new()], 340).Last().Width == 150, "grid freeze minimum");
        var sizes = Page.From(new("kit://test/"), """
        <div style="width:320px;aspect-ratio:16/9" id="ratio"></div>
        <div style="display:flex;flex-direction:column-reverse;gap:12px;align-items:center"><div id=x style="width:100px;height:40px"></div><div id=y style="height:30px"></div></div>
        <div style="height:2000px"></div><a href="/go" style="position:fixed;top:10px;left:10px;width:100px;height:40px" id=pin>Go</a>
        """);
        var view = new Layout(sizes.Sheet, (v, s) => v.Length * 8);
        view.Run(sizes.Dom, 600, 500);
        Draw D(string key) => view.Items.First(d => d.Node["id"] == key);
        test(D("ratio").H == 180, "aspect ratio sizing");
        test(D("x").X == 250 && D("x").Y == D("y").Y + 42, "flex column reverse gap and center");
        view.ScrollOffset = 1500;
        test(view.Pick(18, 1520, 0, true)?.Link == "/go" && view.Pick(18, 20, 0, true) == null, "fixed hit after scrolling");
        test(view.Visible(1500, 2000, 0).Contains(view.Items.IndexOf(D("pin"))), "fixed item in scrolled viewport");
        var fields = Html.Parse("""
        <input form=f name=before value=A>
        <form id=f action=/normal>
        <fieldset disabled><legend><input name=legend value=yes></legend><input name=x required></fieldset>
        <input id=age name=age type=number min=2 max=10 step=2 value=3>
        <input id=email type=email required placeholder="mail">
        <input id=code pattern="[A-Z]{2}" value=aa>
        <select multiple name=color><option selected value=red>R</option><option selected value=blue>B</option><optgroup disabled><option selected value=green>G</option></optgroup></select>
        <button id=go formaction=/special>Go</button>
        <button id=bad formaction="https://other.test/x" formnovalidate>Bad</button>
        </form><input form=f name=after value=B>
        """);
        var f = fields.Find("f")!;
        var origin = new Uri("https://example.org/");
        test(Css.QueryAll(fields, ":invalid").Select(n => n["id"]).SequenceEqual(new[] { "f", "age", "email", "code" }), "invalid form and its three invalid fields");
        test(Css.Test(fields.Find("email")!, "input:required:placeholder-shown"), "required and placeholder");
        test(Css.Query(fields, "[name=x]:disabled") != null && Css.Query(fields, "[name=legend]:enabled") != null, "disabled fieldset legend");
        test(Forms.Problem(fields.Find("age")!)?.Contains("步长") == true, "number step");
        Forms.SetValue(fields.Find("age")!, "12");
        test(Forms.Problem(fields.Find("age")!) != null, "number maximum");
        Forms.SetValue(fields.Find("age")!, "4");
        Forms.SetValue(fields.Find("email")!, "not-email");
        test(Forms.Problem(fields.Find("email")!) != null, "email validation");
        Forms.SetValue(fields.Find("email")!, "js@example.org");
        Forms.SetValue(fields.Find("code")!, "AB");
        test(Css.Query(fields, ":invalid") == null, "validation recovers");
        var url = Forms.Submit(origin, f, fields.Find("go"));
        test(url.AbsolutePath == "/special", "submitter action");
        test(url.Query == "?before=A&legend=yes&age=4&color=red&color=blue&after=B", "external owner, multiple values, disabled optgroup " + url.Query);
        try
        {
            Forms.Submit(origin, f, fields.Find("bad"));
            throw new Exception("cross-origin target accepted");
        }
        catch (InvalidDataException) { test(true, "novalidate cannot override origin"); }
        var jsRoot = Html.Parse("<body><section id=panel><b>old</b></section><p id=out></p></body>");
        using var vm = JsRuntime.Create(jsRoot);
        vm.Run("const panel=document.querySelector('#panel'); const out=document.querySelector('#out'); panel.innerHTML='<i>A&amp;B</i>';panel.insertAdjacentHTML('beforeend','<b>C</b>');");
        var panel = jsRoot.Find("panel")!;
        test(panel.Content == "A&BC" && Html.Markup(panel) == "<i>A&amp;B</i><b>C</b>", "HTML fragment roundtrip");
        vm.Run("const clone=panel.lastElementChild.cloneNode(true);clone.textContent='D';panel.insertBefore(clone,panel.firstElementChild);panel.prepend('0');");
        test(panel.Content == "0DA&BC", "clone and insert before");
        vm.Run("out.textContent=clone.nextElementSibling.nextElementSibling.previousElementSibling.tagName;clone.toggleAttribute('hidden');");
        var output = jsRoot.Find("out")!;
        test(output.Content == "I" && panel.Children[1].Attr.ContainsKey("hidden"), "element sibling and attribute toggle");
        vm.Run("panel.style.setProperty('--accent','red');out.textContent=panel.style.getPropertyValue('--accent');panel.style.removeProperty('--accent');");
        test(output.Content == "red" && panel["style"] == "", "style properties");
        vm.Run("let seq=[2,3,4];seq.unshift(1);seq.splice(1,1,5);out.textContent=seq.slice(1).reduce((a,b)=>a+b,0)+seq.at(-1);");
        test(output.Content == "16", "array methods and reduce");
        vm.Run("out.textContent='abcd'.slice(-3).replace('c','X').repeat(2);");
        test(output.Content == "bXdbXd", "string slice replace repeat");
        vm.Run("out.textContent=`total ${seq.reduce((a,b)=>a+b,0)}, ${seq.length}`;");
        test(output.Content == "total 13, 4", "template interpolation");
        vm.Run("out.textContent=''; const handler=e=>{out.textContent+=e.target.tagName+e.currentTarget.id;e.preventDefault();}; panel.addEventListener('click',handler,{once:true});");
        test(vm.Fire(panel.Children[1]) && vm.Prevented && output.Content == "Bpanel", "bubble, target, currentTarget and preventDefault");
        test(!vm.Fire(panel.Children[1]) && !vm.Prevented, "once listener");
        vm.Run("panel.addEventListener('click',handler);panel.removeEventListener('click',handler);");
        test(!vm.Fire(panel.Children[1]), "remove listener");
        vm.Run("panel.addEventListener('click',handler);clone.addEventListener('click',e=>{e.stopPropagation();});");
        test(vm.Fire(panel.Children[1]) && !vm.Prevented, "stop propagation");
        vm.Run("out.textContent='A';Promise.resolve(3).then(x=>x+2).then(x=>{out.textContent+=x;});queueMicrotask(()=>{out.textContent+='M';});out.textContent+='B';");
        test(output.Content == "ABM5", "FIFO microtasks after script");
        vm.Run("Promise.all([Promise.resolve('A'),'B']).then(items=>{out.textContent=items.join('');});");
        test(output.Content == "AB", "promise all order");
        vm.Run("Promise.reject('x').catch(reason=>reason+'y').then(value=>{out.textContent=value;}).finally(()=>{out.textContent+='!';});");
        test(output.Content == "xy!", "promise catch and finally");
        vm.Run("new Promise((resolve,reject)=>{setTimeout(()=>resolve('later'),10);}).then(value=>{out.textContent=value;});");
        test(output.Content == "xy!" && vm.Advance(10) && output.Content == "later", "promise resolved by timer");
        vm.Run("Promise.resolve(0).then(v=>{throw 'reason';}).catch(err=>{out.textContent=err;});");
        test(output.Content == "reason", "thrown value rejects chained promise");
        try
        {
            vm.Run("function more(){queueMicrotask(more);}queueMicrotask(more);");
            throw new Exception("microtask loop");
        }
        catch (InvalidDataException) { test(true, "bounded microtask loop"); }
        test(CssColor.TryArgb("hsl(120deg 100% 50% / 50%)", out var green) && (uint)green == 0x8000ff00, "HSL alpha");
        test(CssColor.TryArgb("hsla(-0.333333turn,100%,50%,1)", out var blue) && (uint)blue == 0xff0000ff, "HSL turns");
        var gradient = Gradient.Parse("linear-gradient(to right, #f00, rgba(0,0,0,.5), #00f 80%)");
        test(gradient is { Degrees: 90 } && gradient.Stops.SequenceEqual(new float[] { 0, .4f, .8f, 1 }), "gradient interpolation and padding");
        test(Gradient.Parse("linear-gradient(red 85%, blue 20%)") == null, "invalid stop order");
        var vars = new Css("#box{--tone:blue;--Tone:red;--loop:var(--loop);color:var(--missing,var(--tone));width:var(--absent,calc(100% - 20px));background:var(--loop,var(--Tone))}").Compute(box, null);
        test(vars.Get("color") == "blue" && vars.Get("background-color") == "red", "nested variables, case and cycle fallback");
        test(vars.Px("width", 320) == 300, "calc inside variable fallback");
        var frag = Page.From(new Uri("kit://test/"), """
            <template id=tpl><style>article{color:red}</style><article id=fresh>new</article></template>
            <main></main><script>
            const main=document.querySelector('main');
            const before=document.getElementById('fresh');
            const frag=document.getElementById('tpl').content.cloneNode(true);
            const copy=frag.querySelector('article');
            const group=document.createDocumentFragment();
            group.append(copy);
            main.append(group);
            main.dataset.check=(before===null && group.childElementCount===0);
            </script>
            """);
        test(frag.Sheet.Count == 0 && frag.Dom.Find("fresh") == null && Css.Query(frag.Dom, "article") == null, "inert template contents");
        frag.EnableScript();
        test(frag.Log.Count == 0 && Css.Query(frag.Dom, "main>article")?.Content == "new" && Css.Query(frag.Dom, "main")!["data-check"] == "true", "clone template into document fragment " + string.Join(",", frag.Log));
        var accordion = Page.From(new Uri("kit://test/"), "<details name=a open id=first><summary>A</summary></details><details name=a id=second><summary id=trigger>B</summary></details>");
        accordion.Click(accordion.Dom.Find("trigger")!);
        test(!accordion.Dom.Find("first")!.Attr.ContainsKey("open") && accordion.Dom.Find("second")!.Attr.ContainsKey("open"), "grouped details disclosure");
        await Network(test);
    }
    static async Task Network(Action<bool, string> test)
    {
        using var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        server.Start();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        int total = 0;
        var origin = new Uri($"http://127.0.0.1:{((System.Net.IPEndPoint)server.LocalEndpoint).Port}/");
        var requests = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    using var socket = await server.AcceptTcpClientAsync(token);
                    using var stream = socket.GetStream();
                    using var reader = new StreamReader(stream);
                    var path = (await reader.ReadLineAsync(token))!.Split(' ')[1];
                    while (!string.IsNullOrEmpty(await reader.ReadLineAsync(token)))
                    {
                    }
                    total++;
                    var body = path switch
                    {
                        "/init.js" => "Promise.resolve(n*2).then(v=>{document.querySelector('#v').textContent=v;});",
                        "/bad.js" => "document.querySelector('#v').textContent='bad';",
                        _ => "<p id=v>static</p><script defer src='/init.js'></script><script>const n=21;</script><script defer src='/bad.js'></script><script integrity=x src='/skip.js'></script>"
                    };
                    string policy = path == "/csp" ? "Content-Security-Policy: default-src 'none'\r\n" : "";
                    string type = path == "/init.js" ? "application/javascript" : path == "/bad.js" ? "text/plain" : "text/html";
                    await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\n{policy}Content-Type: {type}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"), token);
                }
            }
            catch (OperationCanceledException) { }
        });
        var off = await Loader.Load(origin, token);
        test(off.Dom.Find("v")!.Content == "static" && total == 1, "scripts disabled by default");
        var blocked = await Loader.Load(new Uri(origin, "csp"), token, webScript: true);
        test(blocked.Dom.Find("v")!.Content == "static" && total == 2, "CSP blocks script requests");
        using var enabled = await Loader.Load(origin, token, webScript: true);
        test(enabled.Dom.Find("v")!.Content == "42" && total == 5, "isolated same-origin defer, skip integrity and wrong MIME");
        await deadline.CancelAsync();
        await requests;
    }
}
