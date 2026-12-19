using System.Text;
namespace Kit;

public static class CssResources
{
    public static string? ImageUrl(string value)=>Urls(value).FirstOrDefault();
    public static IEnumerable<string> Urls(string value)
    {
        if(!value.Contains('('))yield break;
        foreach(var token in LibCss.Tokens(value))
            if(token.Kind==6 && token.Value.Length>0)yield return token.Value;
    }

    // Replace only URI tokens. Inert text (including content strings and
    // comments) and the spelling of unrelated escaped selectors are preserved.
    public static string Resolve(string css,Uri basis)
    {
        if(!css.Contains('('))return css;
        int from=0;
        var output=new StringBuilder();
        foreach(var t in LibCss.Tokens(css))
        {
            if(t.Kind!=6 || t.Value.Length==0 || t.Value.StartsWith("data:",StringComparison.OrdinalIgnoreCase)
                || !Uri.TryCreate(basis,t.Value,out var url))continue;
            output.Append(css,from,t.Start-from).Append("url(\"").Append(url.AbsoluteUri.Replace("\"","%22")).Append("\")");
            from=t.End;
        }
        return from==0?css:output.Append(css,from,css.Length-from).ToString();
    }

    internal static List<(string Url,string Condition)> Imports(string css,out int offset)
    {
        offset=0;
        List<(string,string)> result=[];
        if(!css.Contains('@'))return result;
        var tokens=LibCss.Tokens(css);
        int i=0;
        void Skip(){while(i<tokens.Length&&tokens[i].Space)i++;}
        while(i<tokens.Length && result.Count<16)
        {
            Skip();
            if(i>=tokens.Length||tokens[i].Kind!=1)break;
            string rule=tokens[i++].Value.ToLowerInvariant();
            bool charset=rule=="charset"&&offset==0;
            if(!charset&&rule!="import")break;
            Skip();
            if(i>=tokens.Length||tokens[i].Kind is not (4 or 6))break;
            var target=tokens[i++];
            int depth=0;
            while(i<tokens.Length)
            {
                var t=tokens[i];
                if(t.Is("{")||t.Is("}")||depth==0&&t.Is(";"))break;
                depth+=t.Delta;
                if(depth<0||depth>64)return result;
                i++;
            }
            if(i>=tokens.Length||!tokens[i].Is(";")||depth!=0)break;
            var condition=css[target.End..tokens[i].Start].Trim();
            if(!charset&&target.Value.Length>0)result.Add((target.Value,condition));
            offset=tokens[i++].End;
        }
        return result;
    }
}
