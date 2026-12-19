using System.Text;
namespace Kit;

// Adapt DOM-specific pseudo classes to synthetic attributes during native
// compilation. Replace them with typed predicates before querying the DOM.
internal static partial class LibCss
{
    internal static string SelectorText(IEnumerable<Atom> tokens)
    {
        var result=new StringBuilder();
        foreach(var token in tokens)
        {
            if(token.Kind is not (0 or 2)){result.Append(token);continue;}
            if(token.Kind==2)result.Append('#');
            int i=0;
            foreach(var c in token.Value)
            {
                if(c>=128||char.IsAsciiLetter(c)||c is '-' or '_'||i>0&&char.IsAsciiDigit(c))result.Append(c);
                else result.Append('\\').Append(((int)c).ToString("x")).Append(' ');
                i++;
            }
        }
        return result.ToString().Trim();
    }
    internal static Selector[] Compile(string text)=>Compile(text,0,false);
    static Selector[] Compile(string text,int depth,bool insideHas)
    {
        if(depth>12||string.IsNullOrWhiteSpace(text)||text.Length>4096||text.IndexOfAny(['{','}',';','\0'])>=0)return [];
        // Use token spans so digit IDs, wildcard namespaces and quoted
        // attribute values cannot be mistaken for one another.
        if(text.Contains('#')||text.Contains("*|"))
        {
            var raw=Tokens(text);
            if(raw.Length==0)return [];
            int bracket=0,from=0;
            StringBuilder? normalized=null;
            for(int k=0;k<raw.Length;k++){
                var atom=raw[k];
                if(atom.Is("["))bracket++;
                if(atom.Is("]"))bracket--;
                if(bracket!=0)continue;
                if(atom.Kind==2&&atom.Start+1<atom.End&&char.IsAsciiDigit(text[atom.Start+1]))return [];
                if(atom.Is("*")&&k+2<raw.Length&&raw[k+1].Is("|")&&(raw[k+2].Kind==0||raw[k+2].Is("*"))&&
                    (k==0||raw[k-1].Space||raw[k-1].Kind==3||raw[k-1].Kind==8&&raw[k-1].Value is ">" or "+" or "~" or ","))
                {
                    normalized??=new();
                    normalized.Append(text,from,atom.Start-from);
                    from=raw[k+1].End;
                }
            }
            if(normalized!=null)text=normalized.Append(text,from,text.Length-from).ToString();
        }
        var normal=text.Contains("[*|")?[]:Native(text);
        if(normal.Length!=0)return normal;
        if(!text.Contains(':')&&!text.Contains('['))return [];
        var tokens=Read(text+"{}").FirstOrDefault(e=>e.Event==2)?.Tokens;
        if(tokens==null)return [];
        var output=new List<Atom>();
        var map=new Dictionary<string,(Test test,int rank)>();
        var prefix="ks"+Guid.NewGuid().ToString("N");
        void Marker(Test t,int rank=256){
            string key=prefix+map.Count;
            map.Add(key,(t,rank));
            output.Add(new(8,"["+key+"]"));
        }
        for(int i=0;i<tokens.Count;i++)
        {
            var token=tokens[i];
            if(token.Kind==8&&token.Value=="[")
            {
                int end=tokens.FindIndex(i+1,x=>x.Kind==8&&x.Value=="]");
                if(end<0)return [];
                var body=tokens.GetRange(i+1,end-i-1).Where(x=>x.Kind!=15).ToArray();
                if(body.Length>=3&&body[0].Value=="*"&&body[1].Value=="|")
                {
                    var attr=Native("["+SelectorText(body.Skip(2))+"]").FirstOrDefault()?.Steps[0].Tests.LastOrDefault();
                    if(attr==null||attr.Kind<5)return [];
                    Marker(attr with{Flag="any"});i=end;continue;
                }
                if(body.Length==4&&body[3].Kind==0&&body[3].Value.ToLowerInvariant() is "i" or "s")
                {
                    var attr=Native("["+SelectorText(body.Take(3))+"]").FirstOrDefault()?.Steps[0].Tests.LastOrDefault();
                    if(attr==null||attr.Kind<6)return [];
                    Marker(attr with{Flag=body[3].Value.ToLowerInvariant()});
                    i=end;continue;
                }
            }
            if(token.Kind!=8||token.Value!=":"||i+1>=tokens.Count){output.Add(token);continue;}
            var next=tokens[i+1];
            string name=next.Value.ToLowerInvariant();
            if(next.Kind==0&&name is "scope" or "focus-visible" or "open" or "target-within" or "out-of-range" or "in-range" or "focus-within" or "required" or "optional" or "placeholder-shown" or "valid" or "invalid" or "any-link" or "read-only" or "read-write" or "default" or "indeterminate" or "defined")
            {
                Marker(new(3,name,"",0,0,false));i++;continue;
            }
            if(next.Kind!=3){output.Add(token);continue;}
            int nesting=1,start=i+2;
            var args=new List<Atom>();
            var branches=new List<string>();
            int of=-1;
            for(i=start;i<tokens.Count;i++){
                var x=tokens[i];
                if(x.Kind==3||x.Kind==8&&x.Value=="(")nesting++;
                if(x.Kind==8&&x.Value==")"&&--nesting==0)break;
                if(nesting==1&&of<0&&x.Kind==0&&x.Value.Equals("of",StringComparison.OrdinalIgnoreCase))of=args.Count;
                if(nesting==1&&x.Kind==8&&x.Value==","&&!(of>=0&&name is "nth-child" or "nth-last-child")){
                    branches.Add(SelectorText(args));args.Clear();
                }else args.Add(x);
            }
            if(nesting!=0)return [];
            branches.Add(SelectorText(args));
            if(branches.Any(string.IsNullOrWhiteSpace))return [];
            if(name is "lang" or "dir"){
                Marker(new(3,name,string.Join(",",branches),0,0,false));continue;
            }
            if(name is "is" or "where" or "has" or "not")
            {
                if(name=="has"&&insideHas)return [];
                var filters=new List<Selector>();
                foreach(var branch in branches){
                    var options=Compile((name=="has"?":scope ":"")+branch,depth+1,insideHas||name=="has");
                    if(options.Length==0&&name is "not" or "has")return [];
                    filters.AddRange(options.Where(p=>p.Pseudo==null));
                }
                if(filters.Count==0)return [];
                int rank=name=="where"?0:filters.Max(p=>p.Rank)-(name=="has"?256:0);
                Marker(new(3,name,"",0,0,false,filters.ToArray()),rank);continue;
            }
            if(of>=0&&name is "nth-child" or "nth-last-child"&&branches.Count==1)
            {
                var nth=Native(":"+name+"("+SelectorText(args.Take(of))+")").FirstOrDefault()?.Steps[0].Tests.LastOrDefault();
                var options=Compile(SelectorText(args.Skip(of+1)),depth+1,insideHas);
                if(nth==null||options.Length==0)return [];
                Marker(nth with{Filter=options},256+options.Max(s=>s.Rank));continue;
            }
            output.AddRange(tokens.GetRange(start-2,i-start+3));
        }
        if(map.Count==0)return [];
        var compiled=Native(SelectorText(output));
        foreach(var s in compiled)
            foreach(var step in s.Steps)
                for(int j=0;j<step.Tests.Count;j++)
                {
                    var old=step.Tests[j];
                    if(old.Kind!=5||!map.TryGetValue(old.Name,out var m))continue;
                    step.Tests[j]=m.test with{Negate=old.Negate};
                    s.Rank+=m.rank-256;
                }
        return compiled;
    }
}
