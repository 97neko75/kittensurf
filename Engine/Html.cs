using System.Net;
using System.Text.RegularExpressions;
namespace Kit;

public sealed class Node(string tag, Node? parent = null, string data = "")
{
    public bool Hovered, Focused, Target;
    public string? NamespaceHint { get; internal set; }
    public string CustomValidity { get; set; } = "";
    public Canvas2D? Canvas
    {
        get; set;
    }
    public string Tag { get; } = tag;
    public Node? Parent { get; internal set; } = parent;
    public string Data { get; internal set; } = data;
    public bool ScriptEnabled { get; set; }
    public Dictionary<string, string> Attr { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<Node> Children { get; } = [];
    public string this[string key] => Attr.GetValueOrDefault(key, "");
    internal bool SelectionCleared;
    internal string? SelectedImage { get; set; }
    public string ImageSource => SelectedImage ?? this["src"];
    public IEnumerable<Node> Tree()
    {
        yield return this;
        foreach (var child in Children)
            foreach (var n in child.Tree())
                yield return n;
    }
    // Keep template markup for serialization but omit its descendants from document queries.
    public IEnumerable<Node> DocumentTree()
    {
        yield return this;
        if (Tag == "template")
            yield break;
        foreach (var child in Children)
            foreach (var n in child.DocumentTree())
                yield return n;
    }
    public bool Element => !Tag.StartsWith('#');
    public string Content => string.Concat(Tree().Where(n => n.Tag == "#").Select(n => n.Data));
    public void Remove()
    {
        Parent?.Children.Remove(this);
        Parent = null;
    }
    public Node Clone(bool deep)
    {
        int remaining = 4096;
        Node Copy(Node source, Node? parent)
        {
            if (--remaining < 0)
                throw new InvalidDataException("复制节点过多");
            var result = new Node(source.Tag, parent, source.Data) { NamespaceHint = source.NamespaceHint };
            foreach (var pair in source.Attr)
                result.Attr[pair.Key] = pair.Value;
            if (deep)
                foreach (var item in source.Children)
                    result.Children.Add(Copy(item, result));
            return result;
        }
        return Copy(this, null);
    }
    public void Append(Node n) => Insert(n, Children.Count);
    public void Insert(Node n, int index)
    {
        if (index < 0 || index > Children.Count)
            throw new InvalidDataException("无效位置");
        if (n.Parent == this && Children.IndexOf(n) < index)
            index--;
        int depth = 0;
        for (Node? p = this; p != null; p = p.Parent)
        {
            if (p == n || ++depth > 100)
                throw new InvalidDataException("DOM 层级错误");
        }
        int Depth(Node child) => child.Children.Count == 0 ? 1 : 1 + child.Children.Max(Depth);
        if (Depth(n) + depth > 100)
            throw new InvalidDataException("DOM 层级错误");
        if (n.Tag == "#fragment")
        {
            var children = n.Children.ToArray();
            n.Clear();
            foreach (var child in children)
                child.Parent = this;
            Children.InsertRange(index, children);
            return;
        }
        n.Remove();
        n.Parent = this;
        Children.Insert(index, n);
    }
    public void Clear()
    {
        foreach (var c in Children)
            c.Parent = null;
        Children.Clear();
    }
    public void Replace(string value)
    {
        Clear();
        if (value != "")
            Children.Add(new("#", this, value));
    }
    public Node? Find(string id) => id == "" ? null : DocumentTree().FirstOrDefault(n => n["id"] == id);
}

public static partial class Html
{
    static readonly Regex Attribute = new("""([^\s=/>]+)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+)))?""", RegexOptions.NonBacktracking);
    static bool HtmlSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';
    static bool HtmlWhitespace(string text) => text.All(HtmlSpace);
    static readonly HashSet<string> Void = new("area base basefont bgsound br col embed hr img input link meta param source track wbr".Split());
    // Script data has escaped and double-escaped states. In the latter,
    // an apparent end tag is text until the double escape is left.
    static (int end, bool discardRest) ScriptEnd(string source, int start)
    {
        int state = 0;
        bool At(int pos, string value) => pos + value.Length <= source.Length &&
            source.AsSpan(pos, value.Length).Equals(value, StringComparison.OrdinalIgnoreCase);
        bool Delimiter(int pos) => pos < source.Length && source[pos] is ' ' or '\t' or '\n' or '\r' or '\f' or '/' or '>';
        for (int p = start; p < source.Length; p++)
        {
            if (state == 0 && At(p, "<!--"))
            {
                state = 1;
                p += 3;
                if (p + 1 < source.Length && source[p + 1] == '>') state = 0;
                continue;
            }
            if (state != 0 && At(p, "-->")) { state = 0; p += 2; continue; }
            if (state == 1 && At(p, "<script") && Delimiter(p + 7))
            { state = 2; p += 6; continue; }
            if (At(p, "</script") && Delimiter(p + 8))
            {
                if (state == 2) { state = 1; p += 7; continue; }
                // EOF in the tag or attribute states drops the unfinished token.
                bool quoted = false;
                char quote = '\0';
                for (int k = p + 8; k < source.Length; k++)
                {
                    char c = source[k];
                    if (quoted) { if (c == quote) quoted = false; }
                    else if (c is '\'' or '"') { quoted = true; quote = c; }
                    else if (c == '>') return (p, false);
                }
                return (p, true);
            }
        }
        return (source.Length, false);
    }
    public static Node Document(string s) => Parse(s, true);
    public static Node Parse(string s, bool document = false)
    {
        if (s.Length > 3000000)
            throw new InvalidDataException("页面过大");
        s = s.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\0', '\uFFFD');
        var root = new Node("root");
        var at = root;
        int i = 0, count = 0, depth = 0;
        Node? html = null, head = null, bodyElement = null, formPointer=null;
        Dictionary<Node,Node> fosterReturns = [];
        bool standards=false, hasDoctype=false;
        bool afterBody = false, ended = false, framesetOk = true, afterFrameset = false;
        Node Make(Node parent, string tag, string data = "")
        {
            var n = new Node(tag, parent, data);
            parent.Children.Add(n);
            return n;
        }
        void Enter(Node n)
        {
            at = n;
            depth = 0;
            for (var p = n; p.Parent != null; p = p.Parent)
                if (++depth > 100)
                    throw new InvalidDataException("嵌套过深");
        }
        void Ensure(string tag)
        {
            if (!document || bodyElement != null || at != root && at != html && at != head)
                return;
            html ??= Make(root, "html");
            head ??= Make(html, "head");
            if (tag is "title" or "meta" or "base" or "basefont" or "bgsound" or "link" or "script" or "style" or "noscript" or "noframes" or "template" or "head")
                Enter(head);
            else
                Enter(bodyElement = Make(html, tag == "frameset" ? "frameset" : "body"));
        }
        void Misc(string name, string data)
        {
            if (document)
                Make(ended ? root : afterBody ? html! : at, name, data);
        }
        static bool Format(string tag) => tag is "a" or "b" or "big" or "code" or "em" or "font" or "i" or "nobr" or "s" or "small" or "strike" or "strong" or "tt" or "u";
        static bool Special(string tag) => tag is "div" or "p" or "button" or "section" or "article" or "li" or "ul" or "ol" or "aside" or "main" or "h1" or "h2" or "h3" or "header" or "footer" or "blockquote" or "pre" or "table";
        // Reparent a misnested formatting run around the first intervening block.
        List<Node> dormant = [];
        bool Repair(string name)
        {
            if (!Format(name))
                return false;
            Node? block = null, format = at;
            while (format != null && format.Tag != name)
            {
                if (format.Tag is "table" or "td" or "th" or "template" or "marquee")
                    return true;
                if (Special(format.Tag))
                    block = format;
                format = format.Parent;
            }
            if(format?.Parent==null)return false;
            if(block==null)
            {
                // Reconstruct the still-active inline formatting on the next
                // phrasing token, without introducing empty wrappers at EOF.
                var remaining=new Stack<Node>();
                for(var p=at;p!=null&&p!=format;p=OpenParent(p))
                    if(Format(p.Tag))remaining.Push(p);
                Close(name);
                dormant.InsertRange(0,remaining);
                return true;
            }
            var resume = new Stack<Node>();
            for (var leaf = at; leaf != block; leaf = leaf.Parent!)
                if (Format(leaf.Tag))
                    resume.Push(leaf);
            var originalBlock = block;
            var parent = format.Parent;
            var run = new List<Node>();
            for (var p = block.Parent; p != format; p = p!.Parent)
                if (Format(p!.Tag))
                    run.Add(p);
            block.Remove();
            var wrapper = format.Clone(false);
            foreach (var child in block.Children)
            {
                child.Parent = wrapper;
                wrapper.Children.Add(child);
            }
            block.Children.Clear();
            block.Append(wrapper);
            foreach (var original in run)
            {
                var copy = original.Clone(false);
                copy.Append(block);
                block = copy;
            }
            parent.Append(block);
            Enter(originalBlock);
            foreach (var item in resume)
            {
                var next = item.Clone(false);
                at.Append(next);
                Enter(next);
            }

            return true;
        }
        // Formatting elements closed by an implied paragraph end are reconstructed
        // when subsequent phrasing content is inserted.
        void CloseParagraph()
        {
            if (!InScope("p", true))
                return;
            var pending = new List<Node>();
            for (var p = at; p != null && p.Tag != "p"; p = p.Parent)
                if (Format(p.Tag))
                    pending.Add(p);
            pending.Reverse();
            Close("p");
            dormant = pending;
        }
        void Reconstruct()
        {
            if (!document || dormant.Count == 0)
                return;
            foreach (var original in dormant)
            {
                var copy = original.Clone(false);
                at.Append(copy);
                Enter(copy);
            }
            dormant.Clear();
        }
        void Add(string str, bool raw = false)
        {
            if (document && (at == root || at == html || at == head) && bodyElement == null)
            {
                if (at != head)
                    str = str.TrimStart(' ', '\t', '\n', '\r', '\f');
                if (str.Length == 0)
                    return;
                if (!HtmlWhitespace(str))
                {
                    if (at == head)
                    {
                        string trimmed = str.TrimStart(' ', '\n', '\r', '\t', '\f');
                        if (trimmed.Length != str.Length)
                            Make(at, "#", str[..(str.Length - trimmed.Length)]);
                        str = trimmed;
                    }
                    Ensure("#");
                }
            }
            if (str.Length == 0)
                return;
            if (document && at.Tag is not ("style" or "script" or "title" or "textarea") && at != head && at != root && (!HtmlWhitespace(str) || dormant.Count>0))
                Reconstruct();
            string data = raw ? str : DecodeReferences(str);
            if (document && bodyElement?.Tag == "body" && at != head && !raw && !HtmlWhitespace(data))
                framesetOk = false;
            if (document && at.Tag == "frameset")
            {
                data = string.Concat(data.Where(HtmlSpace));
                if (data.Length == 0) return;
            }
            if (document && bodyElement?.Tag == "frameset" && at.Tag != "noframes" && (afterFrameset || ended))
            {
                data = string.Concat(data.Where(HtmlSpace));
                if (data.Length > 0) Make(html!, "#", data);
                return;
            }
            if(document && at.Tag=="colgroup" && !HtmlWhitespace(data))Close("colgroup");
            if (document && !HtmlWhitespace(data) && at.Tag is "table" or "tbody" or "thead" or "tfoot" or "tr" && Forms.Ancestor(at, "table") is { } fosterTable && fosterTable.Parent is { } parent)
            {
                int slot=parent.Children.IndexOf(fosterTable);
                if(slot>0 && parent.Children[slot-1].Tag=="#")parent.Children[slot-1].Data+=data;
                else parent.Children.Insert(slot,new Node("#",parent,data));
                return;
            }
            Make(at, "#", data);
        }
        Node? OpenParent(Node n) => fosterReturns.TryGetValue(n, out var insertion) ? insertion : n.Parent;
        void Close(string name)
        {
            for (var p = at; p.Parent != null; p = OpenParent(p)!)
            {
                if (p.Tag != name)
                    continue;
                var next = OpenParent(p)!;
                for (var q = at; q != next;)
                {
                    var previous = OpenParent(q)!;
                    fosterReturns.Remove(q);
                    q = previous;
                }
                at = next;
                depth = 0;
                for (var q = at; q.Parent != null; q = OpenParent(q)!)
                    depth++;
                return;
            }
        }
        Node? OpenAncestor(string tag)
        {
            for (Node? p = at; p != null; p = OpenParent(p))
                if (p.Tag == tag) return p;
            return null;
        }
        static bool TableTag(string tag) => tag is "caption" or "table" or "tbody" or "tfoot" or "thead" or "tr" or "td" or "th";
        static bool Integration(Node p) => p.Tag switch
        {
            "foreignobject" or "desc" or "title" => Foreign.Namespace(p) == "svg",
            "mi" or "mo" or "mn" or "ms" or "mtext" => Foreign.Namespace(p) == "math",
            "annotation-xml" => Foreign.Namespace(p) == "math" &&
                p["encoding"].ToLowerInvariant() is "text/html" or "application/xhtml+xml",
            _ => false
        };
        bool InScope(string name, bool button = false)
        {
            for (var p = at; p != null; p = OpenParent(p))
            {
                if (p.Tag == name)
                    return true;
                if (Integration(p) || p.Tag is "html" or "table" or "td" or "th" or "template" or "marquee" or "object" or "applet" || button && p.Tag == "button")
                    return false;
            }
            return false;
        }
        void CloseScoped(string name, bool button = false)
        {
            if (InScope(name, button))
                Close(name);
        }
        while (i < s.Length)
        {
            if (++count > 40000)
                throw new InvalidDataException("节点过多");
            if (s[i] != '<' || i + 1 >= s.Length || !(char.IsAsciiLetter(s[i + 1]) || "/!?".Contains(s[i + 1])))
            {
                int end = s.IndexOf('<', i + 1);
                if (end < 0)
                    end = s.Length;
                Add(s[i..end]);
                i = end;
                continue;
            }
            if (document && s.AsSpan(i).StartsWith("<![CDATA[") && Foreign.Namespace(at) != "")
            {
                int end = s.IndexOf("]]>", i + 9, StringComparison.Ordinal);
                Add(s[(i + 9)..(end < 0 ? s.Length : end)], true);
                i = end < 0 ? s.Length : end + 3;
                continue;
            }
            if (s.AsSpan(i).StartsWith("<!--"))
            {
                if (s.AsSpan(i).StartsWith("<!-->"))
                {
                    Misc("#comment", "");
                    i += 5;
                    continue;
                }
                int start = i + 4, end = start;
                if (s.AsSpan(start).StartsWith("->")) { Misc("#comment", ""); i = start + 2; continue; }
                while (end < s.Length && !s.AsSpan(end).StartsWith("-->") && !s.AsSpan(end).StartsWith("--!>")) end++;
                int finish = end;
                if (end == s.Length)
                {
                    if (s.AsSpan(start).EndsWith("--!")) finish -= 3;
                    else if (s.AsSpan(start).EndsWith("--")) finish -= 2;
                    else if (s.AsSpan(start).EndsWith("-")) finish--;
                }
                Misc("#comment", s[start..finish]);
                i = end == s.Length ? end : end + (s[end+2] == '!' ? 4 : 3);
                continue;
            }
            if (s[i + 1] is '!' or '?' || s[i + 1] == '/' && i + 2 < s.Length && !char.IsAsciiLetter(s[i + 2]))
            {
                int stop = s.IndexOf('>', i + 2);
                if (stop < 0)
                    stop = s.Length;
                string value = s[(i + 2)..stop];
                if (s[i + 1] == '!' && value.StartsWith("doctype", StringComparison.OrdinalIgnoreCase))
                {
                    if (at == root && html == null && !hasDoctype)
                    {
                        hasDoctype = true;
                        var name = value[7..].Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant() ?? "";
                        standards=name=="html";
                        Misc("#doctype",name);
                    }
                }
                else if (s[i + 1] == '?' && value.Length > 0 && char.IsAsciiLetter(value[0]))
                {
                    int split = value.IndexOfAny(['?', ' ', '\t', '\n']);
                    if (stop < s.Length)
                        Misc("#pi", split < 0 ? value + " " : value[..split] + " " + value[split..].TrimStart());
                }
                else if (s[i + 1] == '!' || value != "")
                    Misc("#comment", (s[i + 1] == '?' ? "?" : "") + value);
                i = stop + 1;
                continue;
            }
            int j = i + 1;
            char quote = '\0';
            for (; j < s.Length; j++)
            {
                if (quote != 0)
                {
                    if (s[j] == quote)
                        quote = '\0';
                }
                else if (s[j] is '"' or '\'')
                    quote = s[j];
                else if (s[j] == '>')
                    break;
            }
            if (j == s.Length)
            {
                if (s.AsSpan(i).SequenceEqual("</")) Add("</");
                break;
            }
            var body = s[(i + 1)..j];
            i = j + 1;
            if (body[0] is '!' or '?')
                continue;
            var m = Attribute.Match(body);
            if (!m.Success)
                continue;
            var tag = m.Groups[1].Value.ToLowerInvariant();
            if (body[0] == '/')
            {
                if (document && at.Tag == "noframes" && tag == "noframes") { Close(tag); continue; }
                if (document && tag is "div" or "section" or "article" or "main" or "aside" or "nav" or "header" or "footer" or "blockquote" or "button" or "ul" or "ol" or "pre" && !InScope(tag)) continue;
                if (document && bodyElement?.Tag == "frameset")
                {
                    if (tag == "frameset" && !afterFrameset)
                    {
                        Close("frameset");
                        afterFrameset = at.Tag != "frameset";
                    }
                    else if (tag == "html" && afterFrameset) ended = true;
                    continue;
                }
                if (document && tag is "p" or "br" && bodyElement == null)
                    continue;
                if (document && TableTag(tag) && OpenAncestor("select") != null && OpenAncestor("table") != null)
                    Close("select");
                if (document && tag is "html" or "head" or "body")
                {
                    if (tag == "head")
                    {
                        if (bodyElement == null)
                        {
                            Ensure("head");
                            Enter(html!);
                        }
                    }
                    else
                    {
                        Ensure("body");
                        if (bodyElement != null)
                        {
                            afterBody = true;
                            ended = tag == "html";
                            Enter(bodyElement);
                        }
                    }
                    continue;
                }
                if (document && tag == "form")
                {
                    if (OpenAncestor("template") != null) CloseScoped("form");
                    else if (formPointer is { } form)
                    {
                        formPointer = null;
                        if (InScope("form"))
                        {
                            if (at == form) Close("form");
                            else
                            {
                                Node? child = at;
                                while (child != null && OpenParent(child) != form) child = OpenParent(child);
                                if (child != null && OpenParent(form) is { } next)
                                    fosterReturns[child] = next;
                            }
                        }
                    }
                    continue;
                }
                if(document && Format(tag))
                {
                    int dormantIndex=dormant.FindLastIndex(n=>n.Tag==tag);
                    if(dormantIndex>=0){dormant.RemoveAt(dormantIndex);continue;}
                }
                if (document && at == head && tag is not ("template" or "br"))
                    continue;
                if (document && Repair(tag))
                    continue;
                if (document && tag == "li")
                {
                    var branch = at;
                    while (branch != null && branch.Tag is not ("li" or "ul" or "ol"))
                        branch = branch.Parent;
                    if (branch?.Tag != "li")
                        continue;
                }
                if (document && tag is "cite" or "abbr" or "span" or "label" or "time" or "mark")
                {
                    var scope = at;
                    while (scope != null && scope.Tag != tag && !Special(scope.Tag))
                        scope = scope.Parent;
                    if (scope?.Tag != tag)
                        continue;
                }
                if (document && tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
                {
                    for (var p = at; p != null; p = OpenParent(p))
                    {
                        if (p.Tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
                        { Close(p.Tag); break; }
                        if (p.Tag is "html" or "table" or "td" or "th" or "template" or "button") break;
                    }
                    continue;
                }
                if (document && tag == "p" && !InScope("p", true))
                {
                    Ensure("p");
                    Make(at, "p");
                    continue;
                }
                if (document && tag == "br")
                {
                    Ensure("br");
                    Make(at, "br");
                    continue;
                }
                if (document && tag == "span" && at.Tag == "button")
                    continue;
                if (document && tag == "p")
                    CloseParagraph();
                else if (document && tag is "td" or "th" or "tr" or "tbody" or "thead" or "tfoot")
                {
                    bool exists = false;
                    for (var p = at; p != null && p.Tag != "table"; p = p.Parent)
                        if (p.Tag == tag)
                        {
                            exists = true;
                            break;
                        }
                    if (exists)
                        Close(tag);
                }
                else
                    Close(tag);
                continue;
            }
            if (document)
            {
                if (tag != "noframes" || !afterFrameset) afterBody = ended = false;
                if (tag == "body") framesetOk = false;
                if (tag == "frameset")
                {
                    if (!framesetOk || afterFrameset) continue;
                    if (bodyElement == null) Ensure("frameset");
                    else if (bodyElement.Tag == "body" && html != null)
                    {
                        bodyElement.Remove();
                        bodyElement = Make(html, "frameset");
                        Enter(bodyElement);
                    }
                    else if (at.Tag == "frameset")
                    {
                        var nested = Make(at, "frameset");
                        Enter(nested);
                    }
                    continue;
                }
                if (bodyElement?.Tag == "frameset" && afterFrameset)
                {
                    if (tag == "noframes" && html != null) Enter(html);
                    else continue;
                }
                if (tag is "html" or "head" or "body" or "frameset" && !(tag == "frameset" && bodyElement?.Tag == "frameset"))
                {
                    if (tag == "head" && bodyElement != null)
                        continue;
                    if (tag == "html")
                    {
                        if (html == null)
                            Enter(html = Make(root, "html"));
                    }
                    else
                        Ensure(tag);
                    var dest = tag == "html" ? html : tag == "head" ? head : bodyElement;
                    if (dest != null)
                        while ((m = m.NextMatch()).Success)
                            dest.Attr.TryAdd(m.Groups[1].Value.ToLowerInvariant(), DecodeReferences(m.Groups[2].Value + m.Groups[3].Value + m.Groups[4].Value, true));
                    continue;
                }
                Ensure(tag);
                if (bodyElement?.Tag == "frameset" && at.Tag != "noframes" && tag is not ("frameset" or "frame" or "noframes" or "html"))
                    continue;
                if(TableTag(tag))
                {
                    // Fostered content has a DOM parent before the table, but
                    // row and cell tokens use the parser's open-element stack.
                    for(Node? q=at;q!=null&&!TableTag(q.Tag);q=q.Parent)
                    {
                        if(!fosterReturns.TryGetValue(q,out var tableContext)||!TableTag(tableContext.Tag))continue;
                        fosterReturns.Remove(q);
                        Enter(tableContext);
                        break;
                    }
                    if(tag=="table" && at.Tag is "table" or "tr" or "thead" or "tbody" or "tfoot" or "colgroup")
                        Close("table");
                }
                if (TableTag(tag) && OpenAncestor("select") != null && OpenAncestor("table") == null)
                    continue;
                if (Foreign.Namespace(at) != "" && !Integration(at) && tag is "b" or "big" or "blockquote" or "body" or "br" or "center" or "code" or "dd" or "div" or "dl" or "dt" or "em" or "embed" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "head" or "hr" or "i" or "img" or "li" or "listing" or "menu" or "meta" or "nobr" or "ol" or "p" or "pre" or "ruby" or "s" or "small" or "span" or "strong" or "strike" or "sub" or "sup" or "table" or "tt" or "u" or "ul" or "var")
                {
                    var ns = Foreign.Namespace(at);
                    while (at.Parent != null && Foreign.Namespace(at) == ns && !Integration(at))
                        Enter(at.Parent);
                }
                if (tag is "table" or "tbody" or "thead" or "tfoot" or "tr" or "td" or "th" or "caption" or "colgroup" && OpenAncestor("select") != null && OpenAncestor("table") != null)
                    Close("select");
                if(tag is "input" or "textarea" && OpenAncestor("select")!=null)
                    Close("select");
                if (tag == "image" && Forms.Ancestor(at, "svg") == null)
                    tag = "img";
                if (tag == "select" && Forms.Ancestor(at, "select") != null)
                {
                    Stack<Node> formatting = [];
                    for (var p = at; p != null && p.Tag != "select"; p = p.Parent)
                        if (Format(p.Tag))
                            formatting.Push(p);
                    Close("select");
                    foreach (var n in formatting)
                    {
                        var copy = n.Clone(false);
                        at.Append(copy);
                        Enter(copy);
                    }
                    continue;
                }
            }
            if (tag == "body" || at.Tag == "head" && tag is not ("title" or "meta" or "base" or "basefont" or "bgsound" or "link" or "style" or "script" or "noscript" or "noframes" or "template"))
                Close("head");
            if (tag is "xmp" or "div" or "p" or "section" or "h1" or "h2" or "ul" or "ol" or "address" or "article" or "aside" or "blockquote" or "details" or "dl" or "fieldset" or "figure" or "figcaption" or "listing" or "plaintext" or "summary" or "footer" or "form" or "header" or "hgroup" or "hr" or "main" or "menu" or "nav" or "pre" or "table" or "h3" or "h4" or "h5" or "h6" or "li" or "dt" or "dd")
            {
                if(tag!="table"||standards||!document)CloseParagraph();
            }
            if(document&&tag=="nobr"&&InScope("nobr"))Repair("nobr");
            if(document&&tag=="a")dormant.RemoveAll(n=>n.Tag=="a");
            if (tag == "a" && Forms.Ancestor(at, "a") != null && (!document || !Repair("a")))
            {
                var reopen = new Stack<Node>();
                if (document)
                    for (var p = at; p != null && p.Tag != "a"; p = p.Parent)
                        if (Format(p.Tag))
                            reopen.Push(p);
                Close("a");
                foreach (var n in reopen)
                {
                    var copy = n.Clone(false);
                    at.Append(copy);
                    Enter(copy);
                }
            }
            if (document && tag is "rb" or "rtc" or "rp" or "rt" && InScope("ruby"))
            {
                while (at.Tag is "dd" or "dt" or "li" or "optgroup" or "option" or "p" or "rb" or "rp" or "rt" or "rtc")
                {
                    if (at.Tag == "rtc" && tag is "rp" or "rt") break;
                    Close(at.Tag);
                }
            }
            if (document && (tag is "pre" or "listing" or "li" or "dd" or "dt" or "button" or "applet" or "marquee" or "object" or "table" or "area" or "br" or "embed" or "img" or "wbr" or "hr" or "textarea" or "xmp" or "iframe" or "select" ||
                tag == "input" && !body.Contains("hidden", StringComparison.OrdinalIgnoreCase)))
                framesetOk = false;
            if (document && tag == "frame" && bodyElement?.Tag != "frameset") continue;
            if (tag == "button")
                CloseScoped("button");
            if (tag == "optgroup")
            {
                Close("option");
                Close("optgroup");
            }
            if (tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6" && at.Tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
                Close(at.Tag);
            if (tag is "li" or "dt" or "dd" or "td" or "th" or "tr" or "option")
            {
                for (var p = at; p != null; p = p.Parent)
                {
                    if (p.Tag == tag || tag is "dt" or "dd" && p.Tag is "dt" or "dd" || (tag is "td" or "th" && p.Tag is "td" or "th"))
                    {
                        Close(p.Tag);
                        break;
                    }
                    if (p.Tag is "dl" or "ol" or "ul" or "table" or "select" || tag != "tr" && p.Tag == "tr")
                        break;
                }
            }
            if (tag is "thead" or "tbody" or "tfoot")
            {
                for (Node? branch = at; branch != null && branch.Tag != "table"; branch = branch.Parent)
                    if (branch.Tag is "thead" or "tbody" or "tfoot")
                    {
                        Close(branch.Tag);
                        break;
                    }
            }
            void Implicit(string name)
            {
                if (++depth > 100)
                    throw new InvalidDataException("嵌套过深");
                var implied = new Node(name, at);
                at.Children.Add(implied);
                at = implied;
            }
            if (document)
            {
                if (tag is "tr" or "td" or "th" or "tbody" or "thead" or "tfoot" && InScope("caption"))
                    Close("caption");
                if (at.Tag == "colgroup" && tag != "col")
                    Close("colgroup");
                if (tag is "colgroup" or "col" && at.Tag != "colgroup")
                {
                    var table = Forms.Ancestor(at, "table");
                    if (table == null)
                        continue;
                    Enter(table);
                    if (tag == "col")
                        Implicit("colgroup");
                }
            }
            if (at.Tag == "table" && tag is "td" or "th" or "tr")
                Implicit("tbody");
            if (at.Tag is "tbody" or "thead" or "tfoot" && tag is "td" or "th")
                Implicit("tr");
            if (tag == "form" && (document?formPointer!=null:Forms.Ancestor(at, "form") != null))
                continue;
            if (document && tag is not ("base" or "basefont" or "bgsound" or "meta" or "link" or "address" or "article" or "aside" or "blockquote" or "details" or "div" or "dl" or "fieldset" or "figure" or "figcaption" or "listing" or "plaintext" or "summary" or "footer" or "form" or "header" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "hr" or "li" or "main" or "nav" or "ol" or "p" or "pre" or "section" or "table" or "ul" or "script" or "style"))
                Reconstruct();
            var node = new Node(tag, at);
            if(document && at.Tag is "table" or "tbody" or "thead" or "tfoot" or "tr" &&
                tag is not ("caption" or "colgroup" or "col" or "tbody" or "tfoot" or "thead" or "tr" or "td" or "th" or "style" or "script" or "template" or "form" or "input") &&
                Forms.Ancestor(at,"table") is {} insertionTable && insertionTable.Parent is {} host)
            {
                node.Parent=host;
                fosterReturns[node]=at;
                host.Children.Insert(host.Children.IndexOf(insertionTable),node);
            }
            else at.Children.Add(node);
            if(document && tag=="form" && Forms.Ancestor(at,"template")==null)formPointer=node;
            while ((m = m.NextMatch()).Success)
            {
                var g = m.Groups;
                node.Attr.TryAdd(document ? g[1].Value.ToLowerInvariant() : g[1].Value, DecodeReferences(g[2].Value + g[3].Value + g[4].Value, true));
            }
            if(document&&tag=="input"&&!node["type"].Equals("hidden",StringComparison.OrdinalIgnoreCase)&&
                at.Tag is "table" or "tr" or "tbody" or "tfoot" or "thead"&&OpenAncestor("table") is {} owner&&owner.Parent is {} tableHost)
                tableHost.Insert(node,tableHost.Children.IndexOf(owner));
            if (document && tag == "form" && at.Tag is "table" or "tbody" or "thead" or "tfoot" or "tr")
                continue;
            if (Void.Contains(tag) || tag is "frame" || body.EndsWith('/') && (tag is "svg" or "math" || Forms.Ancestor(at, "svg") != null || Forms.Ancestor(at, "math") != null))
                continue;
            if (++depth > 100)
                throw new InvalidDataException("嵌套过深");
            at = node;
            if(tag is "textarea" or "pre" or "listing" && i<s.Length)
            {
                if(s[i]=='\n')i++;
                else if(s[i]=='&')
                {
                    var leading=Regex.Match(s.AsSpan(i,Math.Min(24,s.Length-i)).ToString(),@"^&(?:NewLine;|#(?:0*10|[xX]0*[aA])(?![0-9a-fA-F]);?)");
                    if(leading.Success)i+=leading.Length;
                }
            }
            if (document && tag == "plaintext" && Foreign.Namespace(node) == "")
            {
                Add(s[i..], true);
                i = s.Length;
                continue;
            }
            if (tag == "script" && Foreign.Namespace(node) == "")
            {
                var (end, discardRest) = ScriptEnd(s, i);
                Add(s[i..end], true);
                i = discardRest ? s.Length : end;
                continue;
            }
            if (Foreign.Namespace(node) == "" && tag is "style" or "title" or "textarea" or "iframe" or "xmp" or "noframes" or "noembed")
            {
                int end = i;
                while ((end = s.IndexOf("</" + tag, end, StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    int next = end + tag.Length + 2;
                    if (next == s.Length || HtmlSpace(s[next]) || s[next] is '>' or '/')
                        break;
                    end = next;
                }
                if (end < 0)
                    end = s.Length;
                Add(s[i..end], tag is not ("title" or "textarea"));
                if(document && end<s.Length && s.IndexOf('>',end)<0)i=s.Length;
                else i = end;
            }
        }
        if (document)
        {
            html ??= Make(root, "html");
            head ??= Make(html, "head");
            bodyElement ??= Make(html, "body");
            foreach (var parent in root.Tree().Where(n => n.Children.Count > 1).ToArray())
            {
                var list = parent.Children;
                if (!list.Zip(list.Skip(1)).Any(pair => pair.First.Tag == "#" && pair.Second.Tag == "#"))
                    continue;
                var old = list.ToArray();
                list.Clear();
                for (int k = 0; k < old.Length; k++)
                {
                    if (old[k].Tag != "#")
                    {
                        list.Add(old[k]);
                        continue;
                    }
                    var text = new System.Text.StringBuilder(old[k].Data);
                    while (k + 1 < old.Length && old[k + 1].Tag == "#")
                        text.Append(old[++k].Data);
                    Make(parent, "#", text.ToString());
                }
            }
        }
        return root;
    }
}
