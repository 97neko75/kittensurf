using System.Globalization;
namespace Kit;

public sealed partial class Script
{
    sealed class JsSymbol(string description)
    {
        public string Description = description;
    }
    sealed class Definition
    {
        internal Dictionary<string, Function> Methods = [];
        internal Dictionary<string, Function> Static = [];
    }
    sealed class Instance(Definition type)
    {
        internal Definition Type = type;
        internal Dictionary<string, object> Fields = [];
    }
    object Instantiate(object definition, object[] args)
    {
        if (definition is not Definition type)
            throw new InvalidDataException("缺少类声明");
        var instance = new Instance(type);
        if (type.Methods.TryGetValue("constructor", out var fn))
            Call(fn, args, instance);
        return instance;
    }
    object InstanceMember(Instance instance, string key, object[]? args)
    {
        var fields = instance.Fields;
        object Read() => fields.TryGetValue(key, out var value) ? value : instance.Type.Methods.TryGetValue(key, out var method) ? method : Undefined;
        if (args != null)
            return Call((Function)Read(), args, instance);
        return new Ref(Read, value => fields[Limited(key)] = value);
    }
    sealed class JsDate(DateTimeOffset time)
    {
        public object Read(string name)
        {
            var utc = time.UtcDateTime;
            return name switch
            {
                "getTime" or "valueOf" => (double)time.ToUnixTimeMilliseconds(),
                "getUTCFullYear" => (double)utc.Year,
                "getUTCMonth" => (double)utc.Month - 1,
                "getUTCDate" => (double)utc.Day,
                "getUTCDay" => (double)utc.DayOfWeek,
                "getUTCHours" => (double)utc.Hour,
                "getUTCMinutes" => (double)utc.Minute,
                "getUTCSeconds" => (double)utc.Second,
                "getUTCMilliseconds" => (double)utc.Millisecond,
                "toISOString" or "toJSON" => utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                _ => throw new InvalidDataException("日期方法未实现")
            };
        }
    }
    static JsDate DateValue(object[] args)
    {
        if (args.Length == 0)
            return new(DateTimeOffset.UtcNow);
        if (args.Length != 1)
            throw new InvalidDataException("仅支持时间戳或日期字符串");
        if (args[0] is string text)
            return new(DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal));
        return new(DateTimeOffset.FromUnixTimeMilliseconds(checked((long)Numeric(args[0]))));
    }
}
