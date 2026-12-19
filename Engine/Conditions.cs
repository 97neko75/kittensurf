namespace Kit;

public partial class Css
{
    internal static bool Supports(string expression, int depth = 0)
    {
        if (depth > 12 || expression.Length > 2048)
            return false;
        var text = expression.Trim().ToLowerInvariant();
        if (text.StartsWith("selector(") && text.EndsWith(')')) return IsValidSelector(text[9..^1]);
        var terms = ComputedValues.Split(text, ' ').ToArray();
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
            "display" => value is "flex" or "grid" or "inline-grid" or "inline-flex" or "block" or "inline" or "none" or "inline-block" or "contents",
            "position" => value is "fixed" or "relative" or "absolute" or "static",
            "object-fit" => value == "cover",
            "flex-direction" => value is "column" or "row" or "column-reverse" or "row-reverse",
            "flex-wrap" => value is "wrap" or "nowrap" or "wrap-reverse",
            "flex" or "flex-flow" => ExpandFlex(new Style(), text[..colon].Trim(), value),
            "justify-content" or "align-content" => value is "flex-start" or "flex-end" or "start" or "end" or "center" or "space-between" or "space-around" or "space-evenly" or "stretch",
            "align-items" or "align-self" => value is "flex-start" or "flex-end" or "start" or "end" or "center" or "stretch",
            "width" or "height" or "gap" or "padding" or "margin" => value == "auto" || Style.Signed(value, 100, 16, -1) >= 0,
            "aspect-ratio" => value.Split('/').All(x => Style.Signed(x.Trim(), 1, 16, 0) > 0),
            var name when name.StartsWith("--") => true,
            _ => false
        };
    }
}
