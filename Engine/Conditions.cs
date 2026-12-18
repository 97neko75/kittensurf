namespace Kit;

public partial class Css
{
    static bool Supports(string expression, int depth = 0)
    {
        if (depth > 12 || expression.Length > 2048)
            return false;
        var text = expression.Trim().ToLowerInvariant();
        var terms = CssSyntax.Split(text, ' ').ToArray();
        if (terms.Length == 2 && terms[0] == "not")
            return !Supports(terms[1], depth + 1);
        if (terms.Length > 2 && terms.Length % 2 == 1)
        {
            var op = terms[1];
            if (terms.Where((_, i) => i % 2 == 1).Any(t => t != op))
                return false;
            var children = terms.Where((_, i) => i % 2 == 0);
            return op == "and" ? children.All(t => Supports(t, depth + 1)) : op == "or" && children.Any(t => Supports(t, depth + 1));
        }
        if (!text.StartsWith('(') || !text.EndsWith(')'))
            return false;
        text = text[1..^1].Trim();
        if (text.StartsWith('(') || text.StartsWith("not "))
            return Supports(text, depth + 1);
        int colon = text.IndexOf(':');
        if (colon <= 0)
            return false;
        var value = text[(colon + 1)..].Trim();
        if (value == "")
            return false;
        return text[..colon].Trim() switch
        {
            "display" => value is "flex" or "grid" or "inline-grid" or "inline-flex" or "block" or "inline" or "none" or "inline-block",
            "position" => value is "fixed" or "relative" or "absolute" or "static",
            "object-fit" => value == "cover",
            "flex-direction" => value is "column" or "row",
            "width" or "height" or "gap" or "padding" or "margin" => value == "auto" || Style.Signed(value, 100, 16, -1) >= 0,
            "aspect-ratio" => value.Split('/').All(x => Style.Signed(x.Trim(), 1, 16, 0) > 0),
            var name when name.StartsWith("--") => true,
            _ => false
        };
    }
    int expansions;
    void Nested(string parents, (string name, string body)[] children, MediaQuery? condition, int depth, Layer layer)
    {
        if (depth > 8 || parents.Length > 2048)
            return;
        foreach (var (name, body) in children)
        {
            if (++expansions > 4096 || name.Length > 2048)
                return;
            if (name.StartsWith('@'))
            {
                if (name.StartsWith("@media") || name.StartsWith("@supports"))
                    ParseRules(name + "{" + parents + "{" + body + "}}", condition, depth, layer);
                continue;
            }
            List<string> selectors = [];
            foreach (var p in CssSyntax.Split(parents, ',').Take(32))
                foreach (var part in CssSyntax.Split(name, ',').Take(32))
                {
                    if (selectors.Count >= 64)
                        break;
                    var child = part.Trim();
                    if (child.Count(c => c == '&') > 4)
                        continue;
                    string combined = child.Contains('&') ? child.Replace("&", p.Trim()) : p.Trim() + " " + child;
                    if (combined.Length <= 256)
                        selectors.Add(combined);
                }
            if (selectors.Count > 0)
                ParseRules(string.Join(",", selectors) + "{" + body + "}", condition, depth, layer);
        }
    }
}
