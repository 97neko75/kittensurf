using Kit;
static class Release0810
{
    public static void Run(Action<bool,string> check)
    {
        using var page=Page.From(new Uri("kit://native/"),"""
            <!doctype html><style>
              .rack {display:flex;width:320px;gap:20px;--tone:green}
              .rack > div {flex:1 1 0px;height:42px}
              .rack:has(> .active) > #left {color:var(--tone)}
              div:unsupported {height:1000px}
            </style>
            <main class="rack"><div id="left"></div><div id="right"></div></main>
            <script>
              class Counter { #i=41n; next(){return ++this.#i} }
              const count=new Counter();
              const left=document.querySelector('.rack > #left');
              left.addEventListener('click',()=>queueMicrotask(()=>{
                left.textContent=String(count.next());
                left.nextElementSibling.classList.toggle('active');
              }));
            </script>
            """);
        page.EnableScript();
        var left=page.Dom.Find("left")!;
        check(page.Log.Count==0&&page.Click(left)&&left.Content=="42","QuickJS private field, BigInt and queued DOM event");
        var scene=new Layout(page.Sheet,(s,st)=>s.Length*8);
        scene.Run(page.Dom,800,600);
        var item=scene.Items.First(d=>d.Node==left&&d.Text==null&&!d.Content);
        check(item.Style.Get("color")=="green"&&item.W==150&&item.H==42,"LibCSS selector, variable and Flex geometry after mutation");
        check(page.Click(left)&&left.Content=="43"&&Css.Query(page.Dom,".rack:has(> .active)")==null,"QuickJS listener survives host handle collection");
        check(!Css.QueryAll(page.Dom,".rack>div:unsupported").Any(),"unsupported selector is an empty match");
    }
}
