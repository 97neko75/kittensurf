using System.Runtime.InteropServices;
using System.Text;
namespace Kit;

// NetSurf LibCSS owns tokenisation, rule boundaries, declaration events,
// combinators, specificity and An+B parsing. No pointers survive the callbacks.
internal static partial class LibCss
{
    const string Lib="kitcss";
    static readonly object Gate=new(); // libwapcaplet uses a process-wide string pool.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void Token(int evt,int kind,nint text,int length);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void Detail(int branch,int level,int rank,int comb,int type,nint name,nint value,int a,int b);
    [DllImport(Lib)] static extern int kc_parse(byte[] source,int length,int inlineStyle,Token emit);
    [DllImport(Lib)] static extern int kc_selectors(byte[] source,int length,Detail emit);

    internal readonly record struct Atom(int Kind,string Value)
    {
        public override string ToString()=>Kind switch {
            1=>"@"+Value,2=>"#"+Value,3=>Value+"(",4=>Quote(Value),6=>"url("+Quote(Value)+")",
            10=>Value+"%",15=>" ",17=>"~=",18=>"|=",19=>"^=",20=>"$=",21=>"*=",_=>Value};
        static string Quote(string value)=>"\""+value.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";
    }
    internal sealed record Entry(int Event,List<Atom> Tokens)
    {
        public string Text=>string.Concat(Tokens).Trim();
    }
    internal static List<Entry> Read(string text,bool inline=false)
    {
        if(text.Length is 0 or > 8000000)return [];
        byte[] bytes=Encoding.UTF8.GetBytes(text);
        List<Entry> events=[];
        List<Atom> tokens=[];
        int count=0;
        lock(Gate)
        {
            int result=kc_parse(bytes,bytes.Length,inline?1:0,(evt,k,p,len)=>{
                if(++count>1200000)return;
                if(k<0){events.Add(new(evt,tokens));tokens=[];}
                else tokens.Add(new(k,Marshal.PtrToStringUTF8(p,len)??""));
            });
            if(result!=0 || count>1200000)return [];
        }
        return events;
    }
    internal static (string Key,string Value)? Property(Entry e)
    {
        var t=e.Tokens;
        int colon=t.FindIndex(x=>x.Kind==8 && x.Value==":");
        if(colon<1)return null;
        var keys=t.Take(colon).Where(x=>x.Kind!=15).ToArray();
        if(keys.Length!=1||keys[0].Kind!=0)return null;
        return (keys[0].Value,string.Concat(t.Skip(colon+1)).Trim());
    }
    internal static IEnumerable<(string Key,string Value)> Inline(string text)
    {
        foreach(var entry in Read(text,true))
            if(entry.Event==10 && Property(entry) is {} pair)yield return pair;
    }
    internal sealed record Test(int Kind,string Name,string Value,int A,int B,bool Negate,Selector[]? Filter=null,string Flag="");
    internal sealed class Step(int comb)
    {
        internal readonly int Relation=comb;
        internal readonly List<Test> Tests=[];
    }
    internal sealed class Selector(int rank)
    {
        internal int Rank=rank;
        internal readonly List<Step> Steps=[];
        internal string? Pseudo;
        internal string Bucket
        {
            get
            {
                foreach(var t in Steps[0].Tests)
                    if(!t.Negate && t.Kind==2)return "#"+t.Name;
                foreach(var t in Steps[0].Tests)
                    if(!t.Negate && t.Kind==1)return "."+t.Name;
                return Steps[0].Tests.FirstOrDefault(t=>t.Kind==0&&!t.Negate)?.Name??"*";
            }
        }
    }
    static Selector[] Native(string text)
    {
        if(string.IsNullOrWhiteSpace(text)||text.Length>4096||text.IndexOfAny(['{','}',';','\0'])>=0)return [];
        List<Selector> branches=[];
        byte[] bytes=Encoding.UTF8.GetBytes(text+"{}");
        bool invalid=false;
        lock(Gate)
        {
            int count=kc_selectors(bytes,bytes.Length,(i,j,rank,comb,type,name,val,a,b)=>{
                if(j>=64 || invalid){invalid=true;return;}
                if(i==branches.Count)branches.Add(new(rank));
                var s=branches[i];
                if(j==s.Steps.Count)s.Steps.Add(new(comb));
                string key=Marshal.PtrToStringUTF8(name)??"";
                if(type==4)
                {
                    if(j!=0 || key is not ("before" or "after"))invalid=true;
                    s.Pseudo=key;
                }
                else s.Steps[j].Tests.Add(new(type&255,key,Marshal.PtrToStringUTF8(val)??"",a,b,type>=256));
            });
            if(invalid||count!=branches.Count)return [];
        }
        return branches.ToArray();
    }
}
