namespace Kit;

public sealed partial class Script
{
    sealed class Event(Node target, string kind)
    {
        public Node Target = target, Current = target;
        public string Kind = kind;
        public bool Stopped, Prevented, Immediate;
        public object Member(string key)
        {
            switch (key)
            {
                case "target":
                    return Target;
                case "currentTarget":
                    return Current;
                case "type":
                    return Kind;
                case "defaultPrevented":
                    return Prevented;
                case "preventDefault":
                    Prevented = true;
                    break;
                case "stopPropagation":
                    Stopped = true;
                    break;
                case "stopImmediatePropagation":
                    Immediate = Stopped = true;
                    break;
                default:
                    throw new InvalidDataException("不支持的事件成员");
            }
            return Undefined;
        }
    }
    public bool Prevented
    {
        get; private set;
    }
    readonly HashSet<(Node, string, Function)> once = [];
    public bool Fire(Node target, string kind = "click")
    {
        budget = 40000;
        depth = 0;
        Prevented = false;
        bool handled = false;
        if (target.Tag == "#" && target.Parent != null)
            target = target.Parent;
        var ev = new Event(target, kind);
        // Freeze the path before running code that may detach the target.
        List<Node> path = [];
        for (Node? p = target; p != null; p = p.Parent)
            path.Add(p);
        foreach (var current in path)
        {
            ev.Current = current;
            if (handlers.TryGetValue((current, kind), out var listeners))
                foreach (var fn in listeners.ToArray())
                {
                    if (!listeners.Contains(fn))
                        continue;
                    if (once.Remove((current, kind, fn)))
                        listeners.Remove(fn);
                    handled = true;
                    Call(fn, [ev]);
                    if (ev.Immediate)
                        break;
                }
            if (!ev.Immediate && current["on" + kind] is { Length: > 0 } code)
            {
                handled = true;
                var scope = new Scope(global) { ["event"] = ev, ["this"] = current };
                if (new Parser(this, Lex(code), scope).Execute() is false)
                    ev.Prevented = true;
            }
            if (ev.Stopped || kind is "toggle" or "load" or "focus" or "blur")
                break;
        }
        Prevented = ev.Prevented;
        Drain();
        return handled;
    }
}
