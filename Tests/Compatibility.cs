using Kit;
using System.Text.Json;
using System.Text;
static class Compatibility
{
    static string FileText(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Compat", name)).ReplaceLineEndings("\n");
    static string Dump(Node root)
    {
        var b = new StringBuilder();
        void Walk(Node node, int depth)
        {
            string indent = "| " + new string(' ', 2 * depth);
            b.Append(indent).Append(node.Tag switch
            {
                "#" => "\"" + node.Data + "\"",
                "#comment" => "<!-- " + node.Data + " -->",
                "#doctype" => "<!DOCTYPE " + node.Data + ">",
                "#pi" => "<?" + node.Data + ">",
                _ => "<" + (Foreign.Namespace(node) is { Length: > 0 } ns ? ns + " " : "") + Foreign.Name(node) + ">"
            }).Append('\n');
            foreach (var pair in node.Attr.OrderBy(p => p.Key, StringComparer.Ordinal))
                b.Append(indent).Append("  ").Append(Foreign.Attribute(node, pair.Key)).Append("=\"").Append(pair.Value).Append("\"\n");
            foreach (var child in node.Children)
                Walk(child, depth + 1);
        }
        foreach (var node in root.Children)
            Walk(node, 0);
        return b.ToString().TrimEnd();
    }
    public static int HtmlCorpus()
    {
        int total = 0, passed = 0, skipped = 0;
        foreach (var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Compat", "html"), "*.dat").Order())
        {
            int t = 0, p = 0, skip = 0;
            foreach (var block in File.ReadAllText(path).ReplaceLineEndings("\n").Split("#data\n").Skip(1))
            {
                if (!block.Contains("#document\n") || block.Contains("#document-fragment") || block.Contains("#script-on") || block.Contains("#script-off"))
                {
                    skip++;
                    continue;
                }
                var input = block.Split("\n#errors")[0];
                var expected = block.Split("#document\n")[1].TrimEnd();
                t++;
                try
                {
                    string actual=Dump(Html.Document(input));
                    if (actual == expected) p++;
                    else if(Environment.GetEnvironmentVariable("KIT_CORPUS_DIFF")=="1")
                        Console.WriteLine($"DIFF {Path.GetFileName(path)} #{t} INPUT {System.Text.Json.JsonSerializer.Serialize(input)}\nEXPECTED {expected}\nACTUAL {actual}\nEND");
                }
                catch (Exception) { }
            }
            Console.WriteLine($"{Path.GetFileName(path)} {p}/{t} skipped={skip}");
            total += t;
            passed += p;
            skipped += skip;
        }
        Console.WriteLine($"CORPUS HTML {passed}/{total} ({100.0 * passed / total:F2}%) skipped={skipped}");
        return passed * 5 >= total * 4 ? 0 : 1;
    }
    public static int QuickJSExpressions()
    {
        var cases = JsonSerializer.Deserialize<string[][]>(FileText("js.json"))!;
        int passed = 0;
        foreach (var (entry, index) in cases.Select((entry, index) => (entry, index)))
        {
            try
            {
                var root = Html.Document("<p id=out></p>");
                using var runtime = JsRuntime.Create(root);
                runtime.Run("document.getElementById('out').textContent=(" + entry[0] + ");");
                if (root.Find("out")!.Content == entry[1]) { passed++; continue; }
                Console.WriteLine($"QuickJS #{index + 1} {entry[0]} expected {entry[1]} got {root.Find("out")!.Content}");
            }
            catch (Exception ex) { Console.WriteLine($"QuickJS #{index + 1} {entry[0]}: {ex.Message}"); }
        }
        Console.WriteLine($"RESULT QuickJS {passed}/{cases.Length} ({100.0 * passed / cases.Length:F2}%)");
        return passed * 5 >= cases.Length * 4 ? 0 : 1;
    }
    public static int Run()
    {
        int failures = 0;
        void Suite(string name, IEnumerable<(string input, string expected)> cases, Func<string, string> run)
        {
            int total = 0, ok = 0;
            foreach (var item in cases)
            {
                total++;
                string actual;
                try
                {
                    actual = run(item.input);
                }
                catch (Exception e) { actual = "ERROR " + e.Message; }
                if (actual == item.expected)
                {
                    ok++;
                    continue;
                }
                string Brief(string x) => x.Replace("\n", " ")[..Math.Min(120, x.Length)];
                Console.WriteLine($"{name} #{total} {Brief(item.input)} | expected {Brief(item.expected)} | got {Brief(actual)}");
            }
            Console.WriteLine($"RESULT {name} {ok}/{total} ({100.0 * ok / total:F2}%)");
            if (ok * 5 < total * 4)
                failures++;
        }
        var html = FileText("tests1.dat").Split("#data\n").Skip(1).Select(c => (c.Split("\n#errors")[0], c.Split("#document\n")[1].TrimEnd()));
        Suite("HTML", html, x => Dump(Html.Document(x)));
        var doc = Html.Parse(FileText("content.xhtml"));
        var group = doc.Find("root")!;
        foreach (string prefix in new[] { "any-namespace", "no-namespace" })
        {
            var div = new Node("div");
            div.Attr["id"] = prefix;
            group.Append(div);
            for (int i = 1; i <= 4; i++)
            {
                var child = new Node("div");
                child.Attr["id"] = prefix + "-div" + i;
                div.Append(child);
            }
        }
        var css = JsonSerializer.Deserialize<JsonElement[]>(FileText("css.json"))!.Select(c => (c[0].GetString()!, string.Join(",", c[1].EnumerateArray().Select(x => x.GetString()))));
        Suite("CSS", css, x => string.Join(",", Css.QueryAll(doc, x).Where(n => n != doc).Select(n => n["id"])));
        var js = JsonSerializer.Deserialize<string[][]>(FileText("js.json"))!.Select(c => (c[0], c[1]));
        Suite("JS", js, x =>
        {
            var root = Html.Parse("<p id=out></p>");
            using var quickRuntime = JsRuntime.Create(root); quickRuntime.Run("document.getElementById('out').textContent=(" + x + ");");
            return root.Find("out")!.Content;
        });
        return failures;
    }
}
