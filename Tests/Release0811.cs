using Kit;
static class Release0811
{
    internal static void Run(Action<bool,string> check)
    {
        var dom=Html.Document("<!doctype html><body><main><i class=a></i><b></b><i class=c id=x></i></main></body>");
        check(Css.Query(dom,"main :nth-child(2 of .a, .c)")==dom.Find("x"),"filtered nth-child list");
        check(Html.Document("<pre>&#10;x</pre>").Content=="x","pre skips a reference newline");
        check(Html.Document("<select><input id=i>").Find("i")?.Parent?.Tag=="body","input closes select");
        check(Html.Document("<b><i>A</b>B").Tree().Count(n=>n.Tag=="i")==2,"reconstruct misnested formatting");
        using var js=JsRuntime.Create(dom);
        js.Run("const out=document.getElementById('x');");
        void Eval(string expr,string label){
            js.Run("out.textContent=String(("+expr+"));");
            check(dom.Find("x")!.Content=="true",label);
        }
        js.Run("""
            const url=new URL('/a?x=1#tab','https://example.com/'), params=url.searchParams;
            params.append('x', 'a b'); params.delete('x','1');
            """);
        Eval("url.href==='https://example.com/a?x=a+b#tab' && params.size===1","live URL params retain hash");
        js.Run("url.search='?a=3&a=4';");
        Eval("params===url.searchParams && params.has('a','4') && params.getAll('a').length===2","URL updates same params object");
        Eval("atob(btoa('AB\x00\xff'))==='AB\x00\xff'","base64 byte round trip");
        js.Run("const enc=new TextEncoder(), dec=new TextDecoder(), bytes=enc.encode('猫🐈');");
        Eval("bytes.length===7 && dec.decode(bytes.slice(0,5),{stream:true})==='猫' && dec.decode(bytes.slice(5))==='🐈'","streaming UTF-8");
        Eval("enc.encodeInto('a🐈',new Uint8Array(3)).read===1","no partial code points");
        js.Run("""
            const ac=new AbortController(), et=new EventTarget(); let hits=0;
            et.addEventListener('task',()=>hits++,{signal:ac.signal});
            et.dispatchEvent(new Event('task'));ac.abort('stop');et.dispatchEvent(new Event('task'));
            """);
        Eval("hits===1 && AbortSignal.any([ac.signal]).reason==='stop'","abort event subscription");
        js.Run("fetch('/example',{signal:ac.signal}).catch(e=>out.textContent=String(e))");
        check(dom.Find("x")!.Content=="stop","fetch rejects with supplied abort reason");
        using var page=Page.From(new Uri("kit://orbit/"),File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Examples","orbit.html")));
        page.EnableScript();
        var root=page.Dom;
        Node Id(string value)=>root.Find(value)??throw new Exception(value+string.Join(' ',page.Log));
        check(Id("feed").Children.Count==8,"Orbit dynamic cards");
        page.Click(Id("popular"));
        check(Id("feed").Children[0]==Id("track4"),"Orbit popularity order");
        page.Click(Css.Query(Id("track4"),".label")!);
        check(Css.Query(root,".name")?.Content=="Far horizon","click through nested card");
        page.Click(Id("recent"));
        check(Id("feed").Children.Count==1&&Id("track4").Parent==Id("feed"),"recent view");
        page.Click(Id("discover"));
        Id("search").Attr["value"]="japan";page.Dispatch(Id("search"),"input");
        check(Id("feed").Children.Count==1&&Id("track7").Parent==Id("feed"),"search by country");
        page.Click(Id("discover"));
        foreach(int width in new[]{1280,768,390}){
            var layout=new Layout(page.Sheet,(s,style)=>s.Length*style.Size*.54f);
            layout.Run(root,width,950);
            var tiles=layout.Items.Where(d=>d.Node.Tag=="article"&&d.Text==null&&!d.Content).ToArray();
            check(tiles.Length==8&&tiles.Count(t=>Math.Abs(t.Y-tiles[0].Y)<.5f)==(width==1280?4:width==768?2:1)
                &&tiles.All(t=>t.X>=0&&t.X+t.W<=width+1),"Orbit real row geometry "+width);
        }
    }
}
