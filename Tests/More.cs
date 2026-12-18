using Kit;
static class More
{
    public static void Run(Action<bool,string> test)
    {
        var doc=Html.Document("<div dir=rtl><input id=a readonly><textarea id=b></textarea><p contenteditable id=c></p></div>");
        test(Css.QueryAll(doc,":dir(rtl)").Count()==4,"inherited direction");
        test(Css.Query(doc,"#a:read-only")!=null&&Css.Query(doc,"#b:read-write")!=null&&Css.Query(doc,"#c:read-write")!=null,"editable pseudo classes");
        var table=Html.Document("<table><svg><g></g></svg><tr><td>x</td></tr></table>");
        test(Css.Query(table,"body > svg > g")!=null&&Css.Query(table,"table td")?.Content=="x","foster SVG before table");
        var page=Page.From(new Uri("kit://test/"),"""
        <style>main{display:grid;grid-template-columns:100px 100px;gap:10px}
        #a{grid-column:1 / 3;grid-row:1 / 3;height:100px}
        #b{height:20px}#c{height:30px}</style>
        <main><div id=a></div><div id=b></div><div id=c></div></main>
        """);
        var layout=new Layout(page.Sheet,(t,s)=>t.Length*8);layout.Run(page.Dom,300);
        Draw D(string id)=>layout.Items.First(d=>d.Node["id"]==id);
        test(D("a").W==210&&D("b").Y>=D("a").H&&D("c").Y==D("b").Y&&D("c").X==D("b").X+110,"explicit grid spans reserve cells");
        var fractions=Tracks.Place(new Style { ["display"]="grid", ["grid-template-columns"]="minmax(100px, .5fr) .5fr", ["gap"]="0px" }, [new(),new()], 300).ToArray();
        test(fractions[0].Width==150&&fractions[1].Width==150,"fractional grid tracks");
        var frozen=Tracks.Place(new Style { ["display"]="grid", ["grid-template-columns"]="minmax(200px,1fr) 1fr", ["gap"]="0px" }, [new(),new()], 300).ToArray();
        test(frozen[0].Width==200&&frozen[1].Width==100,"grid track minimum freeze");
        var lines=Tracks.Place(new Style { ["display"]="grid", ["grid-template-columns"]="repeat(3,1fr)", ["gap"]="0px" }, [new() { ["grid-column-start"]="2", ["grid-column-end"]="-1", ["grid-row-start"]="1" },new()], 300).ToArray();
        test(lines[0].X==100&&lines[0].Width==200&&lines[1].X==0,"grid longhand placement");
        var layers=Page.From(new Uri("kit://test/"),"""
        <style>body{margin:0}#low,#high{position:fixed;left:0;top:0;width:100px;height:100px}
        #low{z-index:1}#high{z-index:2}#child{position:absolute;z-index:999;left:0;top:0;width:100px;height:100px}</style>
        <div id=low><div id=child></div></div><div id=high></div>
        """);
        var stack=new Layout(layers.Sheet,(t,s)=>t.Length*8);stack.Run(layers.Dom,300,200);
        test(stack.Pick(20,20,0)?.Node["id"]=="high","stacking contexts isolate child z-index");
        var p=Html.Document("<!doctype html><p>one<div>two</div>");
        test(Css.Query(p,"body > p")?.Content=="one"&&Css.Query(p,"body > div")?.Content=="two","standards paragraph closure");
        var q=Html.Document("<p>x<table></table>");
        test(Css.Query(q,"p > table")!=null,"quirks table in paragraph");
    }
}
