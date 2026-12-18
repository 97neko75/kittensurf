using System.Globalization;
using System.Text.RegularExpressions;
namespace Kit;

// Interpreter for the supported script subset. Host access is limited to the cases in Member.
public sealed partial class Script(Node root)
{
    static readonly Regex Token = new("""`(?:\\.|[^`\\])*`|\s+|//[^\n]*|/\*[\s\S]*?\*/|'(?:\\.|[^'\\])*'|"(?:\\.|[^"\\])*"|[\p{L}_$][\w$]*|0[xX][\da-fA-F_]+|0[bB][01_]+|0[oO][0-7_]+|\d[\d_]*(?:\.\d+)?(?:[eE][+-]?\d+)?|\*\*|>>>|>>|<<|\*=|/=|%=|\.\.\.|\?\.|&&|\|\||\?\?|===|!==|==|!=|<=|>=|\+\+|--|\+=|-=|=>|.""", RegexOptions.NonBacktracking);

    sealed class Scope(Scope? outer = null) : Dictionary<string, object>
    {
        public readonly Scope? Outer = outer;
        public readonly HashSet<string> Constants = [];
    }
    record Function(string[] Args, string[] Body, Scope Closure, bool Async = false);
    record Ref(Func<object> Read, Action<object> Write);
    Ref DomRef(Func<object> read, Action<object> write) => new(read, value => { write(value); LayoutDirty = true; });
    record TemplateContent(Node Source);
    record StyleTarget(Node Element);
    readonly Scope global = new();
    readonly Dictionary<(Node, string), List<Function>> handlers = [];
    int budget, depth;
    static object Get(object value) => value is Ref r ? r.Read() : value;
    static string Text(object obj) => Get(obj) switch { double d => d.ToString("G", CultureInfo.InvariantCulture), bool b => b ? "true" : "false", string s => s, Missing m => m.Name, _ => throw new InvalidDataException("需要基本值") };
    static double Num(object v) => Get(v) is double n ? n : throw new InvalidDataException("需要数值");
    static bool Truth(object v) => Get(v) switch { bool b => b, double n => n != 0 && !double.IsNaN(n), string s => s != "", Missing => false, _ => true };
    static string Limited(string s) => s.Length > 16384 ? throw new InvalidDataException("结果过长") : s;
    void Tick()
    {
        if (--budget < 0)
            throw new InvalidDataException("脚本执行次数超限");
    }
    static string[] Lex(string code)
    {
        if (code.Length > 16384)
            throw new InvalidDataException("脚本过长");
        return Token.Matches(code).Select(m => m.Value).Where(t => !char.IsWhiteSpace(t[0]) && !t.StartsWith("//") && !t.StartsWith("/*")).ToArray();
    }
    public void Run(string code)
    {
        budget = 40000;
        depth = 0;
        try
        {
            new Parser(this, Lex(code), global).Execute();
        }
        finally { Drain(); }
    }
    object Call(Function fn, object[] args, object? receiver = null)
    {
        if (++depth > 40)
            throw new InvalidDataException("调用过深");
        var scope = new Scope(fn.Closure);
        if (receiver != null)
            scope["this"] = receiver;
        int level = depth - 1;
        try
        {
            int index = 0;
            for (int i = 0; i < fn.Args.Length; i++)
            {
                var name = fn.Args[i];
                if (name == ",")
                    continue;
                if (name == "...")
                {
                    scope[fn.Args[++i]] = args.Skip(index).ToList();
                    break;
                }
                object value = index < args.Length ? args[index] : Undefined;
                index++;
                if (i + 1 < fn.Args.Length && fn.Args[i + 1] == "=")
                {
                    int start = i + 2, nesting = 0;
                    i = start;
                    for (; i < fn.Args.Length; i++)
                    {
                        string t = fn.Args[i];
                        if (nesting == 0 && t == ",")
                            break;
                        if (t is "(" or "[" or "{")
                            nesting++;
                        if (t is ")" or "]" or "}")
                            nesting--;
                    }
                    if (ReferenceEquals(value, Undefined))
                        value = new Parser(this, fn.Args[start..i], scope).Value();
                }
                scope[name] = value;
            }
            var result = new Parser(this, fn.Body, scope, fn.Async).Execute();
            return fn.Async ? Promise("resolve", [result ?? Undefined]) : result ?? "";
        }
        catch (Thrown error) when (fn.Async) { return Promise("reject", [error.Value]); }
        finally { depth = level; }
    }
    object Member(object obj, string key, object[]? args)
    {
        object Arg(int i) => args != null && args.Length > i ? args[i] : throw new InvalidDataException("参数不足");
        string Str(int i) => Text(Arg(i));
        if (obj == this)
        {
            switch (key)
            {
                case "document":
                case "window":
                case "self":
                    return this;
                case "fetch":
                    return Fetch(args ?? []);
                case "requestAnimationFrame":
                case "cancelAnimationFrame":
                case "setTimeout":
                case "clearTimeout":
                case "setInterval":
                case "clearInterval":
                    return Schedule(key, args ?? []);
                case "head":
                    return (object?)root.DocumentTree().FirstOrDefault(n => n.Tag == "head") ?? Null;
                case "getElementsByTagName":
                    return root.DocumentTree().Where(n => n.Element && n.Tag != "root" && (Str(0) == "*" || n.Tag.Equals(Str(0), StringComparison.OrdinalIgnoreCase))).Take(4096).Cast<object>().ToList();
                case "getElementsByClassName":
                    var classNames = Str(0).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    return root.DocumentTree().Where(n => classNames.Length > 0 && n["class"] != "" && classNames.All(n["class"].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains)).Take(4096).Cast<object>().ToList();
                case "readyState":
                    return ready;
                case "documentElement":
                    return (object?)root.Tree().FirstOrDefault(n => n.Tag == "html") ?? root;
                case "removeEventListener":
                case "addEventListener":
                    return Member(root, key, args);
                case "createDocumentFragment":
                    return new Node("#fragment");
                case "createTextNode":
                    return new Node("#", null, Str(0));
                case "title":
                    return Member(root.Tree().FirstOrDefault(n => n.Tag == "title") ?? throw new InvalidDataException("缺少标题"), "textContent", null);
                case "body":
                    return root.Tree().First(n => n.Tag == "body");
                case "getElementById":
                    return (object?)root.Find(Str(0)) ?? Null;
                case "querySelectorAll":
                    return Css.QueryAll(root, Str(0)).Take(4096).Cast<object>().ToList();
                case "querySelector":
                    return (object?)Css.Query(root, Str(0)) ?? Null;
                case "createElement":
                    return new Node(Str(0).ToLowerInvariant());
            }
        }
        if (obj is Instance instance)
            return InstanceMember(instance, key, args);
        if (obj is Definition def && def.Static.TryGetValue(key, out var method))
            return args == null ? method : Call(method, args, def);
        if (obj is JsDate date)
            return date.Read(key);
        if (obj is JsSymbol symbol && key == "description")
            return symbol.Description;
        if (obj is Keyed keyed)
            return KeyMethod(keyed, key, args ?? []);
        if (obj is Dictionary<string, object> props)
        {
            if (args != null && props.GetValueOrDefault(key) is Function fn)
                return Call(fn, args, props);
            return new Ref(() => props.GetValueOrDefault(key, Undefined), v => props[Limited(key)] = v);
        }
        if (obj is Dataset data)
        {
            var name = DataKey(Limited(key));
            return DomRef(() => data.Node.Attr.TryGetValue(name, out var current) ? current : Undefined, v => data.Node.Attr[name] = Limited(Text(v)));
        }
        if (obj is Response response)
            return ReadResponse(response, key);
        if (obj is Future promise)
            return Chain(promise, key, args ?? []);
        if (obj is Event e)
            return e.Member(key);
        if (obj is List<object> list)
            return ListMember(list, key, args ?? []);
        if (obj is Classes classes)
            return ClassMember(classes.Node, key, args ?? []);
        if (obj is TemplateContent template)
        {
            if (key == "cloneNode")
            {
                var fragment = new Node("#fragment");
                if (args?.Length > 0 && Truth(args[0]))
                    foreach (var item in template.Source.Clone(true).Children.ToArray())
                        fragment.Append(item);
                return fragment;
            }
            if (key is "querySelector" or "querySelectorAll")
            {
                var matches = template.Source.Children.SelectMany(child => Css.QueryAll(child, Str(0))).Take(4096).Cast<object>();
                return key == "querySelector" ? matches.FirstOrDefault() ?? Null : matches.ToList();
            }
            return Member(template.Source, key, args);
        }
        if (obj is Node n)
        {
            switch (key)
            {
                case "content" when n.Tag == "template":
                    return new TemplateContent(n);
                case "matches":
                    return Css.Test(n, Str(0));
                case "closest":
                    for (Node? p = n; p != null; p = p.Parent)
                        if (Css.Test(p, Str(0)))
                            return p;
                    return Null;
                case "contains":
                    return n.Tree().Any(x => ReferenceEquals(x, Arg(0)));
                case "cloneNode":
                    return n.Clone(args?.Length > 0 && Truth(Arg(0)));
                case "innerHTML":
                    return DomRef(() => Html.Markup(n), v => Html.Insert(n, "replace", Limited(Text(v))));
                case "outerHTML":
                    return Html.Markup(n, true);
                case "insertAdjacentHTML":
                    Html.Insert(n, Str(0).ToLowerInvariant(), Limited(Str(1)));
                    LayoutDirty = true;
                    return Undefined;
                case "insertBefore":
                    n.Insert((Node)Arg(0), Arg(1) is Missing ? n.Children.Count : n.Children.IndexOf((Node)Arg(1)));
                    LayoutDirty = true;
                    return Arg(0);
                case "prepend":
                    foreach (var part in (args ?? []).Reverse())
                        n.Insert(part as Node ?? new Node("#", null, Limited(Text(part))), 0);
                    LayoutDirty = true;
                    return Undefined;
                case "lastElementChild":
                    return (object?)n.Children.LastOrDefault(c => c.Element) ?? Null;
                case "nextElementSibling":
                case "previousElementSibling":
                    if (n.Parent == null)
                        return Null;
                    int dir = key == "nextElementSibling" ? 1 : -1;
                    var siblings = n.Parent.Children;
                    for (int i = siblings.IndexOf(n) + dir; i >= 0 && i < siblings.Count; i += dir)
                        if (siblings[i].Element)
                            return siblings[i];
                    return Null;
                case "toggleAttribute":
                    bool enabled = args!.Length == 1 ? !n.Attr.ContainsKey(Str(0)) : Truth(Arg(1));
                    if (enabled)
                        n.Attr.TryAdd(Str(0), "");
                    else
                        n.Attr.Remove(Str(0));
                    LayoutDirty = true;
                    return enabled;
                case "form":
                    return (object?)Forms.Owner(n) ?? Null;
                case "elements" when n.Tag == "form":
                    return Forms.Controls(n).Take(4096).Cast<object>().ToList();
                case "checkValidity":
                    return n.Tag == "form" ? Forms.Controls(n).All(c => Forms.Problem(c) == null) : Forms.Problem(n) == null;
                case "setCustomValidity":
                    n.CustomValidity = Limited(Str(0));
                    LayoutDirty = true;
                    return Undefined;
                case "validationMessage":
                    return Forms.Problem(n) ?? "";
                case "required":
                case "readOnly":
                case "selected":
                case "multiple":
                    return DomRef(() => n.Attr.ContainsKey(key), v => { if (Truth(v)) n.Attr[key] = ""; else n.Attr.Remove(key); });
                case "dataset":
                    return new Dataset(n);
                case "parentElement":
                    return (object?)n.Parent ?? Null;
                case "firstElementChild":
                    return (object?)n.Children.FirstOrDefault(c => c.Element) ?? Null;
                case "childElementCount":
                    return (double)n.Children.Count(c => c.Element);
                case "hasAttribute":
                    return n.Attr.ContainsKey(Str(0));
                case "querySelectorAll":
                    return Css.QueryAll(n, Str(0)).Where(c => c != n).Take(4096).Cast<object>().ToList();
                case "hidden":
                case "disabled":
                    return DomRef(() => n.Attr.ContainsKey(key), v => { if (Truth(v)) n.Attr[key] = ""; else n.Attr.Remove(key); });
                case "append":
                    foreach (var item in args ?? [])
                        n.Append(item as Node ?? new Node("#", null, Limited(Text(item))));
                    LayoutDirty = true;
                    return Undefined;
                case "classList":
                    return new Classes(n);
                case "children":
                    return n.Children.Where(c => c.Element).Cast<object>().ToList();
                case "tagName":
                    return n.Tag.ToUpperInvariant();
                case "querySelector":
                    return (object?)Css.QueryAll(n, Str(0)).FirstOrDefault(c => c != n) ?? Null;
                case "replaceChildren":
                    LayoutDirty = true;
                    foreach (var child in n.Children.ToArray())
                        child.Remove();
                    foreach (var item in args ?? [])
                        n.Append(item as Node ?? new Node("#", null, Limited(Text(item))));
                    return Undefined;
                case "textContent":
                case "innerText":
                    return DomRef(() => n.Content, v => n.Replace(Limited(Text(v))));
                case "checked":
                    return DomRef(() => n.Attr.ContainsKey("checked"), v => Forms.Check(n, Truth(v)));
                case "value":
                    return DomRef(() => Forms.Value(n), v => Forms.SetValue(n, Limited(Text(v))));
                case "id":
                case "className":
                    {
                        string attr = key == "className" ? "class" : key;
                        return DomRef(() => n[attr], v => n.Attr[attr] = Text(v));
                    }
                case "getAttribute":
                    return n[Str(0)];
                case "setAttribute":
                    LayoutDirty = true;
                    n.Attr[Str(0)] = Str(1);
                    return "";
                case "removeAttribute":
                    LayoutDirty = true;
                    n.Attr.Remove(Str(0));
                    return "";
                case "appendChild":
                    LayoutDirty = true;
                    n.Append((Node)Arg(0));
                    return Arg(0);
                case "remove":
                    LayoutDirty = true;
                    n.Remove();
                    return "";
                case "style":
                    return new StyleTarget(n);
                case "getContext" when n.Tag == "canvas" && Str(0) == "2d":
                    return n.Canvas ??= new(n);
                case "removeEventListener":
                    var listener = (Function)Arg(1);
                    if (handlers.TryGetValue((n, Str(0)), out var old))
                        old.Remove(listener);
                    once.Remove((n, Str(0), listener));
                    return Undefined;
                case "addEventListener" when Str(0) is "DOMContentLoaded" or "load" or "click" or "input" or "change" or "reset" or "toggle" or "submit" or "focus" or "blur":
                    var eventKey = (n, Str(0));
                    if (!handlers.TryGetValue(eventKey, out var listeners))
                        handlers[eventKey] = listeners = [];
                    var fn = (Function)Arg(1);
                    if (listeners.Count < 32 && !listeners.Contains(fn))
                    {
                        listeners.Add(fn);
                        if (args!.Length > 2 && args[2] is Dictionary<string, object> opts && opts.GetValueOrDefault("once") is true)
                            once.Add((n, Str(0), fn));
                    }
                    return "";
            }
        }
        if (obj is double number && args != null)
        {
            if (key == "toFixed")
                return number.ToString("F" + Math.Clamp(args.Length == 0 ? 0 : Int32(args[0]), 0, 100), CultureInfo.InvariantCulture);
            if (key == "toString")
                return Radix(number, args.Length == 0 ? 10 : Int32(args[0]));
        }
        if (obj is string strValue && args != null)
        {
            return key switch
            {
                "slice" => SliceString(strValue, args),
                "charAt" => (int)Num(Arg(0)) is var ch && ch >= 0 && ch < strValue.Length ? strValue[ch].ToString() : "",
                "repeat" => Repeat(strValue, Num(Arg(0))),
                "replace" => ReplaceFirst(strValue, Str(0), Str(1)),
                "trim" => strValue.Trim(),
                "toUpperCase" => strValue.ToUpperInvariant(),
                "toLowerCase" => strValue.ToLowerInvariant(),
                _ => StringMethod(strValue, key, args)
            };
        }
        if (obj is StyleTarget target)
        {
            var element = target.Element;
            var css = args != null ? Str(0) : Regex.Replace(key, "[A-Z]", m => "-" + m.Value.ToLowerInvariant());
            string[] Props() => CssSyntax.Split(element["style"], ';').Select(t => t.Trim()).ToArray();
            bool Same(string item) => item.Split(':', 2)[0].Trim().Equals(css, StringComparison.OrdinalIgnoreCase);
            string Read() => Props().LastOrDefault(Same)?.Split(':', 2).ElementAtOrDefault(1)?.Trim() ?? "";
            void Write(object value)
            {
                var props = Props().Where(p => !Same(p));
                if (Text(value) != "")
                    props = props.Append(css + ":" + Text(value));
                element.Attr["style"] = Limited(string.Join(';', props));
                LayoutDirty = true;
            }
            if (key == "getPropertyValue")
                return Read();
            if (key == "setProperty")
            {
                Write(Str(1));
                return Undefined;
            }
            if (key == "removeProperty")
            {
                var prev = Read();
                Write("");
                return prev;
            }
            return DomRef(Read, Write);
        }
        if (obj is Canvas2D ctx)
        {
            if (args != null)
            {
                ctx.Call(key, args);
                if (Online)
                    LayoutDirty = true;
                return "";
            }
            if (key == "globalAlpha")
                return new Ref(() => (double)ctx.Alpha, v => { var a = Num(v); if (a >= 0 && a <= 1) ctx.Alpha = (float)a; });
            if (key == "fillStyle")
                return new Ref(() => ctx.Fill, v => ctx.Fill = Text(v));
            if (key == "strokeStyle")
                return new Ref(() => ctx.Stroke, v => ctx.Stroke = Text(v));
            if (key == "lineWidth")
                return new Ref(() => (double)ctx.LineWidth, v => ctx.LineWidth = Math.Clamp((float)Num(v), 1, 128));
            if (key == "font")
                return new Ref(() => ctx.FontSize + "px", v => ctx.FontSize = Math.Clamp(Style.Length(Text(v).Split(' ')[0], 16, 16, 14), 5, 144));
        }
        if (obj is string str && key == "length")
            return (double)str.Length;
        throw new InvalidDataException("不支持的成员 " + key);
    }
    sealed class Parser(Script vm, string[] tokens, Scope scope, bool asyncBody = false)
    {
        int pos;
        internal object Value() => Get(Expr());
        string Peek => pos < tokens.Length ? tokens[pos] : "";
        string Next()
        {
            vm.Tick();
            return pos < tokens.Length ? tokens[pos++] : throw new InvalidDataException("语句意外结束");
        }
        bool Take(string t)
        {
            if (Peek != t)
                return false;
            Next();
            return true;
        }
        void Need(string t)
        {
            if (!Take(t))
                throw new InvalidDataException("需要 " + t);
        }
        string[] Group(string open, string close)
        {
            Need(open);
            int first = pos, level = 1;
            while (level > 0)
            {
                var t = Next();
                if (t == open)
                    level++;
                if (t == close)
                    level--;
            }
            return tokens[first..(pos - 1)];
        }
        object[] Args()
        {
            Need("(");
            var args = new List<object>();
            if (!Take(")"))
            {
                do
                {
                    if (Take("..."))
                    {
                        foreach (var item in vm.Sequence(Get(Expr())))
                        {
                            vm.Tick();
                            args.Add(item);
                        }
                    }
                    else
                        args.Add(Get(Expr()));
                } while (Take(","));
                Need(")");
            }
            return args.ToArray();
        }
        Ref Variable(string name)
        {
            var env = scope;
            while (!env.ContainsKey(name) && env.Outer != null)
            {
                vm.Tick();
                env = env.Outer;
            }
            return new(() => env.TryGetValue(name, out var v) ? v : throw new InvalidDataException("未知变量 " + name), v =>
            {
                if (env.Constants.Contains(name))
                    throw new InvalidDataException("常量不可修改");
                env[name] = v;
            });
        }
        Function FunctionBody() => new(Group("(", ")"), Group("{", "}"), scope);
        static int Rank(string op) => op switch
        {
            "=" or "+=" or "-=" or "*=" or "/=" or "%=" => 1,
            "?" => 2,
            "||" or "??" => 3,
            "&&" => 4,
            "|" => 5,
            "^" => 6,
            "&" => 7,
            "==" or "===" or "!=" or "!==" => 8,
            "<" or ">" or "<=" or ">=" => 9,
            "<<" or ">>" or ">>>" => 10,
            "+" or "-" => 11,
            "*" or "/" or "%" => 12,
            "**" => 13,
            _ => -1
        };
        // Skip the unselected branch without calling its functions or reading its bindings.
        void Skip(int min)
        {
            int level = 0, conditional = 0;
            while (Peek != "")
            {
                var op = Peek;
                if (level == 0)
                {
                    if (op is "," or ";" or ")" or "]" or "}")
                        break;
                    if (op == ":" && conditional == 0)
                        break;
                    if (conditional == 0 && Rank(op) >= 0 && Rank(op) < min)
                        break;
                    if (op == "?")
                        conditional++;
                    if (op == ":")
                        conditional--;
                }
                if (op is "(" or "{" or "[")
                    level++;
                if (op is ")" or "}" or "]")
                    level--;
                Next();
            }
        }
        Function Arrow(string[] parameters)
        {
            if (Peek == "{")
                return new(parameters, Group("{", "}"), scope);
            int start = pos;
            Skip(1);
            return new(parameters, ["return", .. tokens[start..pos]], scope);
        }
        string Template(string literal)
        {
            var result = new System.Text.StringBuilder();
            for (int i = 1; i < literal.Length - 1; i++)
            {
                if (literal[i] == '\\')
                {
                    i++;
                    result.Append(literal[i] switch
                    {
                        'n' => '\n',
                        't' => '\t',
                        'r' => '\r',
                        _ => literal[i]
                    });
                }
                else if (literal[i] == '$' && literal[i + 1] == '{')
                {
                    int begin = i + 2, level = 1;
                    char quote = '\0';
                    for (i = begin; i < literal.Length - 1; i++)
                    {
                        char c = literal[i];
                        if (c == '\\')
                        {
                            i++;
                            continue;
                        }
                        if (quote != 0)
                        {
                            if (quote == c)
                                quote = '\0';
                            continue;
                        }
                        if (c is (char)39 or '"')
                        {
                            quote = c;
                            continue;
                        }
                        if (c == '{')
                            level++;
                        if (c == '}' && --level == 0)
                            break;
                    }
                    if (level != 0)
                        throw new InvalidDataException("模板表达式缺少结束符");
                    var parser = new Parser(vm, Lex(literal[begin..i]), scope);
                    result.Append(Text(parser.Expr()));
                    if (parser.Peek != "")
                        throw new InvalidDataException("无效模板表达式");
                }
                else
                    result.Append(literal[i]);
                if (result.Length > 16384)
                    throw new InvalidDataException("模板过长");
            }
            return result.ToString();
        }
        object Atom()
        {
            string t = Next();
            object v;
            if (t == "async" && Peek != "=>")
            {
                if (Take("function"))
                    return FunctionBody() with
                    {
                        Async = true
                    };
                string[] parameters = Peek == "(" ? Group("(", ")") : [Next()];
                Need("=>");
                return Arrow(parameters) with
                {
                    Async = true
                };
            }
            if (t == "(")
            {
                int last = pos;
                int nest = 0;
                while (last < tokens.Length && last - pos < 256)
                {
                    if (tokens[last] == ")" && nest == 0)
                        break;
                    if (tokens[last] == "(")
                        nest++;
                    if (tokens[last] == ")")
                        nest--;
                    last++;
                }
                if (last + 1 < tokens.Length && tokens[last] == ")" && tokens[last + 1] == "=>")
                {
                    var parameters = tokens[pos..last];
                    pos = last + 2;
                    return Arrow(parameters);
                }
                v = Expr();
                Need(")");
            }
            else if (Take("=>"))
                return Arrow([t]);
            else if (t == "{")
            {
                Dictionary<string, object> fields = [];
                while (!Take("}"))
                {
                    if (Take("..."))
                    {
                        var other = Get(Expr());
                        if (other is Dictionary<string, object> src)
                            foreach (var pair in src)
                            {
                                vm.Tick();
                                fields[pair.Key] = pair.Value;
                            }
                        else if (other is not Missing)
                            throw new InvalidDataException("对象展开");
                        if (Take(","))
                            continue;
                        Need("}");
                        break;
                    }
                    var name = Next();
                    if (name[0] is (char)39 or '"')
                        name = Regex.Unescape(name[1..^1]);
                    fields[name] = Get(Take(":") ? Expr() : Variable(name));
                    if (!Take(","))
                    {
                        Need("}");
                        break;
                    }
                }
                v = fields;
            }
            else if (t is "null" or "undefined")
                v = t == "null" ? Null : Undefined;
            else if (t == "new")
            {
                var ctor = Next();
                v = ctor switch
                {
                    "Promise" => vm.Promise("new", Args()),
                    "Set" or "Map" => vm.Collection(ctor == "Set", Args()),
                    "Date" => DateValue(Args()),
                    _ => vm.Instantiate(Get(Variable(ctor)), Args())
                };
            }
            else if (t == "Symbol")
            {
                var values = Args();
                v = new JsSymbol(values.Length == 0 ? "" : Text(values[0]));
            }
            else if (t == "Date")
            {
                Need(".");
                string member = Next();
                var values = Args();
                v = member switch
                {
                    "now" => (double)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    "parse" => DateValue(values).Read("getTime"),
                    _ => throw new InvalidDataException("日期静态方法未实现")
                };
            }
            else if (t == "fetch")
                v = vm.Fetch(Args());
            else if (t == "Promise")
            {
                Need(".");
                string action = Next();
                v = vm.Promise(action, Args());
            }
            else if (t == "queueMicrotask")
            {
                var callback = (Function)Args()[0];
                vm.Enqueue(() => vm.Call(callback, []));
                v = Undefined;
            }
            else if (t == "Array")
            {
                Need(".");
                v = vm.ArrayStatic(Next(), Args());
            }
            else if (t == "JSON")
            {
                Need(".");
                string fn = Next();
                var arg = Args()[0];
                v = fn switch
                {
                    "parse" => vm.ParseJson(Text(arg)),
                    "stringify" => vm.Stringify(arg),
                    _ => throw new InvalidDataException("JSON 方法")
                };
            }
            else if (t == "Object")
            {
                Need(".");
                string fn = Next();
                v = vm.ObjectStatic(fn, Args());
            }
            else if (t == "typeof")
            {
                if (pos + 1 <= tokens.Length && char.IsLetter(Peek[0]) && (pos + 1 == tokens.Length || tokens[pos + 1] is ")" or ";" or "," or "===" or "!==") && Peek is not ("true" or "false" or "null" or "document" or "window" or "NaN" or "Infinity"))
                {
                    var env = scope;
                    while (env != null && !env.ContainsKey(Peek))
                        env = env.Outer;
                    if (env == null)
                    {
                        Next();
                        return "undefined";
                    }
                }
                var arg = Get(Expr(14));
                v = arg switch
                {
                    double => "number",
                    string => "string",
                    bool => "boolean",
                    Function or Definition => "function",
                    JsSymbol => "symbol",
                    Missing m when m == Undefined => "undefined",
                    _ => "object"
                };
            }
            else if (t == "[")
            {
                var items = new List<object>();
                if (!Take("]"))
                {
                    do
                    {
                        if (Take("..."))
                        {
                            foreach (var item in vm.Sequence(Get(Expr())))
                            {
                                vm.Tick();
                                items.Add(item);
                            }
                        }
                        else
                            items.Add(Get(Expr()));
                    } while (Take(","));
                    Need("]");
                }
                v = items;
            }
            else if (t is "requestAnimationFrame" or "cancelAnimationFrame" or "setTimeout" or "clearTimeout" or "setInterval" or "clearInterval")
                v = vm.Schedule(t, Args());
            else if (t is "Number" or "String" or "Boolean" or "isFinite" or "isNaN" or "parseInt" or "parseFloat" or "encodeURIComponent" or "decodeURIComponent")
            {
                if (Take("."))
                    t += "." + Next();
                v = Global(t, Args());
            }
            else if (t == "NaN")
                v = double.NaN;
            else if (t == "Infinity")
                v = double.PositiveInfinity;
            else if (t == "+")
                v = Numeric(Expr(14));
            else if (t == "~")
                v = (double)~Int32(Expr(14));
            else if (t == "function")
                v = FunctionBody();
            else if (t == "-")
                v = -Numeric(Expr(14));
            else if (t == "!")
                v = !Truth(Expr(14));
            else if (t[0] == (char)96)
                v = Template(t);
            else if (t[0] is '\'' or '"')
                v = Regex.Unescape(t[1..^1]);
            else if (char.IsAsciiDigit(t[0]))
                v = Literal(t);
            else if (t is "document" or "window" or "globalThis" or "self")
                v = vm;
            else if (t is "true" or "false")
                v = t == "true";
            else if (t == "Math")
            {
                Need(".");
                string fn = Next();
                if (fn == "PI")
                    v = Math.PI;
                else
                {
                    var a = Args();
                    v = fn switch
                    {
                        "trunc" => Math.Truncate(Numeric(a[0])),
                        "sign" => double.IsNaN(Numeric(a[0])) ? double.NaN : Math.Sign(Numeric(a[0])),
                        "hypot" => a.Aggregate(0d, (r, v) => double.Hypot(r, Numeric(v))),
                        "log2" => Math.Log2(Numeric(a[0])),
                        "log10" => Math.Log10(Numeric(a[0])),
                        "log" => Math.Log(Numeric(a[0])),
                        "exp" => Math.Exp(Numeric(a[0])),
                        "cbrt" => Math.Cbrt(Numeric(a[0])),
                        "tan" => Math.Tan(Numeric(a[0])),
                        "atan2" => Math.Atan2(Numeric(a[0]), Numeric(a[1])),
                        "min" => a.Min(Num),
                        "max" => a.Max(Num),
                        "sqrt" => Math.Sqrt(Num(a[0])),
                        "ceil" => Math.Ceiling(Num(a[0])),
                        "pow" => Math.Pow(Num(a[0]), Num(a[1])),
                        "sin" => Math.Sin(Num(a[0])),
                        "cos" => Math.Cos(Num(a[0])),
                        "round" => Math.Floor(Num(a[0]) + .5),
                        "floor" => Math.Floor(Num(a[0])),
                        "abs" => Math.Abs(Num(a[0])),
                        _ => throw new InvalidDataException("Math")
                    };
                }
            }
            else
                v = Variable(t);
            while (true)
            {
                if (Take("?."))
                {
                    if (Get(v) is Missing)
                    {
                        if (Peek is not ("[" or "("))
                            Next();
                        while (true)
                        {
                            if (Peek == "[")
                                Group("[", "]");
                            else if (Peek == "(")
                                Group("(", ")");
                            else if (Take(".") || Take("?."))
                            {
                                if (Peek is not ("[" or "("))
                                    Next();
                            }
                            else
                                break;
                        }
                        return Undefined;
                    }
                    if (Peek is not ("[" or "("))
                    {
                        v = vm.Member(Get(v), Next(), Peek == "(" ? Args() : null);
                        continue;
                    }
                }
                if (Take("["))
                {
                    var obj = Get(v);
                    var key = Get(Expr());
                    Need("]");
                    if (obj is Dictionary<string, object> or Dataset)
                    {
                        v = vm.Member(obj, Text(key), null);
                        continue;
                    }
                    int index = (int)Num(key);
                    if (obj is List<object> array && index >= 0 && index < array.Count)
                        v = new Ref(() => array[index], value => array[index] = value);
                    else if (obj is string str && index >= 0 && index < str.Length)
                        v = str[index].ToString();
                    else
                        v = Undefined;
                }
                else if (Take("."))
                {
                    string key = Next();
                    v = vm.Member(Get(v), key, Peek == "(" ? Args() : null);
                }
                else if (Peek == "(")
                {
                    var fn = Get(v);
                    var values = Args();
                    if (fn is Resolver resolver)
                    {
                        resolver.Set(values.FirstOrDefault() ?? Undefined);
                        v = Undefined;
                    }
                    else
                        v = vm.Call((Function)fn, values);
                }
                else
                    break;
            }
            if (Peek is "++" or "--")
            {
                var before = Num(v);
                ((Ref)v).Write(before + (Next() == "++" ? 1 : -1));
                return before;
            }
            return v;
        }
        object Expr(int min = 0)
        {
            if (++vm.depth > 48)
                throw new InvalidDataException("表达式过深");
            object left = Atom();
            while (true)
            {
                int rank = Rank(Peek);
                if (rank < min)
                    break;
                var op = Next();
                var a = op == "=" ? "" : Get(left);
                if (op == "?")
                {
                    if (Truth(a))
                    {
                        left = Get(Expr(1));
                        Need(":");
                        Skip(1);
                    }
                    else
                    {
                        Skip(1);
                        Need(":");
                        left = Get(Expr(1));
                    }
                    continue;
                }
                if (op is "&&" or "||" or "??")
                {
                    bool useRight = op == "&&" ? Truth(a) : op == "||" ? !Truth(a) : a is Missing;
                    if (useRight)
                        left = Get(Expr(rank + 1));
                    else
                    {
                        Skip(rank + 1);
                        left = a;
                    }
                    continue;
                }
                var b = Get(Expr(rank == 1 || op == "**" ? rank : rank + 1));
                object value = op switch
                {
                    "=" => b,
                    "==" or "===" => Equal(a, b, op == "=="),
                    "!=" or "!==" => !Equal(a, b, op == "!="),
                    "<" or ">" or "<=" or ">=" when a is string sa && b is string sb => op switch { "<" => string.CompareOrdinal(sa, sb) < 0, ">" => string.CompareOrdinal(sa, sb) > 0, "<=" => string.CompareOrdinal(sa, sb) <= 0, _ => string.CompareOrdinal(sa, sb) >= 0 },
                    "<" => Numeric(a) < Numeric(b),
                    ">" => Numeric(a) > Numeric(b),
                    "<=" => Numeric(a) <= Numeric(b),
                    ">=" => Numeric(a) >= Numeric(b),
                    "+" or "+=" when a is string || b is string => Limited(Text(a) + Text(b)),
                    "+" or "+=" => Numeric(a) + Numeric(b),
                    "-" or "-=" => Numeric(a) - Numeric(b),
                    "*" or "*=" => Numeric(a) * Numeric(b),
                    "/" or "/=" => Numeric(a) / Numeric(b),
                    "**" => Math.Pow(Numeric(a), Numeric(b)),
                    "&" => (double)(Int32(a) & Int32(b)),
                    "|" => (double)(Int32(a) | Int32(b)),
                    "^" => (double)(Int32(a) ^ Int32(b)),
                    "<<" => (double)(Int32(a) << Int32(b)),
                    ">>" => (double)(Int32(a) >> Int32(b)),
                    ">>>" => (double)((uint)Int32(a) >> Int32(b)),
                    _ => Numeric(a) % Numeric(b)
                };
                if (rank == 1)
                    ((Ref)left).Write(value);
                left = value;
            }
            vm.depth--;
            return left;
        }
        object? Block(string[] body)
        {
            if (++vm.depth > 40)
                throw new InvalidDataException("语句嵌套过深");
            vm.Tick();
            var result = new Parser(vm, body, new Scope(scope)).Execute();
            vm.depth--;
            return result;
        }
        Future Suspend(string? binding = null, bool constant = false, bool returning = false)
        {
            var source = vm.Promise("resolve", [Get(Expr())]);
            if (Peek != "")
                Need(";");
            var result = new Future();
            vm.Await(source, () =>
            {
                if (source.Rejected || returning)
                {
                    vm.Settle(result, source.Value, source.Rejected);
                    return;
                }
                if (binding != null)
                {
                    scope[binding] = source.Value;
                    if (constant)
                        scope.Constants.Add(binding);
                }
                int level = vm.depth;
                try
                {
                    vm.Settle(result, Execute() ?? Undefined);
                }
                catch (Thrown ex) { vm.Settle(result, ex.Value, true); }
                finally { vm.depth = level; }
            });
            return result;
        }
        public object? Execute()
        {
            while (Peek != "")
            {
                if (Take(";"))
                    continue;
                if (Take("class"))
                {
                    var name = Next();
                    var definition = new Definition();
                    Need("{");
                    while (!Take("}"))
                    {
                        if (Take(";"))
                            continue;
                        bool isStatic = Take("static");
                        var method = Next();
                        (isStatic ? definition.Static : definition.Methods)[method] = FunctionBody();
                    }
                    if (scope.Constants.Contains(name))
                        throw new InvalidDataException("重复声明");
                    scope[name] = definition;
                    continue;
                }
                if (Take("try"))
                {
                    var body = Group("{", "}");
                    bool catches = Take("catch");
                    string? name = catches && Peek == "(" ? Group("(", ")").Single() : null;
                    string[] handler = catches ? Group("{", "}") : [];
                    string[]? cleanup = Take("finally") ? Group("{", "}") : null;
                    if (!catches && cleanup == null)
                        throw new InvalidDataException("缺少 catch 或 finally");
                    object? outcome = null, final = null;
                    int level = vm.depth;
                    try
                    {
                        outcome = Block(body);
                    }
                    catch (Thrown thrown) when (catches)
                    {
                        vm.depth = level;
                        var env = new Scope(scope);
                        if (name != null)
                            env[name] = thrown.Value;
                        outcome = new Parser(vm, handler, env).Block(handler);
                    }
                    finally { vm.depth = level; if (cleanup != null) final = Block(cleanup); }
                    if ((final ?? outcome) is object returnedValue)
                        return returnedValue;
                    continue;
                }
                if (Take("throw"))
                    throw new Thrown(Get(Expr()));
                if (asyncBody && Take("await"))
                    return Suspend();
                if (Take("return"))
                {
                    if (asyncBody && Take("await"))
                        return Suspend(returning: true);
                    return Peek is "" or ";" ? Undefined : Get(Expr());
                }
                bool isAsync = Peek == "async" && pos + 1 < tokens.Length && tokens[pos + 1] == "function";
                if (isAsync)
                    Next();
                if (Take("function"))
                {
                    var name = Next();
                    scope[name] = FunctionBody() with
                    {
                        Async = isAsync
                    };
                    continue;
                }
                if (Take("if"))
                {
                    Need("(");
                    bool test = Truth(Expr());
                    Need(")");
                    var yes = Group("{", "}");
                    string[] no = Take("else") ? Group("{", "}") : [];
                    if (Block(test ? yes : no) is { } value)
                        return value;
                    continue;
                }
                if (Take("while"))
                {
                    var condition = Group("(", ")");
                    var loop = Group("{", "}");
                    while (Truth(new Parser(vm, condition, scope).Expr()))
                        if (Block(loop) is { } returned)
                            return returned;
                    continue;
                }
                if (Take("for"))
                {
                    var head = Group("(", ")");
                    var body = Group("{", "}");
                    if (head.Length >= 4 && head[2] == "of" && head[0] is "let" or "const" or "var")
                    {
                        var values = vm.Sequence(Get(new Parser(vm, head[3..], scope).Expr()));
                        foreach (var item in values.ToArray())
                        {
                            var iteration = new Scope(scope) { [head[1]] = item };
                            if (head[0] == "const")
                                iteration.Constants.Add(head[1]);
                            if (new Parser(vm, body, iteration).Block(body) is { } early)
                                return early;
                        }
                        continue;
                    }
                    int a = Array.IndexOf(head, ";"), b = Array.LastIndexOf(head, ";");
                    if (a < 0 || b <= a)
                        throw new InvalidDataException("for 语法错误");
                    new Parser(vm, head[..a], scope).Execute();
                    var cond = head[(a + 1)..b];
                    var inc = head[(b + 1)..];
                    while (Truth(new Parser(vm, cond, scope).Expr()))
                    {
                        if (Block(body) is { } result)
                            return result;
                        Block(inc);
                    }
                    continue;
                }
                if (Peek is "const" or "var" or "let")
                {
                    bool constant = Next() == "const";
                    do
                    {
                        if (Peek is "{" or "[")
                        {
                            bool map = Peek == "{";
                            var keys = map ? Group("{", "}") : Group("[", "]");
                            Need("=");
                            var source = Get(Expr());
                            int index = 0;
                            for (int i = 0; i < keys.Length; i++)
                            {
                                if (keys[i] == ",")
                                {
                                    index++;
                                    continue;
                                }
                                string prop = keys[i], binding = prop;
                                if (map && i + 2 < keys.Length && keys[i + 1] == ":")
                                {
                                    i += 2;
                                    binding = keys[i];
                                }
                                if (scope.Constants.Contains(binding))
                                    throw new InvalidDataException("重复声明");
                                scope[binding] = map ? Get(vm.Member(source, prop, null)) : ((List<object>)source).ElementAtOrDefault(index) ?? Undefined;
                                if (constant)
                                    scope.Constants.Add(binding);
                            }
                            continue;
                        }
                        var key = Next();
                        bool init = Take("=");
                        if (!init && constant)
                            throw new InvalidDataException("常量未初始化");
                        if (scope.Constants.Contains(key))
                            throw new InvalidDataException("重复声明");
                        if (init && asyncBody && Take("await"))
                            return Suspend(key, constant);
                        scope[key] = init ? Get(Expr()) : Undefined;
                        if (constant)
                            scope.Constants.Add(key);
                    } while (Take(","));
                }
                else
                    _ = Get(Expr());
                if (Peek != "")
                    Need(";");
            }
            return null;
        }
    }
}
