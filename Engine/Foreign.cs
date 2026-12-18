namespace Kit;

public static class Foreign
{
    static readonly Dictionary<string, string> SvgNames = ("altGlyph altGlyphDef altGlyphItem animateColor animateMotion animateTransform clipPath feBlend feColorMatrix feComponentTransfer feComposite feConvolveMatrix feDiffuseLighting feDisplacementMap feDistantLight feDropShadow feFlood feFuncA feFuncB feFuncG feFuncR feGaussianBlur feImage feMerge feMergeNode feMorphology feOffset fePointLight feSpecularLighting feSpotLight feTile feTurbulence foreignObject glyphRef linearGradient radialGradient textPath").Split().ToDictionary(x => x.ToLowerInvariant());
    static readonly Dictionary<string, string> SvgAttrs = ("attributeName attributeType baseFrequency baseProfile calcMode clipPathUnits diffuseConstant edgeMode filterUnits glyphRef gradientTransform gradientUnits kernelMatrix kernelUnitLength keyPoints keySplines keyTimes lengthAdjust limitingConeAngle markerHeight markerUnits markerWidth maskContentUnits maskUnits numOctaves pathLength patternContentUnits patternTransform patternUnits pointsAtX pointsAtY pointsAtZ preserveAlpha preserveAspectRatio primitiveUnits refX refY repeatCount repeatDur requiredExtensions requiredFeatures specularConstant specularExponent spreadMethod startOffset stdDeviation stitchTiles surfaceScale systemLanguage tableValues targetX targetY textLength viewBox viewTarget xChannelSelector yChannelSelector zoomAndPan").Split().ToDictionary(x => x.ToLowerInvariant());
    public static string Namespace(Node n)
    {
        if (!n.Element)
            return "";
        if (n.NamespaceHint != null) return n.NamespaceHint;
        if (n.Tag == "svg")
            return "svg";
        if (n.Tag == "math")
            return "math";
        if (n.Parent is not { } p)
            return "";
        string ns = Namespace(p);
        if (ns == "svg" && p.Tag is "foreignobject" or "desc" or "title")
            return "";
        if (ns == "math" && (p.Tag == "annotation-xml" && p["encoding"].ToLowerInvariant() is "text/html" or "application/xhtml+xml" || p.Tag is "mi" or "mo" or "mn" or "ms" or "mtext" && n.Tag is not ("mglyph" or "malignmark")))
            return "";
        return ns;
    }
    public static string Name(Node n) => Namespace(n) == "svg" ? SvgNames.GetValueOrDefault(n.Tag, n.Tag) : n.Tag;
    public static string Attribute(Node n, string name)
    {
        if (Namespace(n) == "svg")
            name = SvgAttrs.GetValueOrDefault(name, name);
        if (Namespace(n) == "math" && name == "definitionurl")
            name = "definitionURL";
        if (Namespace(n) != "" && name.Contains(':'))
        {
            var pair = name.Split(':', 2);
            if (pair[0] is "xlink" or "xml" or "xmlns")
                return pair[0] + " " + pair[1];
        }
        return name;
    }
}
