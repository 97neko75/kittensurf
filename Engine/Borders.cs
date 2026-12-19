namespace Kit;

public readonly record struct BorderSpec(string Width, string Kind, string Color)
{
    public static BorderSpec Parse(string value)
    {
        string width = "medium", kind = "none", color = "currentcolor";
        foreach (string token in ComputedValues.Split(value.Replace("!important", ""), ' '))
        {
            if (token is "none" or "hidden" or "solid" or "dotted" or "dashed" or "double" or "groove" or "ridge" or "inset" or "outset")
                kind = token;
            else if (token is "thin" or "medium" or "thick" || Style.Length(token, 100, 16, -1) > 0 || token == "0")
                width = token;
            else color = token;
        }
        return new(width, kind, color);
    }
    public static BorderSpec Get(Style style, string side)
    {
        var fallback = Parse(style.Get("border"));
        var specific = style.Get("border-" + side);
        if (specific != "") fallback = Parse(specific);
        return new(style.Get("border-" + side + "-width", style.Get("border-width", fallback.Width)),
            style.Get("border-" + side + "-style", style.Get("border-style", fallback.Kind)),
            style.Get("border-" + side + "-color", style.Get("border-color", fallback.Color)));
    }
    public float Pixels(float basis, float em) => Kind is "none" or "hidden" ? 0 : Width switch
    {
        "thin" => 1, "medium" => 3, "thick" => 5, _ => Style.Length(Width, basis, em, 0)
    };
}
