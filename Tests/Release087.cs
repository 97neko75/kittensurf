using Kit;

static class Release087
{
    public static async Task Run(Action<bool, string> check)
    {
        var rawText = Html.Document("<head><noframes><b>fallback</b>&amp;</noframes></head><body><noembed><b>embed</b>&amp;</noembed></body>");
        var noframes = rawText.DocumentTree().First(n => n.Tag == "noframes");
        var noembed = rawText.DocumentTree().First(n => n.Tag == "noembed");
        check(noframes.Parent?.Tag == "head" && noframes.Content == "<b>fallback</b>&amp;" &&
              noembed.Content == "<b>embed</b>&amp;" && !noembed.Children.Any(n => n.Tag == "b"),
            "noframes and noembed parse HTML raw text in their proper context");
        var foreignText = Html.Document("<svg><plaintext><g id=inside></g></plaintext></svg><p id=after>after</p>");
        check(foreignText.Find("inside")?.Tag == "g" && foreignText.Find("after")?.Content == "after",
            "foreign plaintext does not consume the rest of the HTML document");
        var timerDoc = Html.Document("<div id=count></div>");
        using (var runtime = JsRuntime.Create(timerDoc))
        {
            runtime.Run("""
                const target=document.getElementById('count'); let done=0;
                for (let n=0;n<48;n++) setTimeout(()=>{let v=0;for(let i=0;i<3000;i++)v+=i;target.textContent=String(++done)},0);
                """);
            for (int i = 0; i < 50 && runtime.Scheduled; i++) runtime.Advance(1);
            check(!runtime.Scheduled && timerDoc.Find("count")?.Content == "48" && runtime.DrainErrors().Count == 0,
                "timer batches continue on later turns without dropping callbacks");
        }
        check(Loader.SourceCandidate("small.jpg 400w, medium.jpg 800w, large.jpg 1600w", 2, 1200, 800, "(max-width: 600px) 100vw, 50vw") == "large.jpg",
            "responsive image width candidates use sizes and device density");
        check(Loader.SourceCandidate("small.jpg 400w, medium.jpg 800w, large.jpg 1600w", 1, 500, 800, "(max-width: 600px) 100vw, 50vw") == "medium.jpg",
            "responsive image evaluates matching media condition");
        check(Loader.SourceCandidate("data:image/png;base64,abcd 1x, image.png 2x", 1) == "data:image/png;base64,abcd",
            "srcset preserves commas in data URLs");
        var selectors = Html.Document("<ul id=list><li id=a class=hot></li><li class=skip></li><li id=b class=hot></li><li id=c class=hot></li></ul>");
        check(Css.QueryAll(selectors, "#list > li:nth-child(2n\tOF\n.hot)").Select(n => n["id"]).SequenceEqual(new[] { "b" }),
            "nth-child accepts CSS whitespace around filtered selector list");
        check(Css.QueryAll(selectors, "#list > li:nth-last-child(1\tof\n.hot)").Select(n => n["id"]).SequenceEqual(new[] { "c" }),
            "nth-last-child counts the filtered list in reverse");
        var ranked = new Css("#list li:nth-child(1\t of\n.hot){color:green} #list li.hot{color:red}");
        check(ranked.Compute(selectors.Find("a")!, null).Get("color") == "green", "filtered nth-child contributes selector specificity");
        using (var fixture = Page.From(new Uri("kit://grid/"), """
            <style>
            body{margin:0}.feed{display:grid;width:1200px;grid-template-columns:repeat(5,minmax(0,1fr));grid-auto-rows:150px;gap:16px}
            .hero{grid-column:span 2;grid-row:span 2}
            </style><div class=feed><div id=hero class=hero></div><div id=a></div><div id=b></div><div id=c></div><div id=d></div><div id=e></div><div id=f></div></div>
            """))
        {
            var layout = new Layout(fixture.Sheet, (text, style) => text.Length * style.Size * .5f);
            layout.Run(fixture.Dom, 1200, 800);
            Draw Box(string id) => layout.Items.First(d => d.Node["id"] == id && d.Text == null && !d.Content);
            check(Math.Abs(Box("hero").W - 470.4f) < 1 && Math.Abs(Box("hero").H - 316) < 1,
                "spanning hero respects implicit grid row sizes");
            check(Math.Abs(Box("a").X - 486.4f) < 1 && Math.Abs(Box("a").H - 150) < 1 &&
                  Math.Abs(Box("d").Y - Box("a").Y - 166) < 1,
                "cards avoid hero and form two correctly sized rows");
        }
        using (var fractional = Page.From(new Uri("kit://grid/"), """
            <style>body{margin:0}#grid{display:grid;width:200px;height:400px;grid-template-columns:1fr;
            grid-template-rows:100px 1fr 2fr;gap:0}</style>
            <div id=grid><div id=x></div><div id=y></div><div id=z></div></div>
            """))
        {
            var layout = new Layout(fractional.Sheet, (text, style) => text.Length * style.Size * .5f);
            layout.Run(fractional.Dom, 500, 800);
            Draw Box(string id) => layout.Items.First(d => d.Node["id"] == id && d.Text == null && !d.Content);
            check(Math.Abs(Box("x").H - 100) < 1 && Math.Abs(Box("y").H - 100) < 1 && Math.Abs(Box("z").H - 200) < 1,
                "explicit fractional grid rows share remaining definite height");
        }
        var directory = Directory.CreateTempSubdirectory("kit-images-");
        try
        {
            string png = Path.Combine(directory.FullName, "hero.png");
            await File.WriteAllBytesAsync(png, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAAAAABX3VL4AAAADklEQVR4nGPglmMwCgUAAW4AsT6IU8EAAAAASUVORK5CYII="));
            string webp = Path.Combine(directory.FullName, "hero.webp");
            await File.WriteAllBytesAsync(webp, Convert.FromBase64String("UklGRjQAAABXRUJQVlA4TCcAAAAvAUAAEB8gEEjaH3oNAUGR/6PNv4Cg6LrlAuZGg4K0DVjU3Yj+xwMA"));
            var decodedWebp = await Worker.Image(await File.ReadAllBytesAsync(webp), default);
            check(decodedWebp.Width == 2 && decodedWebp.Height == 2 && decodedWebp.Pixels[2] == 255 && decodedWebp.Pixels[3] == 255 &&
                decodedWebp.Pixels[8] == 255 && decodedWebp.Pixels[11] == 128, "WebP decoder returns straight-alpha pixels through isolated worker");
            check(Raster.Png(decodedWebp.EncodePng()).Pixels.SequenceEqual(decodedWebp.Pixels), "preview PNG preserves decoded WebP pixels");
            string picturePath = Path.Combine(directory.FullName, "picture.html");
            await File.WriteAllTextAsync(picturePath, "<picture><source media='(min-width: 900px)' type='image/webp' srcset='hero.webp'><img src='hero.png'></picture>");
            using (var picturePage = await Loader.Load(new Uri(picturePath), default, viewportWidth: 1200))
            {
                var picture = picturePage.Dom.DocumentTree().First(n => n.Tag == "img");
                check(picture["src"] == "hero.png" && picture.ImageSource == "hero.webp" && (await picturePage.DecodeImages(default)).ContainsKey("hero.webp"),
                    "picture selects and decodes a matching WebP source without changing src");
                picturePage.ResizeViewport(600, 800);
                check(picture.ImageSource == "hero.png", "picture reselects source after viewport change");
                picturePage.ResizeViewport(1200, 800);
                check(picture.ImageSource == "hero.webp", "picture reselects source when viewport widens");
            }
            string html = Path.Combine(directory.FullName, "index.html");
            await File.WriteAllTextAsync(html, """
              <style id=theme>#out{color:red}@media(min-width:1300px){#out{color:blue}}</style>
              <div id=out></div><template id=initial><em>原始</em></template><script>
              const output=document.getElementById('out');
              const reactive=value=>Object.prototype.toString.call(value)==='[object Object]' ? new Proxy(value,{}) : value;
              output.dataset.domTag=String(Object.prototype.toString.call(output)==='[object HTMLDivElement]' &&
                Object.prototype.toString.call(document.createTextNode('x'))==='[object Text]' &&
                getComputedStyle(reactive(output)).color==='blue' && typeof navigator.vendor==='string');
              const token=Symbol('framework');output.style[token]='stored';
              output.dataset.symbol=String(output.style[token]==='stored' && getComputedStyle(output).paddingRight==='0px');
              output.style.setProperty('-webkit-line-clamp','2');
              output.style.setProperty('--颜色','red');
              output.dataset.propertyNames=String(output.style.getPropertyValue('-webkit-line-clamp')==='2' &&
                output.style.getPropertyValue('--颜色')==='red');
              output.dataset.firstColor=getComputedStyle(output).color;
              const extra=document.createElement('style');extra.textContent='#out{color:purple!important}';
              document.head.appendChild(extra);
              output.dataset.addedColor=getComputedStyle(output).color;
              extra.remove();output.dataset.removedColor=getComputedStyle(output).color;
              const comment=document.createComment('before');comment.textContent='after';
              output.dataset.comment=String(comment.data==='after' && comment.textContent==='after');
              const template=document.createElement('template');
              template.innerHTML='<section class=from-template><b>动态模板</b></section>';
              const clone=document.importNode(template.content,true);
              const initial=document.getElementById('initial');
              document.getElementById('out').dataset.template=String(
                template.content.firstChild.tagName==='SECTION' && initial.content.firstChild.tagName==='EM' &&
                template.innerHTML.includes('动态模板') && clone.firstChild.tagName==='SECTION');
              document.body.appendChild(clone);
              setTimeout(()=>{
                const image = document.createElement('img');
                image.id='hero'; image.onload=()=>{
                  const out=document.getElementById('out');
                  out.dataset.loaded=String(image.naturalWidth)+'x'+String(image.naturalHeight);
                  out.dataset.complete=String(image.complete);
                  out.dataset.count=String(Number(out.dataset.count||0)+1);
                  out.dataset.current=image.currentSrc;
                  if(out.dataset.count==='1') image.setAttribute('srcset','hero.webp 1x');
                };
                image.src='hero.png'; document.body.appendChild(image);
                document.getElementById('theme').textContent='#out{color:red}@media(min-width:1300px){#out{color:green}}';
                document.getElementById('out').dataset.jsColor=getComputedStyle(document.getElementById('out')).color;
              },20);
              </script>
              """);
            using var page = await Loader.Load(new Uri(html), default, localScript: true, viewportWidth: 1400, viewportHeight: 800);
            check(page.Dom.Find("out")!["data-symbol"] == "true", "style objects preserve symbol properties and computed zero padding");
            check(page.Dom.Find("out")!["data-comment"] == "true", "comment textContent updates character data");
            check(page.Dom.Find("out")!["data-property-names"] == "true", "style declarations accept vendor and Unicode custom properties");
            check(page.Dom.Find("out")!["data-dom-tag"] == "true", "DOM objects retain their platform types under reactive frameworks");
            check(page.Dom.Find("out")!["data-first-color"] == "blue" && page.Dom.Find("out")!["data-added-color"] == "purple" &&
                  page.Dom.Find("out")!["data-removed-color"] == "blue", "stylesheet cache tracks inserted and removed rules");
            check(page.Dom.Find("out")!["data-template"] == "true" && Css.Query(page.Dom, ".from-template") != null,
                "template fragments can be parsed, imported and inserted");
            page.ResizeViewport(1400, 800);
            page.Advance(30);
            var image = page.Dom.Find("hero")!;
            check(image != null && !page.Images.ContainsKey("hero.png"), "script inserts image after initial resource loading");
            check(page.Sheet.Viewport == 1400 && page.Sheet.Compute(page.Dom.Find("out")!, null).Get("color") == "green" && page.Dom.Find("out")!["data-js-color"] == "green", "dynamic stylesheet retains viewport");
            var loaded = await page.LoadAdditionalImagesAsync(new[] { "hero.png", "hero.png" }, default);
            check(loaded.Count == 1 && loaded["hero.png"].Width == 2 && loaded["hero.png"].Height == 2, "new local image is fetched and decoded");
            check(page.Images.ContainsKey("hero.png"), "new image is available to painters");
            page.NotifyImageReady(image!, 2, 2);
            check(page.Dom.Find("out")!["data-loaded"] == "2x2" && page.Dom.Find("out")!["data-complete"] == "true", "image load callback sees natural dimensions");
            check(image!.ImageSource == "hero.webp" && image["src"] == "hero.png", "script changes responsive image without overwriting src");
            var next = await page.LoadAdditionalImagesAsync(new[] { image.ImageSource }, default);
            check(next.ContainsKey("hero.webp"), "updated responsive image loads after DOM mutation");
            page.NotifyImageReady(image, 2, 2);
            check(page.Dom.Find("out")!["data-count"] == "2" && page.Dom.Find("out")!["data-current"].EndsWith("hero.webp"),
                "image load callback observes updated currentSrc");
            page.NotifyImageReady(image, 2, 2);
            check(page.Dom.Find("out")!["data-count"] == "2", "image load event emitted once per source");
        }
        finally { directory.Delete(true); }
    }
}
