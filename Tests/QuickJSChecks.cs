using Kit;

static class QuickJSChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../..", "Examples", "test.html"));
        using var page = await Loader.Load(new Uri(path), default, localScript: true);
        var app = page.Dom.Find("app")!;
        string Background() => page.Sheet.Compute(app, null).Get("background-color");
        check(page.Log.Any(x => x.Contains("JS 跑起来了！")), "QuickJS console forwarding");
        check(Background() == "blue", "QuickJS initial blue");
        var scene = new Layout(page.Sheet, (text, s) => text.Length * 8);
        scene.Run(page.Dom, 400, 300);
        var box = scene.Items.Single(x => x.Node == app && x.Text == null);
        check(scene.Pick(box.X + 50, box.Y + 50, 0)?.Node == app, "QuickJS click hit");
        check(page.Click(app) && page.LayoutDirty && Background() == "red", "QuickJS click changes background");
        scene = new Layout(page.Sheet, (text, s) => text.Length * 8);
        scene.Run(page.Dom, 400, 300);
        check(scene.Items.Any(x => x.Node == app && x.Style.Get("background-color") == "red"), "QuickJS red display list");
        var root = Html.Document("<div id=parent></div>");
        using var js = JsRuntime.Create(root);
        js.Run("""
            var parent = document.getElementById('parent');
            var child = document.createElement('span');
            child.id = 'child';
            child.textContent = 'hello';
            parent.appendChild(child);
            var calls = 0;
            function handler(e) { calls++; e.preventDefault(); }
            child.addEventListener('click', handler);
            """);
        check(root.Find("child")?.Content == "hello", "QuickJS create and append");
        check(js.Fire(root.Find("child")!, "click") && js.Prevented, "QuickJS event prevention");
        js.Run("child.removeEventListener('click', handler);");
        check(!js.Fire(root.Find("child")!, "click"), "QuickJS remove listener");
        js.Run("""
            var seen = '';
            parent.addEventListener('click', e => { seen = e.target.id + ':' + e.currentTarget.id; });
            child.style.color = 'green';
            setTimeout(() => { child.style.setProperty('background-color', 'red'); }, 20);
            """);
        check(js.Fire(root.Find("child")!, "click"), "QuickJS bubbling");
        check(root.Find("child")!["style"].Contains("color: green"), "QuickJS style color");
        js.Run("child.textContent = seen;");
        check(root.Find("child")!.Content == "child:parent", "QuickJS event targets");
        js.Advance(19);
        check(!root.Find("child")!["style"].Contains("red"), "QuickJS timer waits");
        js.Advance(20);
        check(root.Find("child")!["style"].Contains("background-color: red"), "QuickJS timer changes style");
        js.Run("""
            var order = [];
            parent.addEventListener('custom', () => order.push('capture'), {capture:true});
            child.addEventListener('custom', () => order.push('target'), {once:true});
            parent.addEventListener('custom', () => order.push('bubble'));
            child.classList.add('active', 'selected');
            child.classList.toggle('selected');
            parent.innerHTML = '<span id="first" class="active">one</span><span id="second">two</span>';
            var found = parent.querySelectorAll('span.active');
            parent.dataset.count = found.length;
            """);
        check(root.Find("first")?.Content == "one" && root.Find("parent")!["data-count"] == "1", "QuickJS HTML and querySelectorAll");
        js.Run("var first = document.getElementById('first'); first.classList.add('marked');");
        check(Css.Test(root.Find("first")!, ".marked.active"), "QuickJS classList");
        js.Run("first.addEventListener('custom', () => order.push('target'), {once:true});");
        js.Fire(root.Find("first")!, "custom");
        js.Fire(root.Find("first")!, "custom");
        js.Run("parent.dataset.order = order.join(',');");
        check(root.Find("parent")!["data-order"] == "capture,target,bubble,capture,bubble", "QuickJS capture and once");
        js.Run("var threw=false; try { parent.querySelector(':unknown'); } catch(e) { threw=true; } parent.dataset.threw=String(threw);");
        check(root.Find("parent")!["data-threw"] == "true", "QuickJS invalid selector throws");

        js.Run("""
            var text = document.createTextNode('hello');
            var fragment = document.createDocumentFragment();
            fragment.appendChild(text);
            first.appendChild(fragment);
            text.textContent = 'changed';
            first.setAttribute('onclick', "this.dataset.clicked = 'yes'; return false;");
            """);
        check(root.Find("first")!.Content == "onechanged", "QuickJS text and fragments");
        check(js.Fire(root.Find("first")!, "click") && js.Prevented && root.Find("first")!["data-clicked"] == "yes", "QuickJS inline click");

        js.Run("""
            var canvas = document.createElement('canvas');
            canvas.id = 'drawing'; parent.appendChild(canvas);
            var ctx = canvas.getContext('2d');
            ctx.fillStyle = 'red'; ctx.globalAlpha = 0.5;
            ctx.translate(2, 3); ctx.fillRect(0, 0, 20, 10);
            """);
        var ink = root.Find("drawing")!.Canvas!.Commands.Single();
        check(ink.Kind == "fillRect" && ink.Color == "red" && ink.Matrix.M31 == 2 && ink.Alpha == 0.5f,
            "QuickJS canvas drawing and transform");

        js.Run("""
            var tags = document.getElementsByTagName('span');
            var classes = parent.getElementsByClassName('marked');
            first.style.color = 'red';
            parent.dataset.computed = getComputedStyle(first).color;
            parent.dataset.counts = tags.length + ':' + classes.length;
            """);
        check(root.Find("parent")!["data-computed"] == "red", "QuickJS computed inline style");
        check(root.Find("parent")!["data-counts"] == "2:1", "QuickJS DOM collection queries");


        js.Run("""
            var container = document.createElement('div');
            container.id = 'container'; parent.append(container);
            container.append('one', document.createElement('b'), 'three');
            var middle = container.children[0];
            middle.setAttribute('title', 'test');
            var preceding = middle.previousSibling;
            var following = middle.nextSibling;
            container.prepend('zero');
            parent.dataset.nodes = [document.nodeType, container.nodeName,
              container.childNodes.length, preceding.nodeValue, following.data,
              middle.parentNode.id, middle.getAttributeNames()[0],
              middle.nextElementSibling === null, container.firstChild.nodeType].join('|');
            middle.outerHTML = '<i id="replaced">new</i>';
            """);
        check(root.Find("parent")!["data-nodes"] == "9|DIV|4|one|three|container|title|true|3",
            "QuickJS node relationships and text");
        check(root.Find("replaced")?.Content == "new" && root.Find("container")!.Children.Count == 4,
            "QuickJS outerHTML replacement");
        js.Run("container.replaceChildren('fresh'); parent.dataset.replaced = container.textContent;");
        check(root.Find("parent")!["data-replaced"] == "fresh" && root.Find("replaced") == null,
            "QuickJS replaceChildren");
    }
}
