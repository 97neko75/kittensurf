using Kit;

static class Release088
{
    public static void Run(Action<bool, string> check)
    {
        var doc = Html.Document("<main id=app><div class='card active'><img id=a><section><img id=b></section></div><img id=c><div class=card><div class=card><img id=d></div></div></main>");
        void Expect(string selector, params string[] ids) => check(Css.QueryCoreAll(doc, selector).Select(n => n["id"]).SequenceEqual(ids), "core: " + selector);
        Expect("img", "a", "b", "c", "d");
        Expect("#a", "a");
        Expect(".active > img", "a");
        Expect(".active img", "a", "b");
        Expect("main#app > div.card.active img", "a", "b");
        Expect("#app>img", "c");
        Expect("#app\t>\nimg", "c");
        Expect("#app > .card img", "a", "b", "d");
        Expect("#A");
        Expect(".Active img");
        foreach (var invalid in new[] { "", " ", "#", ".", "img>", ">img", "img >> div", "img:hover", "img[src]", "img + img", "img ~ img", "img, div", "*", "img#1", "img / div" })
            check(Css.ParseCoreSelector(invalid) == null && !Css.QueryCoreAll(doc, invalid).Any(), "core rejects: " + invalid);
        check(Css.QueryAll(doc, "img:first-child").Any(), "advanced selector remains available");
    }
}
