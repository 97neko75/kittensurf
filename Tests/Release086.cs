using Kit;

static class Release086
{
    public static async Task Run(Action<bool, string> check)
    {
        bool M(string s) => Css.MediaMatches(s, 1200, 800);
        foreach (var query in new[] {
            "screen and (min-width: 60em)", "(800px < width <= 1200px)",
            "((width > 1000px) and (orientation: landscape))",
            "(width < 500px) or (height >= 800px)", "not print", "not (width < 1000px)",
            "(aspect-ratio: 3/2)", "(resolution >= 96dpi)", "(hover: hover)",
            "print, screen and (width: 1200px)", "(prefers-reduced-motion: no-preference)" })
            check(M(query), "media matches " + query);
        check(M("(min-width:1400px)and (max-width:1559.9px), (min-width: 1100px)and (max-width: 1299.9px)"),
            "minified media condition token boundaries");
        var minified = new Css("@media(min-width:1000px)and (max-width:1300px){div{display:grid}} ") { Viewport = 1200 };
        check(minified.Compute(Html.Document("<div></div>").Tree().First(n => n.Tag == "div"), null).Get("display") == "grid",
            "minified media rules enter cascade");
        foreach (var query in new[] {
            "print and (min-width: 1px)", "not screen and (width: 1200px)",
            "not (unknown-feature: yes)", "(width > 1400px) and (height > 1px)",
            "(width > 1px) and (height > 1px) or (width > 1px)", "(800px < width > 900px)",
            "screen and (width: 1200px", "(width: nonsense)" })
            check(!M(query), "media rejects " + query);

        var lineEndings = Html.Document("<p id=line>A\r\nB\rC\u0085D\u2028E\u2029F</p>");
        check(lineEndings.Find("line")?.Content == "A\nB\nC\u0085D\u2028E\u2029F",
            "HTML normalizes CR and LF while preserving Unicode separators");

        var tableWhitespace = Html.Document("<!doctype html><table>&nbsp;<tr><td>x</td></tr></table>");
        var body = tableWhitespace.Tree().First(n => n.Tag == "body");
        check(body.Children.FirstOrDefault()?.Data == "\u00a0", "HTML table fosters non-ASCII whitespace");
        var dom = Html.Document("<div title=hello></div><svg viewBox='0 0 10 10'><linearGradient id=g></linearGradient><use xlink:href='#g'/></svg>");
        check(Css.Query(dom, "[*|TiTlE]")?.Tag == "div", "HTML wildcard attribute namespace");
        check(Css.Query(dom, "svg[viewBox]") != null && Css.Query(dom, "svg[viewbox]") == null, "SVG attribute case");
        check(Css.Query(dom, "linearGradient") != null && Css.Query(dom, "lineargradient") == null, "SVG type case");
        check(Css.Query(dom, "use[*|href='#g']") != null && Css.Query(dom, "use[href]") == null, "SVG attribute namespaces");

        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string html = Path.Combine(dir.FullName, "index.html");
            await File.WriteAllTextAsync(html, """
                <style>#out {color:red} @media (width < 600px) {#out {color:green}}</style>
                <div id=out></div><script>
                const out=document.getElementById('out');
                const media=matchMedia('(width < 600px)');
                media.addEventListener('change', e=>{out.dataset.media=String(e.matches)});
                window.addEventListener('resize', ()=>{
                  out.dataset.width=String(innerWidth); out.dataset.color=getComputedStyle(out).color;
                });
                </script>
                """);
            using var page = await Loader.Load(new Uri(html), default, localScript: true, viewportWidth: 1000);
            page.ResizeViewport(500, 700);
            var outNode = page.Dom.Find("out")!;
            check(outNode["data-media"] == "true", "live media change event");
            check(outNode["data-width"] == "500" && outNode["data-color"] == "green", "resize event and computed style");
            page.ResizeViewport(900, 700);
            check(page.Dom.Find("out")!["data-media"] == "false", "media changes back");
        }
        finally { dir.Delete(true); }
        var svgDir = Directory.CreateTempSubdirectory();
        try
        {
            string html = Path.Combine(svgDir.FullName, "index.html");
            await File.WriteAllTextAsync(html, """
                <svg id=svg><linearGradient id=gradient></linearGradient></svg><div id=out></div><script>
                const ns='http://www.w3.org/2000/svg';
                const svg=document.getElementById('svg'), gradient=document.getElementById('gradient');
                const path=document.createElementNS(ns,'path');
                svg.appendChild(path);
                const comment=document.createComment('before');
                comment.data='after'; svg.appendChild(comment);
                const event=document.createEvent('Event');
                event.initEvent('test-event',true,true);
                svg.addEventListener('test-event',e=>{e.preventDefault();svg.dataset.event='yes';});
                const dispatched=svg.dispatchEvent(event);
                document.getElementById('out').dataset.event=String(!dispatched && comment.data==='after' &&
                  comment.nodeType===8 && svg.dataset.event==='yes');
                document.getElementById('out').dataset.ok=String(svg instanceof SVGElement &&
                  gradient instanceof SVGElement && path instanceof SVGElement &&
                  gradient.tagName==='linearGradient' && path.namespaceURI===ns);
                </script>
                """);
            using var page = await Loader.Load(new Uri(html), default, localScript: true);
            check(page.Dom.Find("out")!["data-ok"] == "true", "SVG DOM namespace and element types");
            check(page.Dom.Find("out")!["data-event"] == "true", "comment nodes and initialized events");
        }
        finally { svgDir.Delete(true); }
        var observerDir = Directory.CreateTempSubdirectory();
        try
        {
            string html = Path.Combine(observerDir.FullName, "index.html");
            await File.WriteAllTextAsync(html, """
                <div id=out><span id=child>old</span></div><script>
                const out=document.getElementById('out'), child=document.getElementById('child');
                const observer=new MutationObserver(records=>{
                  out.dataset.types=records.map(r=>r.type).join(',');
                });
                observer.observe(out,{subtree:true,childList:true,attributes:true,attributeFilter:['title'],
                  attributeOldValue:true,characterData:true,characterDataOldValue:true});
                child.setAttribute('title','new');
                child.firstChild.data='changed';
                child.appendChild(document.createElement('b'));
                const records=observer.takeRecords();
                out.dataset.count=String(records.length);
                out.dataset.old=String(records[1].oldValue);
                child.setAttribute('title','again');
                out.dataset.perf=String(performance.timing.navigationStart>0 &&
                  performance.getEntriesByType('navigation')[0].entryType==='navigation');
                </script>
                """);
            using var page = await Loader.Load(new Uri(html), default, localScript: true);
            var output = page.Dom.Find("out")!;
            check(output["data-count"] == "3", "mutation record count " + string.Join(" ", page.Log));
            check(output["data-old"] == "old", "character data old value");
            check(output["data-types"] == "attributes", "mutation callback and filter");
            check(output["data-perf"] == "true", "navigation performance timing");
        }
        finally { observerDir.Delete(true); }
        var modulesDir = Directory.CreateTempSubdirectory();
        try
        {
            string html = Path.Combine(modulesDir.FullName, "index.html");
            await File.WriteAllTextAsync(html, """
                <div id=out></div>
                <script type=module>
                import.meta.url;
                import('_').catch(()=>document.getElementById('out').dataset.rejected='yes');
                document.getElementById('out').dataset.modern='yes';
                </script>
                """);
            using var page = await Loader.Load(new Uri(html), default, localScript: true);
            var output = page.Dom.Find("out")!;
            check(output["data-modern"] == "yes", "dynamic import does not abort module execution " + string.Join(" ", page.Log));
            check(output["data-rejected"] == "yes", "unmapped dynamic import rejects its promise");
        }
        finally { modulesDir.Delete(true); }
    }
}
