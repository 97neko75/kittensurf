using System.Net;
using System.Text;
namespace Kit;

public static partial class Html
{
    public static string Markup(Node node, bool outer = false)
    {
        var html = new StringBuilder();
        void Add(string text)
        {
            if (text.Length + html.Length > 16384)
                throw new InvalidDataException("HTML 片段超长");
            html.Append(text);
        }
        void Write(Node n)
        {
            if (n.Tag == "#comment")
            {
                Add("<!--" + n.Data + "-->");
                return;
            }
            if (n.Tag == "#doctype")
            {
                Add("<!DOCTYPE " + n.Data + ">");
                return;
            }
            if (n.Tag == "#pi")
            {
                Add("<?" + n.Data + ">");
                return;
            }
            if (n.Tag == "#")
            {
                Add(n.Parent?.Tag is "script" or "style" ? n.Data : WebUtility.HtmlEncode(n.Data));
                return;
            }
            Add("<" + n.Tag);
            foreach (var (key, value) in n.Attr)
                Add(" " + key + "=\"" + WebUtility.HtmlEncode(value) + "\"");
            Add(">");
            if (Void.Contains(n.Tag))
                return;
            foreach (var c in n.Children)
                Write(c);
            Add("</" + n.Tag + ">");
        }
        if (outer)
            Write(node);
        else
            foreach (var child in node.Children)
                Write(child);
        return html.ToString();
    }
    public static void Insert(Node host, string position, string markup)
    {
        if (markup.Length > 16384)
            throw new InvalidDataException("HTML 片段超长");
        var parent = position is "beforebegin" or "afterend" ? host.Parent ?? throw new InvalidDataException("元素无父节点") : host;
        Node fragment;
        if (parent.Tag is "table" or "tbody" or "thead" or "tfoot" or "tr" or "colgroup" or "select")
        {
            string tag = parent.Tag;
            string prefix = tag switch
            {
                "table" => "<table id=__kit_context__>",
                "tbody" or "thead" or "tfoot" => "<table><" + tag + " id=__kit_context__>",
                "tr" => "<table><tbody><tr id=__kit_context__>",
                "colgroup" => "<table><colgroup id=__kit_context__>",
                _ => "<select id=__kit_context__>"
            };
            fragment = Document("<!doctype html>" + prefix + markup).Find("__kit_context__")!;
        }
        else fragment = Parse(markup);
        int index = position switch
        {
            "beforebegin" => parent.Children.IndexOf(host),
            "afterend" => parent.Children.IndexOf(host) + 1,
            "afterbegin" or "replace" => 0,
            "beforeend" => parent.Children.Count,
            _ => throw new InvalidDataException("无效插入位置")
        };
        int depth = 0;
        for (var p = parent; p != null; p = p.Parent)
            depth++;
        int Height(Node n) => n.Children.Count == 0 ? 1 : 1 + n.Children.Max(Height);
        if (Height(fragment) - 1 + depth > 100 || fragment.Tree().Take(2049).Count() > 2048)
            throw new InvalidDataException("HTML 片段过大");
        if (position == "replace")
            parent.Clear();
        foreach (var child in fragment.Children.ToArray())
            parent.Insert(child, index++);
    }
}
