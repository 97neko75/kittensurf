using Kit;

static class Standards
{
    public static void Run(Action<bool, string> check)
    {
        var dom = Html.Document("<div id=x class=box></div>");
        var x = dom.Find("x")!;
        string Value(string css, string property = "color") => new Css(css).Compute(x, null).Get(property);
        check(Value("@layer base, theme; @layer theme {.box{color:blue}} @layer base {#x{color:red}}") == "blue", "layer order precedes specificity");
        check(Value("@layer base, theme; @layer base {.box{color:red!important}} @layer theme {#x{color:blue!important}} #x{color:green!important}") == "red", "important reverses layer order");
        check(Value("@layer base {#x{color:red}} .box{color:blue}") == "blue", "unlayered normal wins");
        check(Value("@layer outer { @layer first, last; @layer first {#x{color:red!important}} @layer last {.box{color:blue!important}} }") == "red", "nested layer order");
        check(Value("@layer {.box{color:red}} @layer {.box{color:blue}}") == "blue", "anonymous layers");
        x.Attr["style"] = "color:purple!important";
        check(Value("@layer base {.box{color:red!important}}") == "purple", "inline important precedence");
        x.Attr.Remove("style");
        check(!Css.IsValidSelector(".box:not(:unknown)"), "invalid negation rejected");
        check(Css.IsValidSelector(".box:is(.box,:unknown)"), "forgiving is list");
        check(!Css.IsValidSelector(".box:has(:has(span))"), "nested has rejected");
        check(!Css.IsValidSelector(".box,") && !Css.IsValidSelector("div > > span"), "invalid selector lists");
        check(Value(".box, :unknown {color:red} .box{color:blue}") == "blue", "invalid rule list ignored");
        check(Css.Test(x, ":IS(.box, :unknown)"), "case insensitive pseudo name");
        var page = Page.From(new Uri("kit://table/"), """
            <style>body{margin:0}table{width:300px;border-spacing:0}td{padding:0}#a{width:100px}</style>
            <table><tbody><tr><td id=a>A</td><td id=b>B</td></tr>
            <tr><td id=c>C</td><td id=d>D</td></tr>
            <tr><td id=e colspan=2>wide</td></tr></tbody></table>
            """);
        var scene = new Layout(page.Sheet, (text, st) => text.Length * 8);
        scene.Run(page.Dom, 400);
        Draw Box(string id) => scene.Items.First(d => d.Node["id"] == id && d.Text == null);
        check(Box("a").X == Box("c").X && Box("b").X == Box("d").X, "table shared column tracks");
        check(Box("e").W == 300 && Box("e").Y > Box("c").Y, "table colspan");
        var spans = Page.From(new Uri("kit://table/"), """
            <style>body{margin:0}table{width:200px;border-spacing:0}td{padding:0}</style>
            <table><tr><td id=a rowspan=2>one</td><td id=b>two</td></tr>
            <tr><td id=c>three</td></tr></table>
            """);
        scene = new Layout(spans.Sheet, (text, st) => text.Length * 8);
        scene.Run(spans.Dom, 400);
        check(Box("c").X == Box("b").X && Box("a").H >= Box("b").H + Box("c").H, "table rowspan");

        var table = Html.Document("<table id=t></table>").Find("t")!;
        Html.Insert(table, "replace", "<tr><td>cell</td></tr>");
        check(table.Children.First().Tag == "tbody" && table.Content == "cell", "table fragment context");

        var forms = Html.Document("<!doctype html><form id=a><div></form></div><form id=b><input></form>");
        check(forms.Find("a")?.Parent == forms.Find("b")?.Parent, "form removed from open element stack");
        var noScript = Html.Document("<noscript><p id=fallback>fallback</p></noscript>");
        var noscript = Css.Query(noScript, "noscript")!;
        var defaults = new Css("");
        check(defaults.Compute(noscript, null).Get("display") != "none", "noscript visible without scripting");
        noScript.ScriptEnabled = true;
        check(defaults.Compute(noscript, null).Get("display") == "none", "noscript hidden with scripting");
        check(Css.Test(Html.Document("<input id=t type=TEXT>").Find("t")!, "[type=text]"), "HTML enumerated attribute matching");

    }
}
