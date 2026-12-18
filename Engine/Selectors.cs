using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;
namespace Kit;

public partial class Css
{
    public static bool Test(Node element, string selector)
    {
        if (!IsValidSelector(selector) || element.Tag == "#")
            return false;
        foreach (var option in CssSyntax.Split(selector, ','))
        {
            var parts = Parts(option);
            if (parts.Length is > 0 and <= 16 && Matches(element, parts))
                return true;
        }
        return false;
    }
    static (string formula, string? filter) NthParts(string argument)
    {
        var separator = Regex.Match(argument, @"[\t\n\r\f ]+of[\t\n\r\f ]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        return separator.Success ? (argument[..separator.Index], argument[(separator.Index + separator.Length)..]) : (argument, null);
    }
    static int Specificity(string[] parts)
    {
        int rank = 0;
        foreach (var part in parts)
            foreach (string rawToken in Tokens(part.StartsWith("*|", StringComparison.Ordinal) ? part[2..] : part))
            {
                string token = rawToken.StartsWith(':') ? rawToken.ToLowerInvariant() : rawToken;
                if (token.StartsWith(":nth-child(") || token.StartsWith(":nth-last-child("))
                {
                    var (_, filter) = NthParts(token[(token.IndexOf('(') + 1)..^1]);
                    rank += 100;
                    if (filter != null)
                        rank += CssSyntax.Split(filter, ',').Select(p => Specificity(Parts(p))).DefaultIfEmpty().Max();
                    continue;
                }
                if (token.StartsWith(":where("))
                    continue;
                if (token.StartsWith(":is(") || token.StartsWith(":not(") || token.StartsWith(":has("))
                {
                    rank += CssSyntax.Split(token[(token.IndexOf('(') + 1)..^1], ',').Where(IsValidSelector)
                        .Select(p => Specificity(Parts(p))).DefaultIfEmpty().Max();
                    continue;
                }
                rank += token[0] switch
                {
                    '#' => 10000,
                    '.' or ':' or '[' => 100,
                    '*' => 0,
                    _ => 1
                };
            }
        return rank;
    }
    static bool Series(string expression, int index)
    {
        var exp = string.Concat(expression.Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();
        if (exp == "even")
            return index % 2 == 0;
        if (exp == "odd")
            return index % 2 != 0;
        int i = exp.IndexOf('n');
        if (i < 0)
            return int.TryParse(exp, out int one) && one == index;
        int step = 1, offset = 0;
        if (exp[..i] == "-")
            step = -1;
        else if (exp[..i] is not ("" or "+") && !int.TryParse(exp[..i], out step))
            return false;
        if (i + 1 < exp.Length && !int.TryParse(exp[(i + 1)..], out offset))
            return false;
        long delta = (long)index - offset;
        return step == 0 ? delta == 0 : delta % step == 0 && delta / step >= 0;
    }
    static bool Pseudo(Node n, string token, Node? scope = null)
    {
        int start = token.IndexOf('(');
        string name = (start < 0 ? token : token[..start]).ToLowerInvariant();
        string arg = start < 0 ? "" : token[(start + 1)..^1];
        switch (name)
        {
            case ":scope":
                return n == (scope ?? n);
            case ":is":
            case ":where":
            case ":not":
                bool matched = CssSyntax.Split(arg, ',').Any(p =>
                {
                    if (!IsValidSelector(p)) return false;
                    var parts = Parts(p);
                    return parts.Length > 0 && Matches(n, parts, scope);
                });
                return name == ":not" ? !matched : matched;
            case ":has":
                foreach (var part in CssSyntax.Split(arg, ','))
                {
                    string relative = part.Trim();
                    if (relative.Length == 0)
                        continue;
                    var parts = Parts(":scope " + relative);
                    if (parts.Length > 32)
                        continue;
                    IEnumerable<Node> candidates;
                    if (relative[0] is '+' or '~')
                    {
                        if (n.Parent == null)
                            continue;
                        var followingNodes = n.Parent.Children;
                        var following = followingNodes.Skip(followingNodes.IndexOf(n) + 1).Where(x => x.Element);
                        if (relative[0] == '+' && !parts.Contains("~") && parts.Count(x => x == "+") == 1)
                            following = following.Take(1);
                        candidates = following.SelectMany(x => x.Tree());
                    }
                    else
                        candidates = n.Children.SelectMany(x => x.Tree());
                    if (candidates.Where(x => x.Element).Any(x => Matches(x, parts, n)))
                        return true;
                }
                return false;
            case ":nth-child":
            case ":nth-last-child":
                var (formula, filter) = NthParts(arg);
                if (filter != null && n.Parent != null)
                {
                    var siblingsFiltered = n.Parent.Children.Where(c => c.Element && CssSyntax.Split(filter, ',').Any(p => { var parts = Parts(p); return parts.Length > 0 && Matches(c, parts, scope); })).ToList();
                    int index = siblingsFiltered.IndexOf(n);
                    return index >= 0 && Series(formula, name == ":nth-child" ? index + 1 : siblingsFiltered.Count - index);
                }
                break;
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
                    if (p.Attr.TryGetValue("lang", out var lang))
                        return CssSyntax.Split(arg, ',').Select(t => t.Trim().Trim((char)39, '"')).Any(v => lang.Equals(v, StringComparison.OrdinalIgnoreCase) || lang.StartsWith(v + "-", StringComparison.OrdinalIgnoreCase));
                return false;
            case ":target":
                return n.Target;
            case ":hover":
                return n.Hovered;
            case ":focus":
                return n.Focused;
            case ":focus-within":
                return n.Tree().Any(c => c.Focused);
            case ":root":
                return n.Tag == "html";
            case ":empty":
                return n.Children.All(x => !x.Element && (x.Tag != "#" || x.Data == ""));
            case ":checked":
                return n.Attr.ContainsKey("checked") || n.Attr.ContainsKey("selected");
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
                return Forms.Field(n) && !Forms.Disabled(n) && (Forms.Problem(n) == null) == (name == ":valid");
        }
        if (n.Parent == null)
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
            if (!sibling.Element || typed && sibling.Tag != n.Tag)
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

    // Each comma branch is a disjunction. Nesting adds a conjunction.
    sealed record MediaQuery(MediaQuery? Parent, Func<float, float, bool>[] Branches)
    {
        public bool Accept(float w, float h) => (Parent?.Accept(w, h) ?? true) && Branches.Any(f => f(w, h));
    }
}
