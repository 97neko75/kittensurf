using Kit;
using System.Text.Json;

static class Release0812
{
    public static void Run(Action<bool,string> check)
    {
        var basis=new Uri("https://example.org/a/style.css");
        const string raw="""/* url(ignore.png) */ .猫{content:"url(text.png)";background:url("b;c.png")}""";
        var resolved=CssResources.Resolve(raw,basis);
        check(resolved==raw.Replace("b;c.png","https://example.org/a/b;c.png"),"LibCSS URL token spans preserve comments, strings and UTF-8");
        check(CssResources.Urls(raw).SequenceEqual(["b;c.png"]),"only real CSS resource tokens are fetched");
        check(CssResources.ImageUrl(@"URL(icon\2e svg)")=="icon.svg","escaped CSS resource");
        var doc=Html.Document("<main><p id=x data-text='*|div'></p></main>");
        var x=doc.Find("x")!;
        check(Css.Query(doc,"main *|p[data-text='*|div']")==x,"wildcard namespace preserves literal attribute");
        check(!Css.IsValidSelector("#123[data-item]"),"numeric ID requires an escape");
        var css=new Css("""
            main {--width:42px;--tone:blue}
            main > #x {width:calc(var(--width) + 2 * 4px); color:VAR(--tone);content:"var(--tone)"}
            """);
        var style=css.Compute(x,css.Compute(x.Parent!,null));
        check(style.Px("width",100)==50 && style.Get("color")=="blue","LibCSS typed values and inherited custom properties");
        check(style.Get("content").Trim('"')=="var(--tone)","quoted function name stays literal");
        check(Style.Length("clamp(1px, min(20%, 100px) + 30px / 2, 95px)",400,16,-1)==95,"nested CSS math uses token dimensions");
        check(Style.Length("calc(1px / 0)",200,16,7)==7,"invalid dimension calculation uses fallback");
        using var page=Page.From(new Uri("https://example.org/"),"""
            <p id=result></p>
            <script nomodule>throw new Error('unexpected legacy entry')</script>
            <script type=module>const v=await Promise.resolve(42n);document.querySelector('#result').textContent=String(v);</script>
            """);
        page.EnableScript();
        check(page.Dom.Find("result")?.Content=="42"&&page.Log.Count==0,"QuickJS inline ES module and top-level await");
        const string url="https://example.org/app.js";
        var graph=JsonSerializer.Deserialize<Dictionary<string,string[]>>(ModuleScan.Scan(
            JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string,string>{{url,"/* import 'fake'; */ import './dep.js'; throw new Error('compile only')"}})))!;
        check(graph[url].SequenceEqual(["https://example.org/dep.js"]),"QuickJS module scan ignores comments without executing user code");
    }
}
