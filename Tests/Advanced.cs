using Kit;
static class Advanced
{
    public static void Run(Action<bool, string> test)
    {
        var doc = Html.Document("<main><div class='a'><div class='b'><div class='b'><i class='x'></i></div></div></div><p class='one'></p><p class='two'><b></b></p><p class='one'></p></main>");
        test(Css.Query(doc, "main:has(> .a .x)") != null, "relative has complex descendant");
        test(Css.Query(doc, "p.one:has(+ p.two > b)") != null, "relative has sibling and child");
        test(Css.QueryAll(doc, "p:nth-child(2n of :is(.one, .two))").Single()["class"] == "two", "filtered nth child");
        test(Css.Query(doc, ".a > .b .x") != null, "combinator backtracking");
        test(Css.Query(doc, "main:not(:has(> .missing)):is(:has(.x), .no)") != null, "nested selector functions");
        var page = Page.From(new Uri("kit://test/"), """
        <style>
        main{display:grid;grid-template-columns:100px 100px;grid-template-areas:"side top" "side bottom";gap:10px}
        #s{grid-area:side;height:100px}#t{grid-area:top;height:40px}#b{grid-area:bottom;height:50px}
        section{display:flex;flex-direction:column;height:200px;gap:10px;justify-content:center}
        section div{height:30px}
        </style>
        <main><div id=s></div><div id=t></div><div id=b></div></main>
        <section><div id=f></div><div id=g></div></section>
        """);
        var l = new Layout(page.Sheet, (t, s) => t.Length * 8);
        l.Run(page.Dom, 300);
        Draw D(string id) => l.Items.First(d => d.Node["id"] == id);
        test(D("s").W == 100 && D("s").H == 100 && D("b").Y > D("t").Y, "grid multirow span");
        test(Math.Abs(D("g").Y - D("f").Y - 40) < 0.01, "column flex gap");
        test(D("f").Y > D("s").Y + 100, "column flex justify center");
    }
}
