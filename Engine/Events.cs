namespace Kit;

public sealed partial class Script
{
    record TimerJob(Function Fn, double At, double Interval, bool Frame);
    record Classes(Node Node);
    readonly Dictionary<int, TimerJob> jobs = [];
    int nextId;
    double now;
    public bool Scheduled => jobs.Count != 0;
    public bool LayoutDirty
    {
        get; private set;
    }
    public void ResetDirty() => LayoutDirty = false;
    object Schedule(string kind, object[] args)
    {
        if (kind is "cancelAnimationFrame" or "clearTimeout" or "clearInterval")
        {
            jobs.Remove((int)Num(args[0]));
            return "";
        }
        if (jobs.Count >= 128)
            throw new InvalidDataException("定时任务过多");
        bool frame = kind == "requestAnimationFrame";
        double delay = frame || args.Length < 2 ? 0 : Math.Clamp(Num(args[1]), 0, 86400000);
        if (!double.IsFinite(delay))
            delay = 0;
        double interval = kind == "setInterval" ? Math.Max(16, delay) : 0;
        jobs.Add(++nextId, new((Function)args[0], now + delay, interval, frame));
        return (double)nextId;
    }
    internal void SyncTime(double milliseconds) => now = Math.Max(now, milliseconds);
    public bool Advance(double milliseconds)
    {
        now = Math.Max(now, milliseconds);
        budget = 40000;
        depth = 0;
        LayoutDirty = false;
        bool painted = false;
        // Snapshot prevents a callback from recursively dispatching in the same tick.
        foreach (var id in jobs.Where(x => x.Value.At <= now).OrderBy(x => x.Value.At).Take(32).Select(x => x.Key).ToArray())
        {
            if (!jobs.Remove(id, out var job))
                continue;
            if (job.Interval > 0)
                jobs[id] = job with
                {
                    At = now + job.Interval
                };
            try
            {
                Call(job.Fn, job.Frame ? [now] : []);
                Drain();
                painted = true;
            }
            catch { jobs.Clear(); throw; }
        }
        return painted;
    }
    object ListMember(List<object> items, string name, object[] args)
    {
        switch (name)
        {
            case "length":
                return (double)items.Count;
            case "push":
                if (items.Count + args.Length > 4096)
                    throw new InvalidDataException("数组过长");
                items.AddRange(args);
                return (double)items.Count;
            case "pop":
                if (items.Count == 0)
                    return Undefined;
                var v = items[^1];
                items.RemoveAt(items.Count - 1);
                return v;
            case "join":
                {
                    var b = new System.Text.StringBuilder();
                    string sep = args.Length == 0 ? "," : Text(args[0]);
                    for (int i = 0; i < items.Count; i++)
                    {
                        Tick();
                        if (i != 0)
                            b.Append(sep);
                        if (items[i] is not Missing)
                            b.Append(Text(items[i]));
                        if (b.Length > 16384)
                            throw new InvalidDataException("字符串过长");
                    }
                    return b.ToString();
                }
            case "at":
                int at = (int)Num(args[0]);
                if (at < 0)
                    at += items.Count;
                return at >= 0 && at < items.Count ? items[at] : Undefined;
            case "slice":
                var (start, count) = Slice(items.Count, args);
                return items.GetRange(start, count);
            case "reverse":
                items.Reverse();
                return items;
            case "shift":
                if (items.Count == 0)
                    return Undefined;
                var head = items[0];
                items.RemoveAt(0);
                return head;
            case "unshift":
                if (items.Count + args.Length > 4096)
                    throw new InvalidDataException("数组过长");
                items.InsertRange(0, args);
                return (double)items.Count;
            case "splice":
                int index = Bound(Num(args[0]), items.Count);
                int remove = args.Length < 2 ? items.Count - index : (int)Math.Clamp(Num(args[1]), 0, items.Count - index);
                if (items.Count - remove + args.Length - 2 > 4096)
                    throw new InvalidDataException("数组过长");
                var removed = items.GetRange(index, remove);
                items.RemoveRange(index, remove);
                if (args.Length > 2)
                    items.InsertRange(index, args[2..]);
                return removed;
            case "reduce":
                {
                    var snapshot = items.ToArray();
                    if (snapshot.Length == 0 && args.Length < 2)
                        throw new InvalidDataException("空数组缺少初始值");
                    object acc = args.Length < 2 ? snapshot[0] : args[1];
                    for (int j = args.Length < 2 ? 1 : 0; j < snapshot.Length; j++)
                    {
                        Tick();
                        acc = Call((Function)args[0], [acc, snapshot[j], (double)j, items]);
                    }
                    return acc;
                }
            case "map":
            case "filter":
            case "some":
            case "every":
            case "find":
                {
                    List<object> result = [];
                    int i = 0;
                    foreach (var item in items.ToArray())
                    {
                        Tick();
                        var callbackValue = Call((Function)args[0], [item, (double)i++, items]);
                        if (name == "map")
                            result.Add(callbackValue);
                        if (name == "filter" && Truth(callbackValue))
                            result.Add(item);
                        if (name == "find" && Truth(callbackValue))
                            return item;
                        if (name == "some" && Truth(callbackValue))
                            return true;
                        if (name == "every" && !Truth(callbackValue))
                            return false;
                    }
                    return name switch
                    {
                        "some" => false,
                        "every" => true,
                        "find" => Undefined,
                        _ => result
                    };
                }
            case "forEach":
                {
                    int i = 0;
                    foreach (var item in items.ToArray())
                    {
                        Tick();
                        Call((Function)args[0], [item, (double)i++, items]);
                    }
                    return "";
                }
            default:
                return ArrayExtra(items, name, args);
        }
    }
    object ClassMember(Node n, string key, object[] args)
    {
        var words = n["class"].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        string name = Text(args[0]);
        bool exists = words.Contains(name);
        if (key == "contains")
            return exists;
        bool set = key switch
        {
            "toggle" => args.Length > 1 ? Truth(args[1]) : !exists,
            "add" => true,
            "remove" => false,
            _ => throw new InvalidDataException("classList")
        };
        if (set && !exists)
            words.Add(name);
        if (!set)
            words.RemoveAll(x => x == name);
        n.Attr["class"] = Limited(string.Join(" ", words));
        LayoutDirty = true;
        return set;
    }
}
