using System.Text;
namespace Kit;

// Layout-side operations on LibCSS tokens. Only the native lexer interprets
// quoted text, escapes, comments, numbers, dimensions and function names.
static class ComputedValues
{
    public static IEnumerable<string> Split(string text,char separator)
    {
        if(text.Length==0)yield break;
        int start=0,depth=0;
        string delimiter=separator.ToString();
        var tokens=LibCss.Tokens(text);
        if(tokens.Length==0)yield break;
        foreach(var token in tokens)
        {
            if(depth==0 && (separator==' '?token.Space:token.Is(delimiter)))
            {
                if(token.Start>start)yield return text[start..token.Start];
                start=token.End;
            }
            depth=Math.Max(0,depth+token.Delta);
        }
        if(start<text.Length)yield return text[start..];
    }

    public static string? Substitute(Style style,string value)
    {
        HashSet<string> active=new(StringComparer.Ordinal);
        int budget=128;
        string? Resolve(string text,int depth)
        {
            if(depth>16||text.Length>4096||--budget<0)return null;
            if(!text.Contains("var(",StringComparison.OrdinalIgnoreCase))return text;
            var tokens=LibCss.Tokens(text);
            if(tokens.Length==0)return null;
            var output=new StringBuilder();
            int from=0;
            for(int i=0;i<tokens.Length;i++)
            {
                var fn=tokens[i];
                if(fn.Kind!=3||!fn.Value.Equals("var",StringComparison.OrdinalIgnoreCase))continue;
                output.Append(text,from,fn.Start-from);
                do{i++;}while(i<tokens.Length&&tokens[i].Space);
                if(i==tokens.Length||tokens[i].Kind!=0)return null;
                string name=tokens[i].Value;
                if(!name.StartsWith("--",StringComparison.Ordinal)||name.Length<3)return null;
                do{i++;}while(i<tokens.Length&&tokens[i].Space);
                if(i==tokens.Length)return null;
                int fallback=-1;
                if(tokens[i].Is(","))
                {
                    fallback=tokens[i++].End;
                    int nesting=0;
                    for(;i<tokens.Length;i++)
                    {
                        if(nesting==0&&tokens[i].Is(")"))break;
                        nesting+=tokens[i].Delta;
                        if(nesting<0)return null;
                    }
                }
                if(i==tokens.Length||!tokens[i].Is(")")||!active.Add(name))return null;
                string raw=style.Variable(name,"");
                var expanded=raw.Length>0?Resolve(raw,depth+1):null;
                active.Remove(name);
                if(expanded==null&&fallback>=0)expanded=Resolve(text[fallback..tokens[i].Start].Trim(),depth+1);
                if(expanded==null||output.Length+expanded.Length>4096)return null;
                output.Append(expanded);
                from=tokens[i].End;
            }
            return output.Length+text.Length-from>4096?null:output.Append(text,from,text.Length-from).ToString();
        }
        return Resolve(value,0);
    }

    // Evaluate numeric tokens after the containing block and font are known.
    // Each stack frame accumulates a sum of products and function arguments.
    struct Frame
    {
        public string Name;
        public float Total,Product,First,Second;
        public int Args;
        public bool HasValue,Divide;
        
        public Frame(string name){Name=name;Product=1;}
        public bool Push(float value)
        {
            if(HasValue||!float.IsFinite(value))return false;
            Product=Divide?Product/value:Product*value;
            HasValue=true;
            return float.IsFinite(Product);
        }
        public bool Op(string op)
        {
            if(!HasValue)return false;
            if(op=="+"||op=="-"){
                Total+=Product;
                Product=op=="+"?1:-1;
            }
            else if(op is not ("*" or "/"))return false;
            Divide=op=="/";
            HasValue=false;
            return true;
        }
        public bool Commit()
        {
            if(!HasValue)return false;
            float v=Total+Product;
            if(!float.IsFinite(v))return false;
            if(Args==0)First=v;
            else if(Name=="min")First=Math.Min(First,v);
            else if(Name=="max")First=Math.Max(First,v);
            else if(Name=="clamp"&&Args==1)Second=v;
            else if(Name=="clamp"&&Args==2)First=Math.Max(First,Math.Min(Second,v));
            else return false;
            Args++;Total=0;Product=1;Divide=HasValue=false;
            return true;
        }
    }
    public static float Evaluate(string text,float basis,float em,float fallback)
    {
        if(text.Length>512)return fallback;
        var stack=new Frame[14];
        stack[0]=new("");
        int depth=0;
        foreach(var t in LibCss.Tokens(text))
        {
            if(t.Space)continue;
            ref var frame=ref stack[depth];
            if(t.Kind is 9 or 10 or 11)
            {
                if(!frame.Push(Style.Scalar(text[t.Start..t.End],basis,em,float.NaN)))return fallback;
            }
            else if(t.Kind==3||t.Is("("))
            {
                string name=t.Kind==3?t.Value.ToLowerInvariant():"";
                if(frame.HasValue||depth>=12||name is not ("" or "calc" or "min" or "max" or "clamp"))return fallback;
                stack[++depth]=new(name);
            }
            else if(t.Is(")"))
            {
                if(depth==0||!frame.Commit()||frame.Name=="clamp"&&frame.Args!=3)return fallback;
                float result=frame.First;
                if(!stack[--depth].Push(result))return fallback;
            }
            else if(t.Is(","))
            {
                if(frame.Name is not ("min" or "max" or "clamp")||!frame.Commit())return fallback;
            }
            else if(t.Kind!=8||!frame.Op(t.Value))return fallback;
        }
        return depth==0&&stack[0].Commit()?stack[0].First:fallback;
    }
}
