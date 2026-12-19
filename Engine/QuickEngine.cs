using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
namespace Kit;

public sealed class JsValue
{
    internal readonly QuickEngine Engine;
    internal readonly nint Handle;
    internal JsValue(QuickEngine e,nint p)
    {
        Engine=e;
        Handle=p!=0?p:throw e.Error();
    }
    public bool IsObject()=>QuickEngine.q_kind(Handle)==1;
    public bool IsBoolean()=>QuickEngine.q_kind(Handle)==2;
    public bool IsString()=>QuickEngine.q_kind(Handle)==3;
    public bool AsBoolean()=>QuickEngine.q_bool(Engine.Vm,Handle)!=0;
    public JsValue AsObject()=>this;
    public string AsString()=>ToString();
    public override string ToString()=>Engine.Text(this);
    public JsValue Get(string name)=>Engine.Get(this,name);
    public void Set(string name,object? value)=>Engine.Set(this,name,value);
    public override bool Equals(object? other)=>other is JsValue v && Engine==v.Engine && QuickEngine.q_id(Handle)==QuickEngine.q_id(v.Handle);
    public override int GetHashCode()=>QuickEngine.q_id(Handle).GetHashCode();
}

// All handles belong to one VM. Sweep only at the end of an outer event,
// after retaining listeners, timers, pending requests and the bootstrap API.
internal sealed class QuickEngine : IDisposable
{
    const string Lib="kitqjs";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate nint Dispatch(int method,int count,nint args);
    [DllImport(Lib)] static extern nint q_new(Dispatch callback);
    [DllImport(Lib)] static extern void q_close(nint v);
    [DllImport(Lib)] static extern void q_begin(nint v,int limit);
    [DllImport(Lib)] static extern void q_sweep(nint v);
    [DllImport(Lib)] static extern void q_keep(nint h);
    [DllImport(Lib)] static extern nint q_error(nint v);
    [DllImport(Lib)] static extern nint q_eval(nint v,[MarshalAs(UnmanagedType.LPUTF8Str)]string code,int len,[MarshalAs(UnmanagedType.LPUTF8Str)]string file,int mode);
    [DllImport(Lib)] static extern void q_source(nint v,[MarshalAs(UnmanagedType.LPUTF8Str)]string url,[MarshalAs(UnmanagedType.LPUTF8Str)]string source);
    [DllImport(Lib)] static extern nint q_value(nint v,int type,[MarshalAs(UnmanagedType.LPUTF8Str)]string? s,int n,double d);
    [DllImport(Lib)] static extern nint q_arg(nint v,nint args,int i);
    [DllImport(Lib)] static extern nint q_get(nint v,nint h,[MarshalAs(UnmanagedType.LPUTF8Str)]string key);
    [DllImport(Lib)] static extern int q_set(nint v,nint h,[MarshalAs(UnmanagedType.LPUTF8Str)]string key,nint val);
    [DllImport(Lib)] static extern nint q_call(nint v,nint func,nint self,int count,nint[] args);
    [DllImport(Lib)] static extern int q_jobs(nint v);
    [DllImport(Lib)] internal static extern int q_kind(nint h);
    [DllImport(Lib)] internal static extern int q_bool(nint v,nint h);
    [DllImport(Lib)] internal static extern nint q_id(nint h);
    [DllImport(Lib)] static extern nint q_text(nint v,nint h,out nuint len);
    [DllImport(Lib)] static extern void q_free(nint v,nint p);
    readonly Dispatch callback;
    readonly List<(object host, MethodInfo method, ParameterInfo[] parameters)> methods=[];
    internal nint Vm {get;private set;}
    readonly Dictionary<string,string> sources;
    internal readonly Dictionary<JsValue,JsValue> Rejected=[];
    internal QuickEngine(Dictionary<string,string>? modules=null)
    {
        callback=Host;
        Vm=q_new(callback);
        if(Vm==0)throw new OutOfMemoryException();
        sources=modules??[];
        foreach(var (url,src) in sources) q_source(Vm,url,src);
    }
    internal Exception Error()=>new InvalidDataException(Marshal.PtrToStringUTF8(q_error(Vm)));
    internal void Begin(int limit){ObjectDisposedException.ThrowIf(Vm==0,this);q_begin(Vm,limit);}
    internal void Keep(JsValue value)=>q_keep(value.Handle);
    internal void Sweep()=>q_sweep(Vm);
    internal string Text(JsValue x)
    {
        var p=q_text(Vm,x.Handle,out var len);
        if(p==0)throw Error();
        try{return Marshal.PtrToStringUTF8(p,checked((int)len))!;}
        finally{q_free(Vm,p);}
    }
    JsValue Value(object? value)=>value switch {
        JsValue v when v.Engine==this=>v,
        null=>new(this,q_value(Vm,1,null,0,0)),
        bool b=>new(this,q_value(Vm,2,null,0,b?1:0)),
        string s=>new(this,q_value(Vm,4,s,Encoding.UTF8.GetByteCount(s),0)),
        _=>new(this,q_value(Vm,3,null,0,Convert.ToDouble(value,CultureInfo.InvariantCulture)))};
    internal JsValue Get(JsValue obj,string key)=>new(this,q_get(Vm,obj.Handle,key));
    internal void Set(JsValue obj,string key,object? val)
    {
        if(q_set(Vm,obj.Handle,key,Value(val).Handle)<0)throw Error();
    }
    internal void SetValue(string key,object val)
    {
        var global=new JsValue(this,q_value(Vm,5,null,0,0));
        if(val is not (Document or Window)){Set(global,key,val);return;}
        var proxy=new JsValue(this,q_value(Vm,6,null,0,0));
        foreach(var m in val.GetType().GetMethods(BindingFlags.Public|BindingFlags.Instance|BindingFlags.DeclaredOnly))
        {
            if(m.IsSpecialName || !char.IsAsciiLetterLower(m.Name[0]))continue;
            methods.Add((val,m,m.GetParameters()));
            Set(proxy,m.Name,new JsValue(this,q_value(Vm,7,m.Name,methods.Count-1,0)));
        }
        Set(global,key,proxy);
    }
    nint Host(int index,int count,nint args)
    {
        try
        {
            JsValue Arg(int i)=>new(this,q_arg(Vm,args,i));
            if(index<0)
            {
                if(index==-2)Rejected.Remove(Arg(0));
                else if(Rejected.Count<32)Rejected[Arg(0)]=Arg(1);
                return 0;
            }
            var (target,method,parameters)=methods[index];
            var values=new object?[parameters.Length];
            for(int i=0;i<values.Length;i++)
            {
                if(i>=count)throw new ArgumentException();
                var x=Arg(i);
                var t=parameters[i].ParameterType;
                values[i]=t==typeof(JsValue)?x:t==typeof(bool)?x.AsBoolean():
                    t==typeof(string)?(q_kind(x.Handle)==4?null:x.ToString()):
                    Convert.ChangeType(x.ToString(),t,CultureInfo.InvariantCulture);
            }
            var result=method.Invoke(target,values);
            return method.ReturnType==typeof(void)?q_value(Vm,0,null,0,0):Value(result).Handle;
        }
        catch(Exception){return 0;}
    }
    internal JsValue Evaluate(string code,string file="page.js",int mode=0)=>
        new(this,q_eval(Vm,code,Encoding.UTF8.GetByteCount(code),file,mode));
    internal void Execute(string code)=>Evaluate(code);
    internal void Import(string url,string? inline)
    {
        if(!sources.TryGetValue(url,out string? source))source=inline;
        if(source==null)throw new InvalidDataException("模块未载入 "+url);
        if(source.Length>PageModuleLoader.MaxModule)throw new InvalidDataException("模块过大");
        Evaluate(source,url,1);
    }
    internal JsValue Invoke(JsValue fn,params object[] args)=>Call(fn,null,args);
    internal JsValue Call(JsValue fn,JsValue? self,object[] args)=>
        new(this,q_call(Vm,fn.Handle,self?.Handle??0,args.Length,args.Select(a=>Value(a).Handle).ToArray()));
    internal void ProcessTasks()
    {
        for(int i=0;i<10000;i++){int result=q_jobs(Vm);if(result<0)throw Error();if(result==0)return;}
        throw new InvalidDataException("QuickJS job limit");
    }
    public void Dispose(){if(Vm==0)return;q_close(Vm);GC.KeepAlive(callback);Vm=0;GC.SuppressFinalize(this);}
    ~QuickEngine(){Dispose();}
}
