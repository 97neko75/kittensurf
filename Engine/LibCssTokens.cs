using System.Runtime.InteropServices;
using System.Text;

namespace Kit;

internal static partial class LibCss
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void SpanToken(int kind,int bytes,nint value,int length);
    [DllImport(Lib)] static extern int kc_tokens(byte[] source,int length,SpanToken emit);

    // Index positions refer to the unmodified UTF-16 input. LibCSS returns
    // decoded token contents, which may be shorter than the original escape.
    internal readonly record struct Lexeme(int Kind,int Start,int End,string Value)
    {
        public bool Space => Kind is 15 or 16;
        public bool Is(string ch)=>Kind==8 && Value==ch;
        public int Delta => Kind==3 || Is("(") || Is("[") || Is("{") ? 1 :
            Is(")") || Is("]") || Is("}") ? -1 : 0;
    }
    [ThreadStatic] static Dictionary<string,Lexeme[]>? cache;
    internal static Lexeme[] Tokens(string source)
    {
        if(source.Length is 0 or > 8000000)return [];
        bool small=source.Length<=512;
        if(small && cache!=null && cache.TryGetValue(source,out var saved))return saved;
        int cursor=source[0]=='\ufeff'?1:0;
        if(cursor==source.Length)return [];
        byte[] input=Encoding.UTF8.GetBytes(source[cursor..]);
        int offset=0;
        List<Lexeme> items=[];
        bool invalid=false;
        lock(Gate)
        {
            int rc=kc_tokens(input,input.Length,(kind,bytes,p,len)=>{
                if(invalid || bytes<1 || bytes>input.Length-offset || len<0 || len>input.Length || items.Count>=500000)
                {invalid=true;return;}
                int end=cursor+Encoding.UTF8.GetCharCount(input,offset,bytes);
                if(end>source.Length){invalid=true;return;}
                string value=kind is 15 or 16 || len==0 ? "" : Marshal.PtrToStringUTF8(p,len)??"";
                items.Add(new(kind,cursor,end,value));
                cursor=end;
                offset+=bytes;
            });
            if(rc!=0||invalid||cursor!=source.Length)return [];
        }
        var result=items.ToArray();
        if(small && result.Length<=96)
        {
            cache??=new(StringComparer.Ordinal);
            if(cache.Count>=512)cache.Clear();
            cache[source]=result;
        }
        return result;
    }
}
