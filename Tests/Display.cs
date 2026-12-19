using Kit;
static class DisplayChecks
{
    public static void Run(Action<bool, string> test)
    {
        test(Html.Parse("&NotEqualTilde;&fjlig;&CounterClockwiseContourIntegral;").Content == "≂\u0338fj∳", "multi-scalar HTML5 references");
        test(Html.Parse("&#x80; &#128512 &#0; &#xD800; &#x110000;").Content == "€ 😀 � � �", "numeric replacement and C1 remapping");
        test(Html.Parse("&notit; &amp= &unknown;").Content == "¬it; &= &unknown;", "legacy longest prefix");
        test(Html.Parse("<a title='&notit; &amp= &copy &copy;'>").Children[0]["title"] == "&notit; &amp= © ©", "attribute exception");
        test(Html.Parse("<script>&copy;</script><textarea>&copy;</textarea>").Content == "&copy;©", "raw vs RCDATA");
        using var page = Page.From(new Uri("kit://test/"), """
        <style>
        p {--ink:navy}
        p::before {content:'A' attr(data-id);color:var(--ink)}
        p:after {content:'\2192'}
        #demo::before {color:green}
        span::after {content:'B'}
        svg {color:red}
        path {stroke:blue}
        </style><p id=demo data-id=7><span>Z</span></p>
        <a href='/icon'><svg viewBox="0 0 40 20" width="80"><g transform="translate(2 3)" fill="currentColor">
        <rect x="1" y="2" width="4" height="5"/><circle cx="3" cy="3" r="2"/>
        <path d="M0 0h3v1l-3 0z M2 2 c1 1 2 2 3 3 s2 2 3 3 Q9 10 11 12 T13 14 A3 3 0 0 1 18 16"/>
        <polygon points="0,0 1,1 2,0"/><polyline points="0,0 1,1 2,0"/><path d="M ZZ"/>
        </g></svg></a>
        """);
        var layout = new Layout(page.Sheet, (text, s) => text.Length * 8);
        layout.Run(page.Dom, 800);
        var text = layout.Items.Where(d => d.Text != null).ToArray();
        test(string.Concat(text.Select(d => d.Text)) == "A7ZB→", "generated text order attr and escape");
        test(text[0].Style.Get("color") == "green" && page.Dom.Find("demo")!.Content == "Z", "pseudo specificity and DOM separation");
        var draw = layout.Items.Single(d => d.Node.Tag == "svg");
        test(draw.W == 80 && draw.H == 40 && draw.Link == "/icon", "SVG intrinsic ratio and anchor");
        var shapes = VectorArt.Build(draw.Node, page.Sheet, draw.Style);
        test(shapes.Count == 5 && shapes[0].Fill == "red" && shapes[2].Stroke == "blue", "SVG style and malformed path recovery");
        test(shapes[0].Paths[0].Points[0] == new System.Numerics.Vector2(3, 5), "SVG group transform");
        test(shapes[2].Paths.Count == 2 && shapes[2].Paths[0].Closed && shapes[2].Paths[1].Points[^1] == new System.Numerics.Vector2(20, 19), "SVG multiple subpaths curves and elliptical arc");
        test(shapes[3].Paths[0].Closed && !shapes[4].Paths[0].Closed, "polygon vs polyline");
        var nested = new Css("""
            @supports (display:grid) and (gap: 1rem) {
              .panel { display:grid; & > span { color:green; } .child { font-weight:700; } padding:3px;
                @media (min-width:700px) { & > span {font-size:23px} }
              }
            }
            @supports not (position:sticky) { .panel {position:relative} }
            @supports (display:unknown) {span {color:red}}
            """);
        var panel = Html.Parse("<div class=panel><span class=child></span></div>").Children[0];
        var parent = nested.Compute(panel, null);
        var st = nested.Compute(panel.Children[0], parent);
        test(parent.Get("display") == "grid" && parent.Get("padding-left") == "3px" && parent.Get("position") == "relative", "supports and declarations after nested rule");
        test(st.Get("color") == "green" && st.Get("font-weight") == "700" && st.Size == 23, "nested selectors and media");
        nested.Viewport = 500;
        test(nested.Compute(panel.Children[0], parent).Size != 23, "nested breakpoint re-evaluation");
        using var pulse = Demo.Open(new Uri("kit://pulse/"));
        test(pulse.Log.Count == 0 && pulse.Click(pulse.Dom.Find("next")!) && pulse.Dom.Find("level")!.Content == "91", "embedded async journal");
        var journal = new Layout(pulse.Sheet, (t, s) => t.Length * 8);
        journal.Run(pulse.Dom, 530);
        test(journal.Items.Any(i => i.Text == "02") && journal.Items.Any(i => i.Text == "cm") && journal.Items.Any(i => i.Node.Tag == "svg"), "journal responsive render after update");
        var dom = Html.Parse("<p id=result></p>");
        using var quickRuntime = JsRuntime.Create(dom); quickRuntime.Run("""
        const nil=null;
        let count=0;
        const missing=nil?.test(count++).name ?? 'fallback';
        const item={nested:{val:'ok'}};
        document.querySelector('#result').textContent=missing+count+item?.nested?.val;
        """);
        test(dom.Find("result")!.Content == "fallback0ok", "optional chain skips argument side effects");
    }
}
