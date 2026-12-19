using Kit;
static class Features
{
    public static void Run(Action<bool, string> test)
    {
        var page = Page.From(new Uri("kit://test/"), """
        <style>
        main {display:grid;grid-template-areas:"top top top" "side main main";gap:10px;grid-auto-rows:40px}
        #side {grid-area:side}
        #title {grid-area:top}
        #text {grid-area:main; inline-size:50px;block-size:20px;place-self:center}
        @media (30em <= width < 800px) { #title {padding-inline: 6px 9px} }
        </style><main><div id=text></div><div id=title dir=rtl></div><div id=side></div></main>
        """);
        var layout = new Layout(page.Sheet, (t, s) => t.Length * 8);
        layout.Run(page.Dom, 620);
        Draw Get(string id) => layout.Items.First(i => i.Node["id"] == id);
        test(Get("title").Y == 0 && Get("title").W == 620, "named grid area spans columns in first row");
        test(Get("side").W == 200 && Get("side").Y == 50, "auto rows and row gaps");
        test(Get("text").W == 50 && Get("text").H == 20 && Get("text").X == 390 && Get("text").Y == 60, "logical dimensions and grid place-self");
        test(Get("title").Style.Get("padding-right") == "6px" && Get("title").Style.Get("padding-left") == "9px", "RTL logical shorthand");
        layout.Run(page.Dom, 800);
        test(!Get("title").Style.ContainsKey("padding-right"), "exclusive range boundary");
        var tracks = Tracks.Place(new Style { ["display"] = "grid", ["grid-template-columns"] = "1fr 1fr 1fr", ["grid-auto-flow"] = "dense" }, [new() { ["grid-column"] = "span 2" }, new() { ["grid-column"] = "span 2" }, new()], 300).ToArray();
        test(tracks.Single(t => t.Index == 2).X == 200 && tracks.Single(t => t.Index == 2).Row == 0, "dense backfill");
        var doc = Html.Document("<title>Page</title><main><p>hello<!--comment-->world</p></main>");
        test(doc.Children[0].Children[0].Tag == "head" && doc.Children[0].Children[1].Tag == "body", "implicit document containers");
        test(Css.Query(doc, "body > main > p")!.Content == "helloworld", "comments excluded from text content");
        using var vm = JsRuntime.Create(doc);
        vm.Run("""
          const map=new Map();map.set("a",4).set("b",5);map.delete("a");
          const unique=new Set([2,2,3]);unique.add(4);
          document.body.dataset.items=Array.from(unique).join('-')+map.get('b');
          let value='';try{throw 'error';}catch(e){value=e;}finally{value+='!';}
          document.body.dataset.caught=value;
        """);
        test(Css.Query(doc, "body")!["data-items"] == "2-3-45", "collection mutation and iteration");
        vm.Run("""
          class Counter {
            constructor(n=0){this.n=n;}
            add(step){this.n+=step;return this.n;}
            static initial(){return 7;}
          }
          const c=new Counter(Counter.initial());
          document.body.dataset.total=c.add(2)+c.add(3);
          document.body.dataset.epoch=new Date(0).toISOString();
        """);
        test(Css.Query(doc, "body")!["data-total"] == "21", "class instance fields and static methods");
        test(Css.Query(doc, "body")!["data-epoch"] == "1970-01-01T00:00:00.000Z", "UTC serialization");
        test(Css.Query(doc, "body")!["data-caught"] == "error!", "catch and finally execution");
    }
}
