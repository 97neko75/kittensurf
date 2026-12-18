using System.Net;
namespace Kit;

public static partial class Forms
{
    public static Node? Ancestor(Node? n, string tag)
    {
        while (n != null && n.Tag != tag)
            n = n.Parent;
        return n;
    }
    public static string Kind(Node n) => n.Tag switch
    {
        "input" => n["type"].ToLowerInvariant() switch { "" => "text", var type => type },
        "button" => n["type"] == "" ? "submit" : n["type"].ToLowerInvariant(),
        _ => n.Tag
    };
    public static bool Field(Node n) => n.Tag is "input" or "textarea" or "select";
    public static string Value(Node n)
    {
        if (n.Tag == "select")
            return Selected(n).FirstOrDefault() is { } choice ? Option(choice) : "";
        if (n.Attr.ContainsKey("value"))
            return n["value"];
        if (n.Tag == "textarea")
            return n.Content;
        return Kind(n) is "checkbox" or "radio" ? "on" : "";
    }
    public static string Option(Node o) => o.Attr.ContainsKey("value") ? o["value"] : o.Content.Trim();
    public static string Caption(Node n)
    {
        var value = Value(n);
        return Kind(n) switch
        {
            "checkbox" or "radio" => (n.Attr.ContainsKey("checked") ? "☑  " : "☐  ") + n["aria-label"],
            "select" when n.Attr.ContainsKey("multiple") => string.Join("、", Selected(n).Select(x => x.Content)) + "   ▾",
            "select" => (n.Tree().FirstOrDefault(x => x.Tag == "option" && Option(x) == value)?.Content ?? value) + "   ▾",
            "submit" => value == "" ? "提交" : value,
            "reset" => value == "" ? "重置" : value,
            "password" => "密码输入暂不支持",
            _ => value == "" ? n["placeholder"] : value
        };
    }
    public static void Check(Node n, bool state)
    {
        if (state && Kind(n) == "radio" && n["name"] != "")
        {
            var owner = Owner(n);
            foreach (var sibling in Root(n).Tree().Where(x => x.Tag == "input" && Kind(x) == "radio" && x["name"] == n["name"] && Owner(x) == owner))
                sibling.Attr.Remove("checked");
        }
        if (state)
            n.Attr["checked"] = "";
        else
            n.Attr.Remove("checked");
    }
    public static Uri Submit(Uri page, Node form, Node? submitter = null)
    {
        var button = submitter != null && Kind(submitter) == "submit" && Owner(submitter) == form && !Disabled(submitter) ? submitter : null;
        string Setting(string name) => button != null && button.Attr.ContainsKey("form" + name) ? button["form" + name] : form[name];
        if (form.Tag != "form" || Setting("method").ToLowerInvariant() is not ("" or "get"))
            throw new InvalidDataException("仅支持 GET 表单");
        if (!Uri.TryCreate(page, Setting("action"), out var target) || !Loader.ResourcesAllowed(page, target))
            throw new InvalidDataException("仅允许向当前 HTTP(S) 来源提交");
        bool validate = !form.Attr.ContainsKey("novalidate") && button?.Attr.ContainsKey("formnovalidate") != true;
        var pairs = new List<string>();
        int total = 0;
        foreach (var n in Controls(form))
        {
            if (Disabled(n))
                continue;
            string kind = Kind(n);
            if (kind is "password" or "file")
                throw new InvalidDataException("不提交密码或文件");
            if (kind is "reset" or "button" || kind == "submit" && n != button)
                continue;
            if (validate && Problem(n) is { } error)
                throw new InvalidDataException(error + " " + n["name"]);
            if (n["name"] == "" || kind is "checkbox" or "radio" && !n.Attr.ContainsKey("checked"))
                continue;
            IEnumerable<string> values = n.Tag == "select" ? Selected(n).Select(Option) : [Value(n)];
            foreach (var value in values)
            {
                string pair = WebUtility.UrlEncode(n["name"]) + "=" + WebUtility.UrlEncode(value.ReplaceLineEndings("\r\n"));
                total += pair.Length + (pairs.Count == 0 ? 0 : 1);
                if (total > 8192)
                    throw new InvalidDataException("表单过长");
                pairs.Add(pair);
            }
        }
        return new UriBuilder(target) { Query = string.Join("&", pairs) }.Uri;
    }
}
