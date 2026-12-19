using Kit;
using System.Text.Json;
static class Release089
{
    public static int Geometry()
    {
        using var cases = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Compat",Environment.GetEnvironmentVariable("KIT_FLEX_REFERENCE") ?? "flex.json")));
        int total=0, passed=0;
        foreach(var test in cases.RootElement.EnumerateArray())
        {
            total++;
            using var page=Page.From(new Uri("kit://flex/"),"<!doctype html><style>body{margin:0}</style>"+test[0].GetString());
            var layout=new Layout(page.Sheet,(s,st)=>s.Length*st.Size*.5f);
            layout.Run(page.Dom,800,600);
            bool ok=true;
            int i=0;
            foreach(var rect in test[1].EnumerateArray())
            {
                string id="i"+i++;
                var box=layout.Items.FirstOrDefault(d=>d.Node["id"]==id && d.Text==null && !d.Content);
                if(box==null){ok=false;Console.WriteLine($"#{total} missing {id}");continue;}
                float[] actual=[box.X,box.Y,box.W,box.H];
                if(actual.Where((v,k)=>!float.IsFinite(v)||Math.Abs(v-rect[k].GetSingle())>.1).Any())
                {
                    if(ok)Console.WriteLine($"#{total} {id} {string.Join(',',actual)} expected {string.Join(',',rect.EnumerateArray())}");
                    ok=false;
                }
            }
            if(ok)passed++;
        }
        Console.WriteLine($"Flex geometry {passed}/{total} ({100.0*passed/total:F2}%)");
        return passed==total?0:1;
    }
    public static void Run(Action<bool,string> check)
    {
        var doc = Html.Document("""
        <!doctype html><main id="app" lang="zh-Hant-TW">
        <section class="card"><div id="1:a" class="hot"></div></section>
        <section class="card" id="last"></section><details open></details>
        <input id="rating" type="number" min="1" max="5" value="6">
        </main>
        """);
        var app = doc.Find("app")!;
        check(Css.Query(doc,":scope > body > main")==app,"document scope");
        check(Css.Query(app,":scope > section:has(> :is(.hot,.new)) + section")==doc.Find("last"),"scope nested relative selectors");
        check(Css.Query(doc,"section:nth-last-child(1 of :where(.card):not(:has(.hot)))")==doc.Find("last"),"filtered reverse index");
        check(Css.Query(doc,"#app:lang('zh-*-TW')")==app,"language range");
        check(Css.Query(Html.Parse("<input checked>"),"input:checked")==null,"checked excludes text input");
        check(Css.Query(doc,@"section:\69 s(#last)")==doc.Find("last"),"escaped functional pseudo");
        check(Css.Query(doc,"details:open")!=null,"open details");
        check(Css.Query(doc,"input:out-of-range")==doc.Find("rating") && !Css.Test(doc.Find("rating")!,":in-range"),"numeric range");
        check(!Css.IsValidSelector("div:lang(en,)") && !Css.IsValidSelector("div:has(> :has(b))"),"invalid functional arguments");
        var css = new Css("section:has(> #\\31 \\:a){color:green} section.card{color:red}");
        check(css.Compute(doc.Find("1:a")!.Parent!,null).Get("color")=="green","relative has specificity");
        check(Html.Document("<!doctype html><!--ok--!><p>next").Children.Any(n=>n.Tag=="#comment"&&n.Data=="ok"),"comment termination");
        check(Html.Document("<math><annotation-xml encoding='text/html'><div id=x>ok</div></annotation-xml></math>").Find("x")?.Parent?.Tag=="annotation-xml","MathML HTML island");
        using var js = JsRuntime.Create(doc);
        js.Run("const el=document.getElementById('last');const host=el.parentElement;");
        void Eval(string expression,string label)
        {
            js.Run("el.setAttribute('result', String(!!("+expression+")));");
            check(doc.Find("last")!["result"]=="true",label);
        }
        Eval("document.querySelector('#'+CSS.escape('1:a')).id==='1:a'","CSS.escape roundtrip");
        Eval("CSS.supports('display','flex') && CSS.supports('selector(section:has(> .hot))') && !CSS.supports('display','wobble')","CSS feature detection");
        Eval("el.isConnected && el.getRootNode()===document && !document.createElement('div').isConnected","root and connectedness");
        js.Run("el.className='a a b';const saved=el.classList; saved.replace('a','ready');");
        Eval("saved.length===2 && saved[0]==='ready' && saved.item(3)===null && [...saved].join(',')==='ready,b'","live class tokens");
        js.Run("el.dataset.userId=17;const record=el.dataset;");
        Eval("record===el.dataset && record.userId==='17' && Object.keys(record).includes('userId') && 'userId' in record","dataset enumeration");
        Eval("delete record.userId && record.userId===undefined && !el.hasAttribute('data-user-id')","dataset delete");
        Eval("el.toggleAttribute('hidden') && el.hidden && !el.toggleAttribute('hidden',false)","attribute toggle");
        js.Run("el.insertAdjacentHTML('beforeend','<span>two</span>');el.insertAdjacentText('afterbegin','one');el.insertAdjacentElement('beforeend',document.createElement('i'));");
        Eval("el.textContent==='onetwo' && el.lastElementChild.tagName==='I'","adjacent insertion");
        js.Run("const old=el.lastElementChild;old.before('x');old.after('y');old.replaceWith('z');");
        Eval("!old.isConnected && el.textContent==='onetwoxzy'","sibling mutation");
        Eval("el.replaceChild(document.createTextNode('first'),el.firstChild).nodeValue==='one' && el.textContent==='firsttwoxzy'","replace child");
        js.Run("""
        host.insertAdjacentHTML('beforeend','<form id=f><input type=radio required name=r><input type=radio name=r><select><option>A</option><option value=b>B</option></select><textarea>Hello</textarea></form>');
        const form=document.querySelector('#f'), [first,second,select,memo]=form.elements;
        """);
        Eval("!form.checkValidity() && form.matches(':invalid') && first.form===form && memo.value==='Hello'","form ownership and constraints");
        js.Run("first.checked=true; second.checked=true; select.selectedIndex=1;");
        Eval("!first.checked && second.checked && form.checkValidity() && second.matches(':checked')","radio group checkedness");
        Eval("select.value==='b' && select.selectedOptions[0]===select.options[1] && select.selectedIndex===1","select option state");
        Eval("(select.selectedIndex=-1,select.selectedIndex===-1 && select.value==='')","clear selection");
        js.Run("memo.setCustomValidity('invalid');");
        Eval("memo.validationMessage==='invalid' && !form.checkValidity()","custom validity");
        check(js.DrainErrors().Count==0,"DOM runtime diagnostics");
        using var page=Page.From(new Uri("kit://layout/"),"""
        <style>body{margin:0}main{display:flex;flex-flow:row nowrap;width:480px;height:120px;gap:12px}
        .wrapper{display:contents}#a{flex:1}#b{flex:2}#c{height:50%}</style>
        <main><div class=wrapper><div id=a><div id=c></div></div><div id=b></div></div></main>
        """);
        var layout=new Layout(page.Sheet,(t,st)=>t.Length*st.Size*.5f);
        layout.Run(page.Dom,800,600);
        Draw Box(string id)=>layout.Items.First(d=>d.Node["id"]==id&&d.Text==null);
        check(Box("a").W==156 && Box("b").X==168 && Box("b").W==312,"contents children participate in flex");
        check(Math.Abs(Box("c").H-60)<.001f,$"percentage descendant sees stretched height {Box("c").H}");
        using var wrapped = Page.From(new Uri("kit://stretch/"),"""
        <style>body{margin:0}main{display:flex;flex-wrap:wrap;gap:10px;width:200px;height:110px}
        section{flex:0 0 150px}aside{height:50%}</style>
        <main><section><aside id=top></aside></section><section><aside id=bottom></aside></section></main>
        """);
        layout = new Layout(wrapped.Sheet,(t,st)=>t.Length*st.Size*.5f);
        layout.Run(wrapped.Dom,800,600);
        check(Math.Abs(Box("top").H-25)<.001 && Math.Abs(Box("bottom").Y-60)<.001,"wrapped stretch reflows descendants");
        using var cjk = Page.From(new Uri("kit://cjk/"),"""
        <style>body{margin:0}main{display:flex;width:160px}nav{flex:none;width:80px}</style>
        <main><div id=caption>这是一个可以换行的视频标题</div><nav id=action>收藏</nav></main>
        """);
        layout = new Layout(cjk.Sheet,(t,st)=>t.Length*16);
        layout.Run(cjk.Dom,800,600);
        check(Box("caption").W==80 && Box("action").X==80,"CJK automatic minimum does not push out toolbar");
    }
}
