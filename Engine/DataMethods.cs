namespace Kit;

public sealed partial class Script
{
    sealed class Keyed(bool set)
    {
        public readonly bool Set = set;
        public readonly Dictionary<object, object> Entries = [];
    }
    static bool SameKey(object a, object b) => Equal(a, b, false) || a is double.NaN && b is double.NaN;
    List<object> Sequence(object source)
    {
        var list = source switch
        {
            List<object> items => items.ToList(),
            string s => s.EnumerateRunes().Take(4097).Select(x => (object)x.ToString()).ToList(),
            Keyed k => k.Set ? k.Entries.Keys.ToList() : k.Entries.Select(p => (object)new List<object> { p.Key, p.Value }).ToList(),
            _ => throw new InvalidDataException("不可迭代")
        };
        if (list.Count > 4096)
            throw new InvalidDataException("集合过长");
        return list;
    }
    Keyed Collection(bool set, object[] args)
    {
        var k = new Keyed(set);
        if (args.Length != 0 && args[0] is not Missing)
            foreach (var item in Sequence(args[0]))
            {
                Tick();
                if (set)
                    k.Entries[item] = item;
                else
                {
                    var pair = (List<object>)item;
                    k.Entries[pair[0]] = pair.ElementAtOrDefault(1) ?? Undefined;
                }
            }
        return k;
    }
    object KeyMethod(Keyed k, string name, object[] args)
    {
        var map = k.Entries;
        object key = args.FirstOrDefault() ?? Undefined;
        switch (name)
        {
            case "size":
                return (double)map.Count;
            case "has":
                return map.ContainsKey(key);
            case "get" when !k.Set:
                return map.GetValueOrDefault(key, Undefined);
            case "set" when !k.Set:
            case "add" when k.Set:
                if (map.Count >= 4096 && !map.ContainsKey(key))
                    throw new InvalidDataException("集合过长");
                map[key] = k.Set ? key : args.ElementAtOrDefault(1) ?? Undefined;
                return k;
            case "delete":
                return map.Remove(key);
            case "clear":
                map.Clear();
                return Undefined;
            case "keys":
                return map.Keys.ToList();
            case "values":
                return map.Values.ToList();
            case "entries":
                return map.Select(p => (object)new List<object> { p.Key, p.Value }).ToList();
            case "forEach":
                foreach (var pair in map.ToArray())
                {
                    Tick();
                    Call((Function)key, [pair.Value, pair.Key, k]);
                }
                return Undefined;
            default:
                throw new InvalidDataException("不支持的集合方法");
        }
    }
    object ArrayStatic(string name, object[] args)
    {
        if (name == "isArray")
            return args.FirstOrDefault() is List<object>;
        if (name == "of")
            return Sequence(args.ToList());
        if (name != "from")
            throw new InvalidDataException("未知 Array 方法");
        var result = Sequence(args[0]);
        if (args.Length > 1)
            for (int i = 0; i < result.Count; i++)
            {
                Tick();
                result[i] = Call((Function)args[1], [result[i], (double)i]);
            }
        return result;
    }
    object ObjectStatic(string name, object[] args)
    {
        if (name == "fromEntries")
        {
            Dictionary<string, object> result = [];
            foreach (var entry in Sequence(args[0]))
            {
                Tick();
                var pair = (List<object>)entry;
                result[Text(pair[0])] = pair.ElementAtOrDefault(1) ?? Undefined;
            }
            return result;
        }
        if (name == "is")
            return SameKey(args[0], args[1]) && !(args[0] is double a && args[1] is double b && a == 0 && b == 0 && double.IsNegative(a) != double.IsNegative(b));
        var map = args[0] is List<object> array ? array.Select((x, i) => (x, i)).ToDictionary(p => p.i.ToString(), p => p.x) : (Dictionary<string, object>)args[0];
        switch (name)
        {
            case "assign":
                foreach (var source in args.Skip(1))
                    if (source is Dictionary<string, object> other)
                        foreach (var pair in other.ToArray())
                        {
                            Tick();
                            map[pair.Key] = pair.Value;
                        }
                return map;
            case "hasOwn":
                return map.ContainsKey(Text(args[1]));
            case "keys":
                return map.Keys.Cast<object>().ToList();
            case "values":
                return map.Values.ToList();
            case "entries":
                return map.Select(p => (object)new List<object> { p.Key, p.Value }).ToList();
            default:
                throw new InvalidDataException("未知 Object 方法");
        }
    }
    object ArrayExtra(List<object> items, string name, object[] args)
    {
        int size = items.Count;
        var arg = args.FirstOrDefault() ?? Undefined;
        List<object> result = [];
        void Add(object item, int depth)
        {
            Tick();
            if (depth > 0 && item is List<object> nested)
            {
                foreach (var child in nested)
                    Add(child, depth - 1);
                return;
            }
            if (result.Count >= 4096)
                throw new InvalidDataException("数组过长");
            result.Add(item);
        }
        switch (name)
        {
            case "includes":
            case "indexOf":
            case "lastIndexOf":
                bool last = name == "lastIndexOf";
                int start = args.Length > 1 ? Int32(args[1]) : last ? size - 1 : 0;
                if (start < 0)
                    start += size;
                for (int i = last ? Math.Min(size - 1, start) : Math.Max(0, start); i >= 0 && i < size; i += last ? -1 : 1)
                    if (name == "includes" ? SameKey(items[i], arg) : Equal(items[i], arg, false))
                        return name == "includes" ? true : (double)i;
                return name == "includes" ? false : -1d;
            case "findIndex":
            case "findLastIndex":
            case "findLast":
                bool reverse = name != "findIndex";
                var snapshot = items.ToArray();
                for (int i = reverse ? size - 1 : 0; i >= 0 && i < size; i += reverse ? -1 : 1)
                {
                    Tick();
                    if (Truth(Call((Function)arg, [snapshot[i], (double)i, items])))
                        return name == "findLast" ? snapshot[i] : (double)i;
                }
                return name == "findLast" ? Undefined : -1d;
            case "flat":
            case "concat":
            case "flatMap":
                int level = name == "concat" ? 0 : name == "flatMap" || args.Length == 0 ? 1 : Math.Clamp(Int32(arg), 0, 32);
                int index = 0;
                foreach (var item in items.ToArray())
                    Add(name == "flatMap" ? Call((Function)arg, [item, (double)index++, items]) : item, level);
                if (name == "concat")
                    foreach (var item in args)
                        Add(item, 1);
                return result;
            case "toReversed":
                return items.AsEnumerable().Reverse().ToList();
            case "sort":
            case "toSorted":
                var sorted = items.ToArray();
                int Compare(object a, object b)
                {
                    Tick();
                    if (ReferenceEquals(a, Undefined))
                        return ReferenceEquals(b, Undefined) ? 0 : 1;
                    if (ReferenceEquals(b, Undefined))
                        return -1;
                    if (arg is not Function fn)
                        return string.CompareOrdinal(Text(a), Text(b));
                    double n = Numeric(Call(fn, [a, b]));
                    return n < 0 ? -1 : n > 0 ? 1 : 0;
                }
                result = sorted.OrderBy(x => x, Comparer<object>.Create(Compare)).ToList();
                if (name == "toSorted")
                    return result;
                items.Clear();
                items.AddRange(result);
                return items;
            case "fill":
                int first = args.Length > 1 ? Bound(Numeric(args[1]), size) : 0;
                int end = args.Length > 2 ? Bound(Numeric(args[2]), size) : size;
                for (int i = first; i < end; i++)
                    items[i] = arg;
                return items;
            case "with":
                int at = Int32(arg);
                if (at < 0)
                    at += size;
                result = items.ToList();
                result[at] = args[1];
                return result;
            default:
                throw new InvalidDataException("不支持的数组方法");
        }
    }
}
