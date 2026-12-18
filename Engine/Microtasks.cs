namespace Kit;

// All jobs run on the interpreter's thread. Neither promises nor callbacks
// get a fresh instruction budget at the end of a script or event.
public sealed partial class Script
{
    readonly Queue<Action> microtasks = [];
    sealed class Future
    {
        public bool Settled, Rejected;
        public object Value = Undefined;
        public List<Action> Reactions = [];
    }
    sealed record Resolver(Action<object> Set);
    void Enqueue(Action job)
    {
        if (microtasks.Count >= 1024)
            throw new InvalidDataException("微任务队列超限");
        microtasks.Enqueue(job);
    }
    void Drain()
    {
        int count = 0;
        try
        {
            while (microtasks.TryDequeue(out var task))
            {
                Tick();
                if (++count > 1024)
                    throw new InvalidDataException("微任务超限");
                task();
            }
        }
        finally { microtasks.Clear(); }
    }
    void Await(Future pending, Action job)
    {
        if (pending.Settled)
            Enqueue(job);
        else if (pending.Reactions.Count < 1024)
            pending.Reactions.Add(job);
        else
            throw new InvalidDataException("回调数量超限");
    }
    void Settle(Future f, object result, bool reject = false)
    {
        if (f.Settled)
            return;
        if (!reject && result is Future other)
        {
            if (other == f)
            {
                Settle(f, "Promise cycle", true);
                return;
            }
            Await(other, () => Settle(f, other.Value, other.Rejected));
            return;
        }
        f.Value = result;
        f.Settled = true;
        f.Rejected = reject;
        foreach (var job in f.Reactions)
            Enqueue(job);
        f.Reactions.Clear();
    }
    Future Promise(string action, object[] args)
    {
        var value = args.FirstOrDefault() ?? Undefined;
        var f = new Future();
        switch (action)
        {
            case "resolve":
                if (value is Future promise)
                    return promise;
                Settle(f, value);
                break;
            case "reject":
                Settle(f, value, true);
                break;
            case "new":
                bool done = false;
                Resolver Finish(bool reject) => new(v => { if (done) return; done = true; Settle(f, v, reject); });
                int previous = depth;
                try
                {
                    Call((Function)value, [Finish(false), Finish(true)]);
                }
                catch (Thrown error) { depth = previous; if (!done) Settle(f, error.Value, true); }
                break;
            case "all":
                var items = ((List<object>)value).ToList();
                int left = items.Count;
                if (left == 0)
                    Settle(f, items);
                for (int i = 0; i < items.Count; i++)
                {
                    int index = i;
                    var entry = Promise("resolve", [items[i]]);
                    Await(entry, () =>
                    {
                        if (entry.Rejected)
                            Settle(f, entry.Value, true);
                        else
                        {
                            items[index] = entry.Value;
                            if (--left == 0)
                                Settle(f, items);
                        }
                    });
                }
                break;
            default:
                throw new InvalidDataException("不支持的 Promise 操作");
        }
        return f;
    }
    sealed class Thrown(object value) : Exception("脚本抛出异常")
    {
        public object Value = value;
    }
    Future Chain(Future source, string method, object[] args)
    {
        if (method is not ("then" or "catch" or "finally"))
            throw new InvalidDataException("Promise 方法");
        var next = new Future();
        Await(source, () =>
        {
            int previous = depth;
            try
            {
                var callback = method == "finally" ? args.FirstOrDefault() :
                    method == "catch" ? (source.Rejected ? args.FirstOrDefault() : null) : args.ElementAtOrDefault(source.Rejected ? 1 : 0);
                if (callback is not Function fn)
                {
                    Settle(next, source.Value, source.Rejected);
                    return;
                }
                if (method == "finally")
                {
                    var final = Promise("resolve", [Call(fn, [])]);
                    Await(final, () => { if (final.Rejected) Settle(next, final.Value, true); else Settle(next, source.Value, source.Rejected); });
                }
                else
                    Settle(next, Call(fn, [source.Value]));
            }
            catch (Thrown error) { depth = previous; Settle(next, error.Value, true); }
        });
        return next;
    }
}
