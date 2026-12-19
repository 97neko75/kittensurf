using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
namespace Kit;

public partial class Css
{
    internal static bool ValidPropertyName(string key)=>Regex.IsMatch(key,@"^(?:--|-?)[a-zA-Z_\u0080-\uffff][\w-]*$",RegexOptions.NonBacktracking);
    public static bool IsValidSelector(string selector)=>LibCss.Compile(selector).Length!=0;
    public static bool Test(Node element,string selector)=>element.Element && LibCss.Compile(selector).Any(p=>p.Pseudo==null&&Matches(element,p,element));
    public static IEnumerable<Node> QueryAll(Node root,string selector)
    {
        var options=LibCss.Compile(selector).Where(p=>p.Pseudo==null).ToArray();
        if(options.Length==0)return [];
        var scope=root.Tag=="root"?root.Children.FirstOrDefault(c=>c.Tag=="html"):root;
        return root.DocumentTree().Where(n=>n.Element&&n.Tag!="root"&&options.Any(p=>Matches(n,p,scope)));
    }
    public static Node? Query(Node root,string selector)=>QueryAll(root,selector).FirstOrDefault();
    public static string? ParseCoreSelector(string selector)
    {
        var parts=LibCss.Compile(selector);
        return parts.Length==1 && !selector.Contains('*') && parts[0].Pseudo==null &&
            parts[0].Steps.All(s=>s.Relation<=2&&s.Tests.All(t=>t.Kind<=2))?selector:null;
    }
    public static IEnumerable<Node> QueryCoreAll(Node root,string selector)=>ParseCoreSelector(selector)==null?[]:QueryAll(root,selector);

    static bool Matches(Node element,LibCss.Selector compiled,Node? scope=null)
    {
        int remaining=32768;
        return Visit(element,0);
        bool Visit(Node? n,int level)
        {
            if(n==null||!n.Element||--remaining<0)return false;
            var step=compiled.Steps[level];
            foreach(var t in step.Tests)
                if(Accept(n,t,scope)==t.Negate)return false;
            if(level+1==compiled.Steps.Count)return true;
            if(step.Relation==2)return Visit(n.Parent,level+1);
            if(step.Relation==1)
            {
                for(var p=n.Parent;p!=null&&remaining>0;p=p.Parent)
                    if(Visit(p,level+1))return true;
            }
            else if(n.Parent?.Children is {} list)
            {
                for(int i=list.IndexOf(n)-1;i>=0&&remaining>0;i--)
                    if(list[i].Element){
                        if(Visit(list[i],level+1))return true;
                        if(step.Relation==3)break;
                    }
            }
            return false;
        }
    }
    static bool Accept(Node n,LibCss.Test t,Node? scope)
    {
        var key=t.Name;
        switch(t.Kind)
        {
            case 0:return key=="*"|| (Foreign.Namespace(n)=="" ? n.Tag.Equals(key,StringComparison.OrdinalIgnoreCase) : Foreign.Name(n)==key);
            case 1:return n["class"].Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Contains(key);
            case 2:return n["id"]==key;
            case 3:return Pseudo(n,t,scope);
        }
        if(t.Flag=="any")
            return n.Attr.Keys.Any(k=>k.Split(':').Last().Equals(key,StringComparison.OrdinalIgnoreCase)
                &&Accept(n,t with{Name=k,Flag=""},scope));
        if(!n.Attr.TryGetValue(key,out var actual))return false;
        if(!key.Contains(':') && Foreign.Namespace(n)!="" && Foreign.Attribute(n,key.ToLowerInvariant())!=key)return false;
        var cmp=(t.Flag=="i"||t.Flag==""&&HtmlInsensitive.Contains(key))?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
        var v=t.Value;
        return t.Kind switch{
            5=>true,6=>actual.Equals(v,cmp),7=>actual.Equals(v,cmp)||actual.StartsWith(v+"-",cmp),
            8=>v.Length>0&&actual.Split((char[]?)null).Any(s=>s.Equals(v,cmp)),
            9=>v.Length>0&&actual.StartsWith(v,cmp),10=>v.Length>0&&actual.EndsWith(v,cmp),
            11=>v.Length>0&&actual.Contains(v,cmp),_=>false};
    }
    static bool Pseudo(Node n,LibCss.Test t,Node? scope)
    {
        var name=":"+t.Name.ToLowerInvariant();
        var arg=t.Value;
        bool Selected(Node child)=>t.Filter==null||t.Filter.Any(p=>Matches(child,p,scope));
        bool Series(string _,int index){
            long delta=(long)index-t.B;
            return t.A==0?delta==0:delta%t.A==0&&delta/t.A>=0;
        }
        switch(name)
        {
            case ":scope":return n==scope;
            case ":not":return !Selected(n);
            case ":is":case ":where":return Selected(n);
            case ":has":
                return (n.Parent??n).Tree().Any(c=>c.Element&&t.Filter!.Any(p=>Matches(c,p,n)));
            case ":dir":
                string direction="ltr";
                for(Node? p=n;p!=null;p=p.Parent)
                {
                    var dir=p["dir"].ToLowerInvariant();
                    if(dir is "ltr" or "rtl"){direction=dir;break;}
                    if(dir=="auto")
                    {
                        foreach(var rune in p.Content.EnumerateRunes())
                        {
                            int code=rune.Value;
                            if(code is >=0x590 and <=0x8ff){direction="rtl";break;}
                            if(System.Text.Rune.IsLetter(rune))break;
                        }
                        break;
                    }
                }
                return arg.Trim().Equals(direction,StringComparison.OrdinalIgnoreCase);
            case ":read-only":
            case ":read-write":
                bool editable=false;
                for(Node? p=n;p!=null;p=p.Parent)
                {
                    if(p.Attr.TryGetValue("contenteditable",out var val)){editable=val.ToLowerInvariant() is "" or "true" or "plaintext-only";break;}
                }
                if(n.Tag is "input" or "textarea")
                    editable=!Forms.Disabled(n)&&!n.Attr.ContainsKey("readonly")&&(n.Tag=="textarea"||Forms.Kind(n) is "text" or "search" or "url" or "tel" or "email" or "password" or "number");
                return editable==(name==":read-write");
            case ":default":
                return n.Tag switch{
                    "option"=>n.Attr.ContainsKey("selected"),
                    "input" when Forms.Kind(n) is "checkbox" or "radio"=>n.Attr.ContainsKey("checked"),
                    "button" or "input" when Forms.Kind(n)=="submit"=>Forms.Owner(n) is {} form && form.Tree().FirstOrDefault(x=>x.Tag is "button" or "input" && Forms.Kind(x)=="submit")==n,
                    _=>false
                };
            case ":indeterminate":
                return n.Tag=="progress"&&!n.Attr.ContainsKey("value");
            case ":defined":
                return !n.Tag.Contains('-');
            case ":lang":
                for (Node? p = n; p != null; p = p.Parent)
                    if (p.Attr.TryGetValue("xml:lang", out var lang) || p.Attr.TryGetValue("lang", out lang))
                        return arg.Split(',').Any(r=>LanguageMatches(lang,r.Trim().Trim((char)39,(char)34)));
                return false;
            case ":open":
                return n.Tag is "details" or "dialog" && n.Attr.ContainsKey("open");
            case ":target-within":
                return n.Tree().Any(c => c.Target);
            case ":in-range":
            case ":out-of-range":
                if (n.Tag != "input" || Forms.Kind(n) is not ("number" or "range") || Forms.Disabled(n)) return false;
                static bool Number(string raw, out double v) =>
                    double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
                bool lower = Number(n["min"], out var min), upper = Number(n["max"], out var max);
                if (!lower && !upper) return false;
                bool outside = Number(Forms.Value(n), out var numericValue) && (lower && numericValue < min || upper && numericValue > max);
                return outside == (name == ":out-of-range");
            case ":target":
                return n.Target;
            case ":hover":
                return n.Hovered;
            case ":focus-visible":
            case ":focus":
                return n.Focused;
            case ":focus-within":
                return n.Tree().Any(c => c.Focused);
            case ":root":
                return n.Tag == "html";
            case ":empty":
                return n.Children.All(x => !x.Element && (x.Tag != "#" || x.Data == ""));
            case ":checked":
                return n.Tag == "option" ? Forms.Ancestor(n, "select") is { } select
                    ? Forms.Selected(select).Contains(n) : n.Attr.ContainsKey("selected")
                    : n.Tag == "input" && Forms.Kind(n) is "checkbox" or "radio" && n.Attr.ContainsKey("checked");
            case ":disabled":
            case ":enabled":
                return n.Tag is "input" or "select" or "button" or "textarea" or "option" or "fieldset" or "optgroup" && Forms.Disabled(n) == (name == ":disabled");
            case ":required":
            case ":optional":
                return Forms.Field(n) && n.Attr.ContainsKey("required") == (name == ":required");
            case ":placeholder-shown":
                return n.Tag is "input" or "textarea" && n["placeholder"] != "" && Forms.Value(n) == "";
            case ":visited":
                return false;
            case ":link":
            case ":any-link":
                return n.Tag is "a" or "area" && n.Attr.ContainsKey("href");
            case ":valid":
            case ":invalid":
                if (n.Tag == "form") return Forms.Controls(n).All(c => Forms.Problem(c) == null) == (name == ":valid");
                return Forms.Field(n) && !Forms.Disabled(n) && (Forms.Problem(n) == null) == (name == ":valid");
        }
        if (n.Parent == null || !Selected(n))
            return false;
        bool typed = name.EndsWith("-of-type");
        var siblings = n.Parent.Children;
        int before = 0, after = 0;
        bool reached = false;
        foreach (var sibling in siblings)
        {
            if (sibling == n)
            {
                reached = true;
                continue;
            }
            if (!sibling.Element || !Selected(sibling) || typed && sibling.Tag != n.Tag)
                continue;
            if (reached)
                after++;
            else
                before++;
        }
        return name switch
        {
            ":first-child" or ":first-of-type" => before == 0,
            ":last-child" or ":last-of-type" => after == 0,
            ":only-child" or ":only-of-type" => before + after == 0,
            ":nth-child" or ":nth-of-type" => Series(arg, before + 1),
            ":nth-last-child" or ":nth-last-of-type" => Series(arg, after + 1),
            _ => false
        };
    }
    static bool LanguageMatches(string language, string range)
    {
        if (language.Length == 0 || range.Length == 0) return language == range;
        string[] tag = language.Split('-'), filter = range.Split('-');
        if (filter[0] != "*" && !tag[0].Equals(filter[0], StringComparison.OrdinalIgnoreCase)) return false;
        int j = 1;
        for (int i = 1; i < filter.Length; i++)
        {
            if (filter[i] == "*") continue;
            while (j < tag.Length && !tag[j].Equals(filter[i], StringComparison.OrdinalIgnoreCase))
                if (tag[j++].Length == 1) return false;
            if (j++ >= tag.Length) return false;
        }
        return true;
    }

}
