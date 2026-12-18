using System.Diagnostics;
using System.Text.RegularExpressions;
using Jint;
using Jint.Native;

namespace Kit;

// A document owns one runtime. Script workers host exactly one document at a time.
public sealed class JsRuntime : IDisposable
{
    static readonly object Gate = new();
    public static JsRuntime? Current { get; private set; }
    readonly Engine engine;
    readonly Window window;
    readonly Document document;
    readonly JsValue wrap, makeEvent, resizeMedia, flushMutations;
    record Listener(JsValue Callback, bool Capture, bool Once);
    readonly Dictionary<(Node, string), List<Listener>> listeners = [];
    readonly List<string> console = [];
    readonly List<string> errors = [];
    readonly Dictionary<JsValue, JsValue> rejected = [];
    record TimerJob(JsValue Callback, double Due, double Interval, bool Frame);
    readonly Dictionary<int, TimerJob> timers = [];
    double now;
    int nextTimer;
    readonly bool online;
    int nextRequest;
    readonly Dictionary<int, (JsValue resolve, JsValue reject)> requests = [];
    internal readonly List<Request> Outbox = [];
    readonly JsValue makeResponse;
    readonly string address;
    int executionDepth;
    readonly struct ExecutionScope(JsRuntime runtime) : IDisposable
    {
        public void Dispose() => runtime.executionDepth--;
    }
    ExecutionScope EnterExecution()
    {
        if (executionDepth++ == 0)
        {
            engine.Constraints.Find<Jint.Constraints.MemoryLimitConstraint>()?.Reset();
            engine.Constraints.Find<Jint.Constraints.MaxStatementsConstraint>()?.Reset();
        }
        return new ExecutionScope(this);
    }
    bool Request(string url, string method, string headers, string? body, string credentials, JsValue resolve, JsValue reject)
    {
        if (!online || url.Length > 4096 || nextRequest == int.MaxValue || requests.Count >= 64) return false;
        int id = ++nextRequest;
        requests[id] = (resolve, reject);
        Outbox.Add(new(id, url, method, headers, body, credentials));
        return true;
    }
    internal void Receive(Reply reply)
    {
        if (!requests.Remove(reply.Id, out var callbacks)) return;
        using var scope = EnterExecution();
        try
        {
            if (reply.Status == 0) engine.Invoke(callbacks.reject, "Network error");
            else engine.Invoke(callbacks.resolve, engine.Invoke(makeResponse, reply.Url, reply.Status, reply.Body, reply.ContentType,
                System.Text.Json.JsonSerializer.Serialize(reply.Headers ?? [])));
            Checkpoint();
        }
        catch (Exception ex) { errors.Add(ex.Message); }
    }
    internal Dictionary<string, string>? DrainStorage() => window.DrainStorage();
    internal List<string> DrainCookies() => document.DrainCookies();
    public bool Scheduled => timers.Count != 0 || requests.Count != 0;
    public void SyncTime(double time) => now = Math.Max(now, time);
    int Schedule(JsValue callback, double delay, bool repeat, bool frame)
    {
        if (!callback.IsObject() || timers.Count >= 128) throw new InvalidOperationException("定时器无效或过多");
        delay = double.IsFinite(delay) ? Math.Clamp(delay, repeat ? 16 : 0, 86400000) : 0;
        int id = ++nextTimer;
        timers[id] = new(callback, now + delay, repeat ? Math.Max(16, delay) : 0, frame);
        return id;
    }
    public bool Advance(double time)
    {
        SyncTime(time);
        bool ran = false;
        int processed = 0;
        var slice = Stopwatch.StartNew();
        foreach (var id in timers.Where(p => p.Value.Due <= now).OrderBy(p => p.Value.Due).Take(32).Select(p => p.Key).ToArray())
        {
            // Leave the remaining callbacks for the next turn. A single callback
            // still has its own execution limit, but a large timer batch must
            // not exhaust the parent process's deadline for one IPC exchange.
            if (processed != 0 && slice.ElapsedMilliseconds >= 500) break;
            if (!timers.Remove(id, out var job)) continue;
            processed++;
            if (job.Interval > 0) timers[id] = job with { Due = now + job.Interval };
            try { using var scope = EnterExecution(); engine.Invoke(job.Callback, job.Frame ? new object[] { now } : []); Checkpoint(); ran = true; }
            catch (Exception ex) { errors.Add(ex.Message); }
        }
        return ran;
    }
    public bool Dirty { get; private set; }
    public List<string> DrainConsole() { var copy = new List<string>(console); console.Clear(); return copy; }
    public List<string> DrainErrors() { var copy = new List<string>(errors); errors.Clear(); return copy; }
    public void ResetDirty() => Dirty = false;

    public static JsRuntime Create(Node root, bool online = false, string? url = null,
        Dictionary<string, string>? styles = null, float width = 1024, float height = 768,
        Dictionary<string, string>? modules = null, string cookies = "", Dictionary<string, string>? storage = null)
    {
        lock (Gate)
        {
            if (Current != null) throw new InvalidOperationException("已有活动的 JS 运行时");
            return Current = new JsRuntime(root, online, url, styles, width, height, modules, cookies, storage);
        }
    }

    JsRuntime(Node root, bool online, string? url, Dictionary<string, string>? styles, float width, float height,
        Dictionary<string, string>? modules, string cookies, Dictionary<string, string>? storage)
    {
        this.online = online;
        address = url ?? "about:blank";
        document = new Document(root, () => Dirty = true, Listen, styles, width, height, cookies, online);
        window = new Window(message =>
        {
            Debug.WriteLine(message);
            if (console.Count < 100) console.Add(message);
        }, Schedule, id => timers.Remove(id), Request, url ?? "about:blank", width, height, storage);
        engine = new Engine(options =>
        {
            options.EnableModules(new PageModuleLoader(modules ?? []));
            options.MaxStatements(1000000);
            options.TimeoutInterval(TimeSpan.FromSeconds(5));
            // Jint counts allocations, including transient AST objects. The
            // Windows worker separately limits the process working memory.
            options.LimitMemory(4_000_000_000);
            options.Constraints.MaxExecutionStackCount = 128;
        });
        engine.Advanced.PromiseRejectionTracker += (_, e) =>
        {
            if (e.Operation == Jint.Native.Promise.PromiseRejectionOperation.Handle) rejected.Remove(e.Promise);
            else if (rejected.Count < 32) rejected[e.Promise] = e.Value ?? JsValue.Undefined;
        };
        // No AllowClr. Only the two narrow host bridges are supplied.
        engine.SetValue("document", document);
        engine.SetValue("window", window);
        var api = engine.Evaluate(Bootstrap).AsObject();
        wrap = api.Get("wrap");
        makeEvent = api.Get("event");
        makeResponse = api.Get("response");
        resizeMedia = api.Get("resizeMedia");
        flushMutations = api.Get("flushMutations");
    }

    void Checkpoint()
    {
        engine.Advanced.ProcessTasks();
        for (int i = 0; i < 8 && document.HasMutations; i++)
        {
            engine.Invoke(flushMutations);
            engine.Advanced.ProcessTasks();
        }
        foreach (var reason in rejected.Values.ToArray())
        {
            try { if (errors.Count < 64) errors.Add("未处理的 Promise 拒绝 " + reason); }
            catch { if (errors.Count < 64) errors.Add("未处理的 Promise 拒绝"); }
        }
        rejected.Clear();
    }

    public void Resize(Node root, float width, float height)
    {
        using var scope = EnterExecution();
        window.SetViewport(width, height);
        document.SetViewport(width, height);
        try
        {
            engine.Invoke(resizeMedia, width, height);
            Fire(root, "resize");
            Checkpoint();
        }
        catch (Exception ex) { errors.Add(ex.Message); }
    }

    void Listen(int id, string type, JsValue callback, int flags)
    {
        if (type.Length > 64 || !callback.IsObject()) return;
        bool remove = (flags & 4) != 0, capture = (flags & 1) != 0, once = (flags & 2) != 0;
        var key = (document.NodeFor(id), type);
        if (!listeners.TryGetValue(key, out var list))
        {
            if (remove) return;
            listeners[key] = list = [];
        }
        bool Matches(Listener l) => l.Capture == capture && l.Callback.Equals(callback);
        if (remove) list.RemoveAll(Matches);
        else if (!list.Any(Matches))
        {
            if (list.Count >= 128 || listeners.Count >= 4096) throw new InvalidOperationException("事件监听器过多");
            list.Add(new(callback, capture, once));
        }
    }

    public void Run(string code)
    {
        if (code.Length > 1048576) throw new InvalidDataException("脚本过长");
        using var scope = EnterExecution();
        engine.Execute(code);
        Checkpoint();
    }

    public void RunScripts(Node root, IReadOnlyDictionary<Node, string>? files = null)
    {
        var nodes = Page.ScriptNodes(root);
        for (int i = 0; i < nodes.Length; i++)
        {
            var n = nodes[i];
            if (n["type"].Equals("module", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var scope = EnterExecution();
                    var uri = Page.ModuleAddress(new Uri(address), n, i);
                    engine.Modules.Import(uri.AbsoluteUri);
                    Checkpoint();
                }
                catch (Exception ex) { errors.Add("模块 " + ex.Message); }
                continue;
            }
            string? code = n.Attr.ContainsKey("src") ? files?.GetValueOrDefault(n) : n.Content;
            if (code == null) continue;
            engine.SetValue("__currentScriptId", document.IdFor(n));
            try { Run(code); }
            catch (Exception ex)
            {
                string trace = ex is Jint.Runtime.JavaScriptException js ? js.JavaScriptStackTrace ?? "" : "";
                errors.Add(ex.Message + (trace.Length > 0 ? " " + trace[..Math.Min(trace.Length, 500)] : ""));
            }
            finally { engine.SetValue("__currentScriptId", 0); }
        }
        Fire(root, "DOMContentLoaded");
        Fire(root, "load");
    }

    internal void ImageReady(Node node, string source, int width, int height) => document.ImageReady(node, source, width, height);

    public bool Prevented { get; private set; }
    public bool Fire(Node target, string kind, JsValue? supplied = null)
    {
        using var scope = EnterExecution();
        Prevented = false;
        if (target.Tag == "#" && target.Parent != null) target = target.Parent;
        int id = document.IdFor(target);
        var ev = supplied ?? engine.Invoke(makeEvent, id, kind);
        ev.AsObject().Set("target", engine.Invoke(wrap, id));
        List<Node> path = [];
        for (Node? p = target; p != null; p = p.Parent) path.Add(p);
        bool handled = false;
        bool Invoke(Node node, bool capture, int phase)
        {
            listeners.TryGetValue((node, kind), out var list);
            var current = engine.Invoke(wrap, document.IdFor(node));
            var obj = ev.AsObject();
            obj.Set("currentTarget", current);
            obj.Set("eventPhase", phase);
            if (list != null)
                foreach (var listener in list.Where(l => l.Capture == capture).ToArray())
                {
                    if (!list.Contains(listener)) continue;
                    if (listener.Once) list.Remove(listener);
                    handled = true;
                    try { engine.Invoke(listener.Callback, current, new[] { ev }); }
                    catch (Exception ex) { errors.Add(ex.Message); }
                    if (obj.Get("_immediate").AsBoolean()) break;
                }
            if (!capture && !obj.Get("_immediate").AsBoolean() &&
                node["on" + kind] is { Length: > 0 } code && code.Length <= 16384)
            {
                handled = true;
                try
                {
                    var handler = engine.Evaluate("(function(event){\n" + code + "\n})");
                    var result = engine.Invoke(handler, current, new[] { ev });
                    if (result.IsBoolean() && !result.AsBoolean())
                        obj.Set("defaultPrevented", true);
                }
                catch (Exception ex) { errors.Add(ex.Message); }
            }
            return obj.Get("_stopped").AsBoolean();
        }
        bool stopped = false;
        for (int i = path.Count - 1; i > 0 && !stopped; i--)
            stopped = Invoke(path[i], true, 1);
        if (!stopped)
        {
            stopped = Invoke(target, true, 2);
            if (!ev.AsObject().Get("_immediate").AsBoolean())
                stopped = Invoke(target, false, 2) || stopped;
        }
        bool bubbles = supplied != null ? ev.AsObject().Get("bubbles").AsBoolean() : kind is not ("load" or "focus" or "blur" or "toggle");
        for (int i = 1; bubbles && i < path.Count && !stopped; i++)
            stopped = Invoke(path[i], false, 3);
        Prevented = ev.AsObject().Get("defaultPrevented").AsBoolean();
        ev.AsObject().Set("currentTarget", JsValue.Null);
        ev.AsObject().Set("eventPhase", 0);
        Checkpoint();
        return handled;
    }

    public void Dispose()
    {
        lock (Gate) { if (Current == this) Current = null; }
        listeners.Clear();
        timers.Clear();
        requests.Clear();
        Outbox.Clear();
    }

    const string Bootstrap = """
    (function(doc, win) {
      const wrappers = new Map();
      const rootId = doc.root();
      function select(id, selector, all) {
        selector = String(selector);
        if (!doc.validSelector(selector)) throw new SyntaxError('Invalid selector');
        return all ? JSON.parse(doc.queryAll(id, selector)).map(wrap) : wrap(doc.query(id, selector));
      }
      function flags(options, remove) {
        const capture = typeof options === 'boolean' ? options : !!options?.capture;
        return (capture ? 1 : 0) | (!remove && options?.once ? 2 : 0) | (remove ? 4 : 0);
      }
      function on(id, type, fn, options, remove) {
        doc.listen(id, String(type), fn, flags(options, remove));
      }
      const kebab = key => {
        key = String(key);
        if (key.startsWith('--')) return key;
        key = key.replace(/[A-Z]/g, x => '-' + x.toLowerCase());
        return key.startsWith('webkit-') || key.startsWith('ms-') ? '-' + key : key;
      };
      class Node {}
      Object.assign(Node, { ELEMENT_NODE: 1, TEXT_NODE: 3, DOCUMENT_NODE: 9, DOCUMENT_FRAGMENT_NODE: 11 });
      class Element extends Node {}
      class HTMLElement extends Element {}
      class SVGElement extends Element {}
      const elementTypes = new Map();
      function elementType(tag, ns) {
        if (ns === 'http://www.w3.org/2000/svg') return SVGElement;
        if (ns === 'http://www.w3.org/1998/Math/MathML') return Element;
        if (!elementTypes.has(tag)) {
          const name = 'HTML' + (tag === 'div' ? 'Div' : tag === 'img' ? 'Image' :
            tag.charAt(0).toUpperCase() + tag.slice(1)) + 'Element';
          const type = { [name]: class extends HTMLElement {} }[name];
          elementTypes.set(tag, type);
          if (!(name in globalThis)) globalThis[name] = type;
        }
        return elementTypes.get(tag);
      }
      Object.assign(globalThis, { Node, Element, HTMLElement, SVGElement });
      function wrap(id) {
        if (!id) return null;
        if (id === rootId) return document;
        if (wrappers.has(id)) return wrappers.get(id);
        const style = new Proxy({
          setProperty: (key, value, priority = '') => doc.styleSet(id, String(key), String(value), String(priority)),
          getPropertyValue: key => doc.styleGet(id, String(key)),
          removeProperty: key => { const old = doc.styleGet(id, String(key)); doc.styleSet(id, String(key), '', ''); return old; }
        }, {
          get(obj, key) {
            if (key in obj) return obj[key];
            if (key === 'cssText') return doc.styleText(id);
            return typeof key === 'string' ? doc.styleGet(id, kebab(key)) : undefined;
          },
          set(obj, key, value) {
            if (typeof key === 'symbol') { obj[key] = value; return true; }
            if (key === 'cssText') doc.setStyleText(id, String(value));
            else doc.styleSet(id, kebab(key), String(value), '');
            return true;
          }
        });
        function tokens() { return doc.getAttribute(id, 'class').split(/\s+/).filter(Boolean); }
        function token(t) {
          t = String(t);
          if (!t || /\s/.test(t)) throw new Error('Invalid class token');
          return t;
        }
        let canvasContext = null;
        function context2d() {
          if (doc.tagName(id) !== 'canvas') return null;
          if (canvasContext) return canvasContext;
          const ctx = {};
          for (const method of ['translate','rotate','scale','resetTransform','fillRect','strokeRect','clearRect',
              'fillText','beginPath','moveTo','lineTo','quadraticCurveTo','bezierCurveTo','closePath','arc',
              'stroke','fill','save','restore'])
            ctx[method] = (...args) => doc.canvasCall(id, method, JSON.stringify(args));
          for (const key of ['fillStyle','strokeStyle','lineWidth','globalAlpha','font'])
            Object.defineProperty(ctx, key, { get: () => key === 'lineWidth' || key === 'globalAlpha' ? Number(doc.canvasGet(id, key)) : doc.canvasGet(id, key),
              set: value => doc.canvasSet(id, key, String(value)) });
          return canvasContext = ctx;
        }
        const classList = {
          contains: t => tokens().includes(token(t)),
          add: (...args) => doc.setAttribute(id, 'class', [...new Set([...tokens(), ...args.map(token)])].join(' ')),
          remove: (...args) => { const remove = args.map(token); doc.setAttribute(id, 'class', tokens().filter(t => !remove.includes(t)).join(' ')); },
          toggle: (t, force) => {
            t = token(t); const has = tokens().includes(t), want = force === undefined ? !has : !!force;
            if (want && !has) classList.add(t); else if (!want && has) classList.remove(t);
            return want;
          }
        };
        let clickHandler = null, loadHandler = null, errorHandler = null;
        const element = {
          get style() { return style; },
          getContext: type => type === '2d' ? context2d() : null,
          get classList() { return classList; },
          get relList() {
            const values = () => doc.getAttribute(id, 'rel').split(/\s+/).filter(Boolean);
            return { contains: t => values().includes(token(t)),
              supports: t => ['stylesheet','modulepreload','preload','icon','canonical','alternate','dns-prefetch','preconnect'].includes(String(t).toLowerCase()),
              add: (...ts) => doc.setAttribute(id, 'rel', [...new Set([...values(), ...ts.map(token)])].join(' ')),
              remove: (...ts) => doc.setAttribute(id, 'rel', values().filter(t => !ts.map(token).includes(t)).join(' ')),
              get value() { return values().join(' '); }, toString() { return this.value; } };
          },
          get className() { return doc.getAttribute(id, 'class'); },
          set className(v) { doc.setAttribute(id, 'class', String(v)); },
          get onclick() { return clickHandler; },
          set onclick(fn) {
            if (clickHandler) on(id, 'click', clickHandler, false, true);
            clickHandler = typeof fn === 'function' ? fn : null;
            if (clickHandler) on(id, 'click', clickHandler, false, false);
          },
          get onload() { return loadHandler; },
          set onload(fn) {
            if (loadHandler) on(id, 'load', loadHandler, false, true);
            loadHandler = typeof fn === 'function' ? fn : null;
            if (loadHandler) on(id, 'load', loadHandler, false, false);
          },
          get onerror() { return errorHandler; },
          set onerror(fn) {
            if (errorHandler) on(id, 'error', errorHandler, false, true);
            errorHandler = typeof fn === 'function' ? fn : null;
            if (errorHandler) on(id, 'error', errorHandler, false, false);
          },
          get naturalWidth() { return doc.imageWidth(id); },
          get naturalHeight() { return doc.imageHeight(id); },
          get complete() { return doc.getAttribute(id, 'src') === '' || doc.imageWidth(id) > 0; },
          get currentSrc() { const current = doc.imageCurrent(id); return current ? win.resolve(current, '') : ''; },
          get src() { return win.resolve(doc.getAttribute(id, 'src'), ''); },
          set src(v) { doc.setAttribute(id, 'src', String(v)); },
          get href() { return win.resolve(doc.getAttribute(id, 'href'), ''); },
          set href(v) { doc.setAttribute(id, 'href', String(v)); },
          get rel() { return doc.getAttribute(id, 'rel'); },
          set rel(v) { doc.setAttribute(id, 'rel', String(v)); },
          get type() { return doc.getAttribute(id, 'type'); },
          set type(v) { doc.setAttribute(id, 'type', String(v)); },
          get id() { return doc.getAttribute(id, 'id'); },
          set id(v) { doc.setAttribute(id, 'id', String(v)); },
          get tagName() { return doc.elementName(id); },
          get namespaceURI() { return doc.namespaceURI(id); },
          get nodeName() { return doc.nodeName(id); },
          get nodeType() { return doc.nodeType(id); },
          get ownerDocument() { return document; },
          get parentNode() { return wrap(doc.parentNode(id)); },
          get childNodes() { return JSON.parse(doc.childNodes(id)).map(wrap); },
          get firstChild() { return wrap(doc.edgeChild(id, false, false)); },
          get lastChild() { return wrap(doc.edgeChild(id, true, false)); },
          get lastElementChild() { return wrap(doc.edgeChild(id, true, true)); },
          get nextSibling() { return wrap(doc.sibling(id, true, false)); },
          get previousSibling() { return wrap(doc.sibling(id, false, false)); },
          get nextElementSibling() { return wrap(doc.sibling(id, true, true)); },
          get previousElementSibling() { return wrap(doc.sibling(id, false, true)); },
          getBoundingClientRect() {
            const r = JSON.parse(doc.rect(id));
            return { ...r, toJSON() { return r; } };
          },
          getClientRects() { const r = this.getBoundingClientRect(); return r.width || r.height ? [r] : []; },
          get offsetWidth() { return Math.round(this.getBoundingClientRect().width); },
          get offsetHeight() { return Math.round(this.getBoundingClientRect().height); },
          get clientWidth() { return this.offsetWidth; },
          get clientHeight() { return this.offsetHeight; },
          get childElementCount() { return this.children.length; },
          hasChildNodes: () => doc.edgeChild(id, false, false) !== 0,
          get nodeValue() { return doc.nodeValue(id); },
          set nodeValue(v) { doc.setNodeValue(id, v == null ? '' : String(v)); },
          get data() { return doc.nodeValue(id); },
          set data(v) { doc.setNodeValue(id, String(v)); },
          get firstElementChild() { return this.children[0] || null; },
          get parentElement() { return wrap(doc.parent(id)); },
          get dataset() { return new Proxy({}, {
            get: (_, key) => typeof key === 'string' ? doc.getAttribute(id, 'data-' + kebab(key)) : undefined,
            set: (_, key, value) => { doc.setAttribute(id, 'data-' + kebab(key), String(value)); return true; }
          }); },
          get value() { return doc.getAttribute(id, 'value'); },
          set value(v) { doc.setAttribute(id, 'value', String(v)); },
          get children() { return JSON.parse(doc.children(id)).map(wrap); },
          get content() { return doc.tagName(id) === 'template' ? wrap(doc.templateContent(id)) : undefined; },
          get outerHTML() { return doc.outerGet(id); },
          set outerHTML(v) { doc.outerSet(id, String(v)); },
          get innerHTML() { return doc.htmlGet(id); },
          set innerHTML(v) { doc.htmlSet(id, String(v)); },
          get textContent() { return doc.textGet(id); },
          set textContent(v) { doc.textSet(id, String(v)); },
          insertBefore(child, before) {
            if (!child || !ids.has(child) || before != null && !ids.has(before)) throw new TypeError('Expected a node');
            doc.insertBefore(id, ids.get(child), before == null ? 0 : ids.get(before)); return child;
          },
          removeChild(child) {
            if (!child || !ids.has(child)) throw new TypeError('Expected a node');
            doc.removeChild(id, ids.get(child)); return child;
          },
          cloneNode: deep => wrap(doc.cloneNode(id, !!deep)),
          append(...items) {
            for (const item of items) doc.appendChild(id, ids.has(item) ? ids.get(item) : doc.createText(String(item)));
          },
          prepend(...items) {
            const before = doc.edgeChild(id, false, false);
            for (const item of items) doc.insertBefore(id, ids.has(item) ? ids.get(item) : doc.createText(String(item)), before);
          },
          replaceChildren(...items) {
            const children = items.map(item => ids.has(item) ? ids.get(item) : doc.createText(String(item)));
            doc.clearChildren(id);
            for (const child of children) doc.appendChild(id, child);
          },
          contains: child => !!child && ids.has(child) && doc.contains(id, ids.get(child)),
          appendChild(child) {
            if (!child || !ids.has(child)) throw new TypeError('Expected an element');
            doc.appendChild(id, ids.get(child)); return child;
          },
          getAttribute: key => doc.hasAttribute(id, String(key)) ? doc.getAttribute(id, String(key)) : null,
          hasAttribute: key => doc.hasAttribute(id, String(key)),
          getAttributeNames: () => JSON.parse(doc.attributeNames(id)),
          setAttribute: (key, value) => doc.setAttribute(id, String(key), String(value)),
          removeAttribute: key => doc.removeAttribute(id, String(key)),
          remove: () => doc.remove(id),
          matches: selector => {
            selector = String(selector); if (!doc.validSelector(selector)) throw new SyntaxError('Invalid selector');
            return doc.matches(id, selector);
          },
          closest: selector => {
            selector = String(selector); if (!doc.validSelector(selector)) throw new SyntaxError('Invalid selector');
            return wrap(doc.closest(id, selector));
          },
          dispatchEvent: event => doc.dispatch(id, event),
          addEventListener: (type, fn, options) => on(id, type, fn, options, false),
          removeEventListener: (type, fn, options) => on(id, type, fn, options, true),
          querySelector: selector => select(id, selector, false),
          querySelectorAll: selector => select(id, selector, true),
          getElementsByTagName: tag => JSON.parse(doc.byTag(id, String(tag))).map(wrap),
          getElementsByClassName: names => JSON.parse(doc.byClass(id, String(names))).map(wrap)
        };
        const tag = doc.tagName(id), ns = doc.namespaceURI(id);
        const type = tag.startsWith('#') ? Node : elementType(tag, ns);
        Object.setPrototypeOf(element, type.prototype);
        const tagName = tag === '#' ? 'Text' : tag === '#comment' ? 'Comment' :
          tag === '#fragment' ? 'DocumentFragment' : ns === 'http://www.w3.org/2000/svg' ? 'SVGElement' : type.name;
        Object.defineProperty(element, Symbol.toStringTag, { value: tagName, configurable: true });
        wrappers.set(id, element); ids.set(element, id); return element;
      }
      const ids = new WeakMap();
      const document = {
        getElementById: id => wrap(doc.getElementById(String(id))),
        createElement: tag => wrap(doc.createElement(String(tag))),
        createElementNS: (ns, tag) => wrap(doc.createElementNS(ns == null ? '' : String(ns), String(tag))),
        createTextNode: value => wrap(doc.createText(String(value))),
        createComment: value => wrap(doc.createComment(String(value))),
        createEvent: type => {
          if (!['event','events','htmlevents','mouseevent','mouseevents','customevent','uievent','uievents','keyboardevent'].includes(String(type).toLowerCase()))
            throw new Error('Unsupported event interface');
          return new Event('');
        },
        createDocumentFragment: () => wrap(doc.createFragment()),
        importNode: (node, deep = false) => {
          if (!node || !ids.has(node)) throw new TypeError('Expected a node');
          return wrap(doc.cloneNode(ids.get(node), !!deep));
        },
        querySelector: selector => select(0, selector, false),
        querySelectorAll: selector => select(0, selector, true),
        getElementsByTagName: tag => JSON.parse(doc.byTag(0, String(tag))).map(wrap),
        getElementsByClassName: names => JSON.parse(doc.byClass(0, String(names))).map(wrap),
        dispatchEvent: event => doc.dispatch(rootId, event),
        get cookie() { return doc.cookieGet(); },
        set cookie(value) { doc.cookieSet(String(value)); },
        get currentScript() { return wrap(globalThis.__currentScriptId || 0); },
        get URL() { return globalThis.location.href; },
        get baseURI() { return globalThis.location.href; },
        get domain() { return globalThis.location.hostname; },
        get referrer() { return ''; },
        get defaultView() { return globalThis; },
        get location() { return globalThis.location; },
        get readyState() { return 'complete'; },
        get nodeType() { return 9; },
        get nodeName() { return '#document'; },
        get parentNode() { return null; },
        get childNodes() { return JSON.parse(doc.childNodes(rootId)).map(wrap); },
        get head() { return wrap(doc.head()); },
        get body() { return wrap(doc.body()); },
        getElementsByName: name => JSON.parse(doc.byName(String(name))).map(wrap),
        get documentElement() { return wrap(doc.documentElement()); },
        addEventListener: (type, fn, options) => on(rootId, type, fn, options, false),
        removeEventListener: (type, fn, options) => on(rootId, type, fn, options, true)
      };
      globalThis.innerWidth = win.width();
      globalThis.innerHeight = win.height();
      globalThis.location = JSON.parse(win.location());
      globalThis.URLSearchParams = class URLSearchParams {
        constructor(input = '') {
          this._pairs = [];
          if (input instanceof URLSearchParams) this._pairs = input._pairs.map(p => p.slice());
          else if (typeof input === 'string') {
            for (const part of input.replace(/^\?/, '').split('&')) if (part) {
              const at = part.indexOf('='), decode = x => { try { return decodeURIComponent(x.replace(/\+/g, ' ')); } catch { return x; } };
              this._pairs.push([decode(at < 0 ? part : part.slice(0, at)), decode(at < 0 ? '' : part.slice(at + 1))]);
            }
          } else if (input && Symbol.iterator in Object(input)) this._pairs = Array.from(input, p => [String(p[0]), String(p[1])]);
          else if (input) this._pairs = Object.entries(input).map(([k,v]) => [k,String(v)]);
        }
        append(k,v) { this._pairs.push([String(k),String(v)]); }
        get(k) { return this._pairs.find(p => p[0] === String(k))?.[1] ?? null; }
        getAll(k) { return this._pairs.filter(p => p[0] === String(k)).map(p => p[1]); }
        has(k) { return this.get(k) !== null; }
        set(k,v) { k=String(k); v=String(v); let found=false; this._pairs=this._pairs.filter(p => p[0]!==k || !found && (found=true)); const p=this._pairs.find(p => p[0]===k); if(p) p[1]=v; else this.append(k,v); }
        delete(k) { this._pairs=this._pairs.filter(p => p[0] !== String(k)); }
        sort() { this._pairs.sort((a,b) => a[0] < b[0] ? -1 : a[0] > b[0] ? 1 : 0); }
        entries() { return this._pairs[Symbol.iterator](); }
        keys() { return this._pairs.map(p=>p[0])[Symbol.iterator](); }
        values() { return this._pairs.map(p=>p[1])[Symbol.iterator](); }
        [Symbol.iterator]() { return this.entries(); }
        toString() { const enc = x => encodeURIComponent(x).replace(/%20/g,'+').replace(/[!'()~]/g,c=>'%'+c.charCodeAt(0).toString(16).toUpperCase()); return this._pairs.map(([k,v])=>enc(k)+'='+enc(v)).join('&'); }
      };
      globalThis.URL = class URL {
        constructor(input, base) {
          const parsed = win.parseUrl(String(input), base === undefined ? '' : String(base));
          if (!parsed) throw new TypeError('Invalid URL');
          Object.assign(this, JSON.parse(parsed));
          this.searchParams = new URLSearchParams(this.search);
        }
        toString() { return this.href; }
        toJSON() { return this.href; }
        static canParse(input, base) { return !!win.parseUrl(String(input), base === undefined ? '' : String(base)); }
      };
      globalThis.navigator = { userAgent: 'kittensurf/0.8.8', platform: 'Win32', language: 'zh-CN',
        languages: ['zh-CN', 'zh', 'en'], hardwareConcurrency: 4, vendor: '', onLine: true, cookieEnabled: true };
      globalThis.addEventListener = (type, fn, options) => on(rootId, type, fn, options, false);
      globalThis.removeEventListener = (type, fn, options) => on(rootId, type, fn, options, true);
      for (const type of ['load','click','focus','blur','resize']) {
        let callback = null;
        Object.defineProperty(globalThis, 'on' + type, { configurable: true, get: () => callback, set: fn => {
          if (callback) on(rootId, type, callback, false, true);
          callback = typeof fn === 'function' ? fn : null;
          if (callback) on(rootId, type, callback, false, false);
        }});
      }
      class Storage {
        constructor(persistent) { this._persistent = persistent; this._session = new Map(); }
        get length() { return this._persistent ? JSON.parse(win.storageKeys()).length : this._session.size; }
        key(index) { const keys = this._persistent ? JSON.parse(win.storageKeys()) : [...this._session.keys()]; return keys[index] ?? null; }
        getItem(key) { key=String(key); return this._persistent ? (win.storageGet(key) ?? null) : (this._session.get(key) ?? null); }
        setItem(key,value) { key=String(key); value=String(value); if(this._persistent) win.storageSet(key,value); else this._session.set(key,value); }
        removeItem(key) { key=String(key); if(this._persistent) win.storageRemove(key); else this._session.delete(key); }
        clear() { if(this._persistent) win.storageClear(); else this._session.clear(); }
      }
      const storageProxy = target => new Proxy(target, {
        get(t,k) { if(k in t || typeof k !== 'string') return typeof t[k] === 'function' ? t[k].bind(t) : t[k]; return t.getItem(k); },
        set(t,k,v) { t.setItem(k,v); return true; },
        deleteProperty(t,k) { t.removeItem(k); return true; }
      });
      globalThis.Storage = Storage;
      globalThis.localStorage = storageProxy(new Storage(true));
      globalThis.sessionStorage = storageProxy(new Storage(false));
      const mutationObservers = new Set();
      function collectMutations() {
        const records = JSON.parse(doc.takeMutations());
        for (const r of records) for (const observer of mutationObservers) {
          if (r.seq <= observer.since) continue;
          for (const [target, options] of observer.targets) {
            const id = target === document ? rootId : ids.get(target);
            if (id !== r.target && !(options.subtree && r.ancestors.includes(id))) continue;
            if (!options[r.type]) continue;
            if (r.type === 'attributes' && options.attributeFilter && !options.attributeFilter.includes(r.attributeName)) continue;
            observer.records.push({ type:r.type, target:wrap(r.target),
              addedNodes:r.added.map(wrap), removedNodes:r.removed.map(wrap),
              previousSibling:wrap(r.previousSibling), nextSibling:wrap(r.nextSibling),
              attributeName:r.attributeName, attributeNamespace:null,
              oldValue: (r.type === 'attributes' ? options.attributeOldValue : options.characterDataOldValue) ? r.oldValue : null });
            break;
          }
        }
      }
      globalThis.MutationObserver = class MutationObserver {
        constructor(callback) {
          if (typeof callback !== 'function') throw new TypeError('Expected callback');
          this.callback=callback; this.targets=new Map(); this.records=[]; this.since=doc.mutationVersion();
        }
        observe(target, options = {}) {
          if (target !== document && !ids.has(target)) throw new TypeError('Expected node');
          options = {...options};
          if (options.attributes === undefined && (options.attributeOldValue !== undefined || options.attributeFilter !== undefined)) options.attributes=true;
          if (options.characterData === undefined && options.characterDataOldValue !== undefined) options.characterData=true;
          if (!options.childList && !options.attributes && !options.characterData ||
              options.attributes === false && (options.attributeOldValue || options.attributeFilter) ||
              options.characterData === false && options.characterDataOldValue) throw new TypeError('Invalid observer options');
          if (options.attributeFilter) options.attributeFilter=Array.from(options.attributeFilter, String);
          if (this.targets.size === 0) this.since=doc.mutationVersion();
          this.targets.set(target, options); mutationObservers.add(this); doc.trackMutations(true);
        }
        disconnect() {
          this.targets.clear(); this.records=[]; mutationObservers.delete(this);
          if (!mutationObservers.size) doc.trackMutations(false);
        }
        takeRecords() { collectMutations(); const r=this.records; this.records=[]; return r; }
      };
      function flushMutations() {
        collectMutations();
        for (const observer of [...mutationObservers]) if (observer.records.length) {
          const records=observer.records; observer.records=[];
          try { observer.callback.call(observer, records, observer); } catch (error) { win.log(String(error)); }
        }
      }
      globalThis.ResizeObserver = class ResizeObserver {
        constructor(callback) { this.callback=callback; this.targets=new Map(); }
        observe(target) {
          if(this.targets.has(target)) return;
          const id=setTimeout(()=>{ if(this.targets.has(target)) this.callback([{target,contentRect:target.getBoundingClientRect()}],this); },16);
          this.targets.set(target,id);
        }
        unobserve(target) { if(this.targets.has(target)) clearTimeout(this.targets.get(target)); this.targets.delete(target); }
        disconnect() { for(const id of this.targets.values()) clearTimeout(id); this.targets.clear(); }
      };
      globalThis.history = { length: 1, state: null };
      globalThis.getComputedStyle = element => {
        if (!ids.has(element)) throw new TypeError('Expected an element');
        const id = ids.get(element);
        return new Proxy({ getPropertyValue: key => doc.computed(id, String(key)) }, {
          get: (obj, key) => key in obj ? obj[key] : typeof key === 'string' ? doc.computed(id, kebab(key)) : undefined
        });
      };
      class Headers {
        constructor(init = {}) {
          this.values = new Map();
          if (init instanceof Headers) init = init.entries();
          for (const [k,v] of Array.isArray(init) || init?.next ? init : Object.entries(init))
            this.append(k,v);
        }
        append(k,v) { k=String(k).toLowerCase(); v=String(v); this.values.set(k,this.values.has(k) ? this.values.get(k)+', '+v : v); }
        set(k,v) { this.values.set(String(k).toLowerCase(),String(v)); }
        get(k) { return this.values.get(String(k).toLowerCase()) ?? null; }
        has(k) { return this.values.has(String(k).toLowerCase()); }
        delete(k) { this.values.delete(String(k).toLowerCase()); }
        entries() { return this.values.entries(); }
        [Symbol.iterator]() { return this.entries(); }
        forEach(fn, self) { this.values.forEach((v,k)=>fn.call(self,v,k,this)); }
      }
      globalThis.Headers = Headers;
      globalThis.fetch = (url, options = {}) => new Promise((resolve, reject) => {
        const method=String(options.method || 'GET').toUpperCase(), headers=new Headers(options.headers);
        const body=options.body == null ? null : String(options.body);
        const credentials=String(options.credentials ?? 'same-origin');
        if (!['omit','same-origin','include'].includes(credentials) || options.signal?.aborted ||
            !win.request(String(url), method, JSON.stringify(Object.fromEntries(headers)), body, credentials, resolve, reject))
          reject(new TypeError('Fetch unavailable'));
      });
      globalThis.XMLHttpRequest = class XMLHttpRequest {
        constructor() {
          this.readyState=0; this.status=0; this.statusText=''; this.responseText=''; this.response=null;
          this.responseType=''; this.responseURL=''; this.timeout=0; this.withCredentials=false;
          this._events=new Map(); this._headers=new Headers(); this._generation=0;
        }
        addEventListener(type, fn) {
          if (!this._events.has(type)) this._events.set(type,new Set());
          if (typeof fn === 'function') this._events.get(type).add(fn);
        }
        removeEventListener(type, fn) { this._events.get(type)?.delete(fn); }
        dispatchEvent(e) {
          const event={...e,type:e.type,target:this,currentTarget:this};
          if (typeof this['on'+e.type] === 'function') this['on'+e.type](event);
          for (const fn of [...(this._events.get(e.type) || [])]) fn.call(this,event);
          return true;
        }
        _emit(type) { this.dispatchEvent({type}); }
        _state(n) { this.readyState=n; this._emit('readystatechange'); }
        open(method,url,async=true) {
          if (!async) throw new TypeError('Synchronous requests are unavailable');
          this._method=String(method).toUpperCase(); this._url=String(url); this._generation++;
          this._headers=new Headers(); this.status=0; this.response=null; this.responseText=''; this._state(1);
        }
        setRequestHeader(k,v) { if(this.readyState!==1 || this._sent) throw new Error('Invalid state'); this._headers.append(k,v); }
        getResponseHeader(k) { return this.readyState>=2 ? this._responseHeaders?.get(k) ?? null : null; }
        getAllResponseHeaders() { return this.readyState>=2 && this._responseHeaders ? [...this._responseHeaders].map(([k,v])=>k+': '+v+'\r\n').join('') : ''; }
        overrideMimeType(value) { this._mime=String(value); }
        abort() {
          this._generation++; this._sent=false; this.status=0;
          if (this.readyState>0 && this.readyState<4) { this._state(4); this._emit('abort'); this._emit('loadend'); }
          this.readyState=0;
        }
        send(body=null) {
          if (this.readyState!==1 || this._sent) throw new Error('Invalid state');
          this._sent=true; const generation=++this._generation; this._emit('loadstart');
          let timer=0;
          const fail=type=>{ if(generation!==this._generation) return; this._generation++;
            if(timer) clearTimeout(timer); this.status=0; this._sent=false; this._state(4); this._emit(type); this._emit('loadend'); };
          if(this.timeout>0) timer=setTimeout(()=>fail('timeout'),this.timeout);
          fetch(this._url,{method:this._method,headers:this._headers,body,credentials:this.withCredentials?'include':'same-origin'}).then(async response=>{
            const text=await response.text();
            if(generation!==this._generation) return;
            if(timer) clearTimeout(timer);
            this.status=response.status; this.responseURL=response.url; this._responseHeaders=response.headers;
            this._state(2); this.responseText=text; this._state(3);
            if(this.responseType==='json') { try { this.response=JSON.parse(text); } catch { this.response=null; } }
            else this.response=text;
            this._sent=false; this._state(4); this._emit('load'); this._emit('loadend');
          }).catch(()=>fail('error'));
        }
      };
      Object.assign(XMLHttpRequest, {UNSENT:0,OPENED:1,HEADERS_RECEIVED:2,LOADING:3,DONE:4});
      Object.assign(XMLHttpRequest.prototype, {UNSENT:0,OPENED:1,HEADERS_RECEIVED:2,LOADING:3,DONE:4});
      globalThis.setTimeout = (fn, delay = 0, ...args) => {
        if (typeof fn !== 'function') throw new TypeError('Expected function');
        return win.schedule(() => fn(...args), Number(delay), false, false);
      };
      globalThis.setInterval = (fn, delay = 0, ...args) => {
        if (typeof fn !== 'function') throw new TypeError('Expected function');
        return win.schedule(() => fn(...args), Number(delay), true, false);
      };
      globalThis.clearTimeout = globalThis.clearInterval = id => win.cancel(Number(id));
      globalThis.requestAnimationFrame = fn => {
        if (typeof fn !== 'function') throw new TypeError('Expected function');
        return win.schedule(fn, 16, false, true);
      };
      globalThis.cancelAnimationFrame = id => win.cancel(Number(id));
      globalThis.window = globalThis;
      globalThis.self = globalThis;
      globalThis.top = globalThis;
      globalThis.parent = globalThis;
      globalThis.Event = class Event {
        constructor(type, options = {}) {
          this.type = String(type); this.bubbles = !!options.bubbles; this.cancelable = !!options.cancelable;
          this.defaultPrevented = false; this.target = null; this.currentTarget = null; this.eventPhase = 0;
          this._stopped = false; this._immediate = false;
        }
        initEvent(type, bubbles=false, cancelable=false) {
          this.type=String(type); this.bubbles=!!bubbles; this.cancelable=!!cancelable;
          this.defaultPrevented=false; this._stopped=false; this._immediate=false;
        }
        initMouseEvent(type,bubbles,cancelable) { this.initEvent(type,bubbles,cancelable); }
        preventDefault() { if (this.cancelable) this.defaultPrevented = true; }
        stopPropagation() { this._stopped = true; }
        stopImmediatePropagation() { this._stopped = this._immediate = true; }
      };
      globalThis.CustomEvent = class CustomEvent extends Event {
        constructor(type, options = {}) { super(type, options); this.detail = options.detail ?? null; }
      };
      const startTime = Date.now();
      const navigationTiming = { navigationStart: startTime };
      for (const key of ['unloadEventStart','unloadEventEnd','redirectStart','redirectEnd','fetchStart',
        'domainLookupStart','domainLookupEnd','connectStart','connectEnd','secureConnectionStart',
        'requestStart','responseStart','responseEnd','domLoading','domInteractive',
        'domContentLoadedEventStart','domContentLoadedEventEnd','domComplete','loadEventStart','loadEventEnd'])
        navigationTiming[key] = 0;
      const navigationEntry = { name: location.href, entryType: 'navigation', type: 'navigate',
        startTime: 0, duration: 0, redirectCount: 0, activationStart: 0,
        toJSON() { const { toJSON, ...entry } = this; return entry; } };
      const entries = [navigationEntry];
      globalThis.performance = { timeOrigin: startTime, now: () => Date.now() - startTime,
        timing: navigationTiming, navigation: { type: 0, redirectCount: 0 },
        getEntries: () => entries.slice(),
        getEntriesByType: type => entries.filter(e => e.entryType === String(type)),
        getEntriesByName: (name, type) => entries.filter(e => e.name === String(name) && (type === undefined || e.entryType === String(type))) };
      const mediaLists = new Set();
      globalThis.matchMedia = query => {
        const media = String(query), listeners = new Set();
        const list = { media, matches: win.media(media), onchange: null,
          addListener(fn) { if (typeof fn === 'function') listeners.add(fn); },
          removeListener(fn) { listeners.delete(fn); },
          addEventListener(type, fn) { if (type === 'change' && typeof fn === 'function') listeners.add(fn); },
          removeEventListener(type, fn) { if (type === 'change') listeners.delete(fn); },
          dispatchEvent(event) { for (const fn of [...listeners]) fn.call(list, event);
            if (typeof list.onchange === 'function') list.onchange.call(list, event); return true; },
          _update() { const next = win.media(media); if (next === list.matches) return;
            list.matches = next; list.dispatchEvent({type:'change', media, matches:next, target:list, currentTarget:list}); }
        };
        if (mediaLists.size < 256) mediaLists.add(list);
        return list;
      };
      function resizeMedia(width, height) {
        globalThis.innerWidth = width; globalThis.innerHeight = height;
        for (const list of mediaLists) list._update();
      }
      globalThis.document = document;
      const consoleText = value => {
        try { return value && typeof value === 'object' && value.stack ? String(value) + '\n' + String(value.stack) : String(value); }
        catch { return '[unprintable]'; }
      };
      globalThis.console = { log: (...args) => win.log(args.map(consoleText).join(' ')),
        warn: (...args) => win.log(args.map(consoleText).join(' ')),
        error: (...args) => win.log(args.map(consoleText).join(' ')) };
      function event(id, type) {
        return { type, target: wrap(id), currentTarget: null, eventPhase: 0, defaultPrevented: false,
          _stopped: false, _immediate: false,
          preventDefault() { this.defaultPrevented = true; },
          stopPropagation() { this._stopped = true; },
          stopImmediatePropagation() { this._stopped = this._immediate = true; } };
      }
      function response(url, status, body, contentType = '', serializedHeaders = '{}') {
        let used = false;
        function consume(json) {
          if (used) return Promise.reject(new TypeError('Body already read'));
          used = true;
          try { return Promise.resolve(json ? JSON.parse(body) : body); }
          catch (error) { return Promise.reject(error); }
        }
        return { url, status, headers: new Headers(JSON.parse(serializedHeaders)), ok: status >= 200 && status < 300,
          get bodyUsed() { return used; },
          text: () => consume(false), json: () => consume(true),
          clone: () => { if (used) throw new TypeError('Body already read'); return response(url, status, body, contentType, serializedHeaders); } };
      }
      return { wrap, event, response, resizeMedia, flushMutations };
    })(document, window)
    """;
}

public sealed class Window
{
    readonly Action<string> write;
    readonly Func<JsValue, double, bool, bool, int> scheduleJob;
    readonly Action<int> cancelJob;
    readonly Func<string, string, string, string?, string, JsValue, JsValue, bool> requestJob;
    readonly string address;
    float viewportWidth, viewportHeight;
    internal void SetViewport(float width, float height) { viewportWidth = width; viewportHeight = height; }
    readonly Dictionary<string, string> storage;
    bool storageDirty;
    internal Dictionary<string, string>? DrainStorage()
    {
        if (!storageDirty) return null;
        storageDirty = false;
        return new(storage);
    }
    public string storageKeys() => System.Text.Json.JsonSerializer.Serialize(storage.Keys);
    public string? storageGet(string key) => storage.GetValueOrDefault(key);
    public void storageSet(string key, string value)
    {
        if (key.Length > 4096 || value.Length > 1048576 || storage.Count >= 256 && !storage.ContainsKey(key))
            throw new InvalidOperationException("存储空间已满");
        long size = storage.Where(p => p.Key != key).Sum(p => (long)p.Key.Length + p.Value.Length) + key.Length + value.Length;
        if (size > 1048576) throw new InvalidOperationException("存储空间已满");
        storage[key] = value; storageDirty = true;
    }
    public void storageRemove(string key) { storageDirty |= storage.Remove(key); }
    public void storageClear() { storage.Clear(); storageDirty = true; }
    public float width() => viewportWidth;
    public float height() => viewportHeight;
    public string parseUrl(string input, string basis)
    {
        if (input.Length > 4096 || basis.Length > 4096) return "";
        Uri? uri;
        if (!(basis.Length == 0 ? Uri.TryCreate(input, UriKind.Absolute, out uri) :
            Uri.TryCreate(basis, UriKind.Absolute, out var b) && Uri.TryCreate(b, input, out uri))) return "";
        return System.Text.Json.JsonSerializer.Serialize(new { href = uri!.AbsoluteUri,
            origin = uri.Scheme is "http" or "https" ? uri.GetLeftPart(UriPartial.Authority) : "null",
            protocol = uri.Scheme + ":", host = uri.Authority, hostname = uri.Host,
            port = uri.IsDefaultPort ? "" : uri.Port.ToString(), pathname = uri.AbsolutePath,
            search = uri.Query, hash = uri.Fragment });
    }
    public string resolve(string input, string basis)
    {
        if (input == "") return "";
        return Uri.TryCreate(new Uri(address), input, out var result) ? result.AbsoluteUri : input;
    }
    public bool media(string query) => Css.MediaMatches(query, viewportWidth, viewportHeight);
    internal Window(Action<string> write, Func<JsValue, double, bool, bool, int> schedule, Action<int> cancel,
        Func<string, string, string, string?, string, JsValue, JsValue, bool> request, string url, float width, float height, Dictionary<string, string>? storage)
    { this.storage = storage ?? []; this.write = write; scheduleJob = schedule; cancelJob = cancel; requestJob = request; address = url;
        viewportWidth = width; viewportHeight = height; }
    public string location()
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
            return "{}";
        string origin = uri.Scheme is "http" or "https" ? uri.GetLeftPart(UriPartial.Authority) : "null";
        return System.Text.Json.JsonSerializer.Serialize(new
        {
            href = uri.AbsoluteUri, origin, protocol = uri.Scheme + ":", host = uri.Authority,
            hostname = uri.Host, port = uri.IsDefaultPort ? "" : uri.Port.ToString(),
            pathname = uri.AbsolutePath, search = uri.Query, hash = uri.Fragment
        });
    }
    public void log(string value) => write(value.Length > 4096 ? value[..4096] : value);
    public int schedule(JsValue callback, double delay, bool repeat, bool frame) => scheduleJob(callback, delay, repeat, frame);
    public void cancel(int id) => cancelJob(id);
    public bool request(string url, string method, string headers, string? body, string credentials, JsValue resolve, JsValue reject) =>
        requestJob(url, method, headers, body, credentials, resolve, reject);
}

public sealed partial class Document
{
    readonly Node rootNode;
    readonly Action notifyDirty;
    Css? computedSheet;
    Dictionary<Node, ClipRect>? rectangles;
    readonly Dictionary<string, string> externalStyles;
    float width, height;
    internal void SetViewport(float width, float height)
    {
        this.width = width; this.height = height;
        if (computedSheet != null) { computedSheet.Viewport = width; computedSheet.ViewportHeight = height; }
        rectangles = null;
    }
    readonly bool online;
    readonly Dictionary<string, string> cookies = [];
    readonly List<string> cookieChanges = [];
    public string cookieGet() => string.Join("; ", cookies.Select(p => p.Key + "=" + p.Value));
    public void cookieSet(string value)
    {
        if (!online || value.Length > 4096 || cookieChanges.Count >= 64 ||
            value.Split(';').Skip(1).Any(p => p.Trim().Equals("HttpOnly", StringComparison.OrdinalIgnoreCase))) return;
        var parts = value.Split(';', StringSplitOptions.TrimEntries);
        int equal = parts[0].IndexOf('=');
        if (equal <= 0) return;
        string name = parts[0][..equal].Trim(), content = parts[0][(equal + 1)..];
        if (parts.Skip(1).Any(p => p.Equals("max-age=0", StringComparison.OrdinalIgnoreCase)))
            cookies.Remove(name);
        else cookies[name] = content;
        cookieChanges.Add(value);
    }
    internal List<string> DrainCookies() { var copy = new List<string>(cookieChanges); cookieChanges.Clear(); return copy; }
    void dirty() { rectangles = null; notifyDirty(); }
    void styleDirty(Node? node, bool subtree = false)
    {
        if (computedSheet == null || node == null) return;
        for (Node? current = node; current != null; current = current.Parent)
            if (current.Tag is "style" or "link") { computedSheet = null; return; }
        if (subtree && node.DocumentTree().Any(n => n.Tag is "style" or "link")) computedSheet = null;
    }
    readonly Action<int, string, JsValue, int> register;
    readonly Dictionary<Node, int> ids = [];
    readonly Dictionary<int, Node> nodes = [];
    readonly Dictionary<int, CSSStyleDeclaration> styles = [];
    int next;
    internal Document(Node root, Action dirty, Action<int, string, JsValue, int> listen,
        Dictionary<string, string>? styles, float width, float height, string cookieString, bool online)
    {
        this.online = online;
        foreach (var pair in cookieString.Split("; ", StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq > 0) cookies[pair[..eq]] = pair[(eq + 1)..];
        }
        this.rootNode = root; this.notifyDirty = dirty; this.register = listen;
        externalStyles = styles ?? []; this.width = width; this.height = height; }
    internal int IdFor(Node n)
    {
        if (ids.TryGetValue(n, out int id)) return id;
        if (next >= 100000) throw new InvalidOperationException("节点过多");
        ids[n] = id = ++next; nodes[id] = n; return id;
    }
    readonly Dictionary<Node, (string attribute, string source, int width, int height)> imageStates = [];
    internal void ImageReady(Node node, string source, int width, int height) => imageStates[node] = (node["src"], source, width, height);
    public string imageCurrent(int id)
    {
        var node = NodeFor(id);
        return imageStates.TryGetValue(node, out var info) && info.attribute == node["src"] ? info.source : "";
    }
    public int imageWidth(int id)
    {
        var node = NodeFor(id);
        return imageStates.TryGetValue(node, out var info) && info.attribute == node["src"] ? info.width : 0;
    }
    public int imageHeight(int id)
    {
        var node = NodeFor(id);
        return imageStates.TryGetValue(node, out var info) && info.attribute == node["src"] ? info.height : 0;
    }
    internal Node NodeFor(int id) => nodes[id];
    int Id(Node? n) => n == null ? 0 : IdFor(n);
    public int rootId() => IdFor(rootNode);
    public int root() => IdFor(rootNode);
    public int head() => Id(rootNode.DocumentTree().FirstOrDefault(n => n.Tag == "head"));
    public int body() => Id(rootNode.DocumentTree().FirstOrDefault(n => n.Tag == "body"));
    public int documentElement() => Id(rootNode.DocumentTree().FirstOrDefault(n => n.Tag == "html"));
    public int getElementById(string id) => Id(rootNode.Find(id));
    public string? namespaceURI(int id) => Foreign.Namespace(NodeFor(id)) switch
    {
        "svg" => "http://www.w3.org/2000/svg",
        "math" => "http://www.w3.org/1998/Math/MathML",
        _ => NodeFor(id).Element ? "http://www.w3.org/1999/xhtml" : null
    };
    public string elementName(int id)
    {
        var node = NodeFor(id);
        return Foreign.Namespace(node) == "" ? node.Tag.ToUpperInvariant() : Foreign.Name(node);
    }
    public int createElementNS(string ns, string tag)
    {
        int id = createElement(tag);
        NodeFor(id).NamespaceHint = ns switch
        {
            "http://www.w3.org/2000/svg" => "svg",
            "http://www.w3.org/1998/Math/MathML" => "math",
            "http://www.w3.org/1999/xhtml" or "" => "",
            _ => throw new ArgumentException("不支持的命名空间")
        };
        return id;
    }
    public int createElement(string tag)
    {
        if (!Regex.IsMatch(tag, "^[A-Za-z][A-Za-z0-9._-]{0,63}$")) throw new ArgumentException("无效标签");
        return IdFor(new Node(tag.ToLowerInvariant()));
    }
    Canvas2D Canvas(int id)
    {
        var n = NodeFor(id);
        if (n.Tag != "canvas") throw new ArgumentException("节点不是画布");
        return n.Canvas ??= new Canvas2D(n);
    }
    public void canvasCall(int id, string method, string args)
    {
        if (args.Length > 8192) throw new ArgumentException("画布参数过长");
        using var json = System.Text.Json.JsonDocument.Parse(args);
        if (json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) throw new ArgumentException();
        var values = json.RootElement.EnumerateArray().Select(e => e.ValueKind switch
        {
            System.Text.Json.JsonValueKind.Number => (object)e.GetDouble(),
            System.Text.Json.JsonValueKind.String => e.GetString()!,
            _ => throw new ArgumentException("无效画布参数")
        }).ToArray();
        Canvas(id).Call(method, values);
        dirty();
    }
    public string canvasGet(int id, string key)
    {
        var c = Canvas(id);
        return key switch
        {
            "fillStyle" => c.Fill, "strokeStyle" => c.Stroke,
            "lineWidth" => c.LineWidth.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "globalAlpha" => c.Alpha.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "font" => c.FontSize.ToString(System.Globalization.CultureInfo.InvariantCulture) + "px sans-serif",
            _ => ""
        };
    }
    public void canvasSet(int id, string key, string value)
    {
        if (value.Length > 128) return;
        var c = Canvas(id);
        bool Number(out float n) => float.TryParse(value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out n) && float.IsFinite(n);
        switch (key)
        {
            case "fillStyle": c.Fill = value; break;
            case "strokeStyle": c.Stroke = value; break;
            case "lineWidth" when Number(out var width) && width is > 0 and <= 256: c.LineWidth = width; break;
            case "globalAlpha" when Number(out var alpha) && alpha is >= 0 and <= 1: c.Alpha = alpha; break;
            case "font":
                var match = Regex.Match(value, @"(\d+(?:\.\d+)?)px");
                if (match.Success && float.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var size) && size is >= 1 and <= 256) c.FontSize = size;
                break;
        }
    }
    public int createText(string value)
    {
        if (value.Length > 65536) throw new ArgumentException("文本过长");
        return IdFor(new Node("#", data: value));
    }
    public int createComment(string value)
    {
        if (value.Length > 65536) throw new ArgumentException("注释过长");
        return IdFor(new Node("#comment", data: value));
    }
    public int createFragment() => IdFor(new Node("#fragment"));
    public int nodeType(int id) => NodeFor(id).Tag switch
    {
        "root" => 9, "#" => 3, "#fragment" => 11, "#comment" => 8, "#doctype" => 10, _ => 1
    };
    public string nodeName(int id) => NodeFor(id).Tag switch
    {
        "root" => "#document", "#" => "#text", "#fragment" => "#document-fragment",
        "#comment" => "#comment", "#doctype" => "html", var tag => tag.ToUpperInvariant()
    };
    public int parentNode(int id) => Id(NodeFor(id).Parent);
    public string childNodes(int id) => ListIds(NodeFor(id).Children);
    public int edgeChild(int id, bool last, bool elements)
    {
        var children = NodeFor(id).Children.Where(n => !elements || n.Element);
        return Id(last ? children.LastOrDefault() : children.FirstOrDefault());
    }
    public int sibling(int id, bool next, bool elements)
    {
        var node = NodeFor(id);
        if (node.Parent == null) return 0;
        var siblings = node.Parent.Children;
        int i = siblings.IndexOf(node) + (next ? 1 : -1);
        for (; i >= 0 && i < siblings.Count; i += next ? 1 : -1)
            if (!elements || siblings[i].Element) return IdFor(siblings[i]);
        return 0;
    }
    public string? nodeValue(int id) => NodeFor(id).Tag is "#" or "#comment" ? NodeFor(id).Data : null;
    public void setNodeValue(int id, string value)
    {
        if (value.Length > 65536) throw new ArgumentException("文本过长");
        if (NodeFor(id).Tag is "#" or "#comment") { var n = NodeFor(id); styleDirty(n); Changed("characterData", n, old: n.Data); n.Data = value; dirty(); }
    }
    public string attributeNames(int id) => System.Text.Json.JsonSerializer.Serialize(NodeFor(id).Attr.Keys);
    public string byName(string name) => ListIds(Descendants(0).Where(n => n.Attr.ContainsKey("name") && n["name"] == name));
    readonly Dictionary<Node, Node> templateContents = [];
    Node TemplateContent(Node template)
    {
        if (template.Tag != "template") throw new ArgumentException("不是模板元素");
        if (!templateContents.TryGetValue(template, out var fragment))
        {
            fragment = new Node("#fragment");
            foreach (var child in template.Children.ToArray()) fragment.Append(child);
            templateContents[template] = fragment;
        }
        return fragment;
    }
    public int templateContent(int id) => IdFor(TemplateContent(NodeFor(id)));
    public string outerGet(int id)
    {
        var node = NodeFor(id);
        if (node.Tag != "template") return Html.Markup(node, true);
        var copy = node.Clone(false);
        foreach (var child in TemplateContent(node).Children) copy.Append(child.Clone(true));
        return Html.Markup(copy, true);
    }
    public void outerSet(int id, string value)
    {
        var node = NodeFor(id);
        if (node.Parent == null) return;
        styleDirty(node, true);
        if (value.Contains("<style", StringComparison.OrdinalIgnoreCase) || value.Contains("<link", StringComparison.OrdinalIgnoreCase)) computedSheet = null;
        Html.Insert(node, "beforebegin", value);
        node.Remove();
        dirty();
    }
    public void clearChildren(int id) { var n = NodeFor(id); styleDirty(n, true); var old = n.Children.ToArray(); n.Clear(); if (old.Length > 0) Changed("childList", n, removed: old); dirty(); }
    public int cloneNode(int id, bool deep)
    {
        var node = NodeFor(id);
        if (node.Tag != "template") return IdFor(node.Clone(deep));
        var result = node.Clone(false);
        var fragment = new Node("#fragment");
        if (deep) foreach (var child in TemplateContent(node).Children) fragment.Append(child.Clone(true));
        templateContents[result] = fragment;
        return IdFor(result);
    }
    public bool contains(int id, int child)
    {
        for (Node? p = NodeFor(child); p != null; p = p.Parent) if (p == NodeFor(id)) return true;
        return false;
    }
    public void insertBefore(int id, int child, int before)
    {
        var parent = NodeFor(id);
        int index = before == 0 ? parent.Children.Count : parent.Children.IndexOf(NodeFor(before));
        if (index < 0) throw new ArgumentException("参考节点不属于父节点");
        InsertTracked(parent, NodeFor(child), index); dirty();
    }
    public void removeChild(int id, int child)
    {
        if (NodeFor(child).Parent != NodeFor(id)) throw new ArgumentException("节点不属于父节点");
        RemoveTracked(NodeFor(child)); dirty();
    }
    public bool dispatch(int id, JsValue ev)
    {
        if (!ev.IsObject() || !ev.AsObject().Get("type").IsString())
            throw new ArgumentException("事件无效");
        var runtime = JsRuntime.Current ?? throw new InvalidOperationException();
        runtime.Fire(NodeFor(id), ev.AsObject().Get("type").AsString(), ev);
        return !runtime.Prevented;
    }
    public bool validSelector(string selector) => Css.IsValidSelector(selector);
    IEnumerable<Node> QueryNodes(int id, string selector)
    {
        var root = id == 0 ? rootNode : NodeFor(id);
        return Css.QueryAll(root, selector).Where(n => n != root);
    }
    public int query(int id, string selector) => Id(QueryNodes(id, selector).FirstOrDefault());
    public string queryAll(int id, string selector) =>
        System.Text.Json.JsonSerializer.Serialize(QueryNodes(id, selector).Select(IdFor).ToArray());
    string ListIds(IEnumerable<Node> nodes) => System.Text.Json.JsonSerializer.Serialize(nodes.Select(IdFor).ToArray());
    IEnumerable<Node> Descendants(int id) => (id == 0 ? rootNode : NodeFor(id)).DocumentTree()
        .Where(n => n != (id == 0 ? rootNode : NodeFor(id)) && n.Element);
    public string byTag(int id, string tag) => ListIds(Descendants(id).Where(n => tag == "*" || n.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase)));
    public string byClass(int id, string names)
    {
        var required = names.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return ListIds(Descendants(id).Where(n => required.Length > 0 &&
            required.All(c => n["class"].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains(c))));
    }
    Css Sheet()
    {
        string SheetText(Node n)
        {
            string? text = n.Tag == "style" ? externalStyles.GetValueOrDefault("\0" + n.Content) ?? n.Content :
                n.Tag == "link" && !n.Attr.ContainsKey("disabled") && n["rel"].Split().Contains("stylesheet", StringComparer.OrdinalIgnoreCase)
                ? externalStyles.GetValueOrDefault(n["href"]) : null;
            if (text == null) return "";
            string media = n["media"];
            return media.Length is > 0 and < 256 && media.IndexOfAny(['{', '}']) < 0 ? "@media " + media + "{" + text + "}" : text;
        }
        return computedSheet ??= new Css(string.Join("\n", rootNode.DocumentTree().Select(SheetText)))
            { Viewport = width, ViewportHeight = height };
    }
    public string computed(int id, string key)
    {
        var node = NodeFor(id);
        var css = Sheet();
        var chain = new Stack<Node>();
        for (Node? n = node; n != null; n = n.Parent) chain.Push(n);
        Style? style = null;
        while (chain.TryPop(out var n)) style = css.Compute(n, style);
        string value = style?.Get(key) ?? "";
        if (value != "") return value;
        if (key.StartsWith("padding-", StringComparison.Ordinal) || key.StartsWith("margin-", StringComparison.Ordinal) ||
            key.StartsWith("border-", StringComparison.Ordinal) && key.EndsWith("-width", StringComparison.Ordinal)) return "0px";
        return key switch
        {
            "opacity" => "1", "position" => "static", "visibility" => "visible", "overflow" or "overflow-x" or "overflow-y" => "visible",
            "font-size" => "16px", "font-weight" => "400", "line-height" => "normal", "box-sizing" => "content-box", _ => ""
        };
    }
    public string rect(int id)
    {
        if (rectangles == null)
        {
            var layout = new Layout(Sheet(), (text, style) => text.EnumerateRunes().Sum(r => r.Value > 255 ? 1f : .55f) * style.Size);
            layout.Run(rootNode, width, height);
            Dictionary<Node, ClipRect> bounds = [];
            var own = new HashSet<Node>();
            foreach (var draw in layout.Items)
            {
                var box = new ClipRect(draw.X, draw.Y, draw.W, draw.H);
                if (draw.Text == null)
                {
                    if (!own.Add(draw.Node)) continue;
                    bounds[draw.Node] = box;
                }
                for (Node? n = draw.Node; n != null; n = n.Parent)
                {
                    if (own.Contains(n)) continue;
                    if (!bounds.TryGetValue(n, out var old)) bounds[n] = box;
                    else
                    {
                        float x = Math.Min(old.X, box.X), y = Math.Min(old.Y, box.Y);
                        bounds[n] = new(x, y, Math.Max(old.X + old.W, box.X + box.W) - x,
                            Math.Max(old.Y + old.H, box.Y + box.H) - y);
                    }
                }
            }
            rectangles = bounds;
        }
        var r = rectangles.GetValueOrDefault(NodeFor(id));
        return System.Text.Json.JsonSerializer.Serialize(new { x = r.X, y = r.Y, width = r.W, height = r.H,
            top = r.Y, left = r.X, right = r.X + r.W, bottom = r.Y + r.H });
    }
    public string children(int id) => System.Text.Json.JsonSerializer.Serialize(NodeFor(id).Children.Where(n => n.Element).Select(IdFor).ToArray());
    public bool matches(int id, string selector) => Css.Test(NodeFor(id), selector);
    public int closest(int id, string selector)
    {
        for (Node? n = NodeFor(id); n != null; n = n.Parent)
            if (Css.Test(n, selector)) return IdFor(n);
        return 0;
    }
    public bool hasAttribute(int id, string key) => NodeFor(id).Attr.ContainsKey(key);
    public void removeAttribute(int id, string key) { var n = NodeFor(id); if (n.Attr.TryGetValue(key, out var old)) { if (n.Tag is "style" or "link") styleDirty(n); Changed("attributes", n, key, old); n.Attr.Remove(key); dirty(); } }
    public void remove(int id) { RemoveTracked(NodeFor(id)); dirty(); }
    public string htmlGet(int id)
    {
        var node = NodeFor(id);
        return Html.Markup(node.Tag == "template" ? TemplateContent(node) : node);
    }
    public void htmlSet(int id, string value)
    {
        var node = NodeFor(id);
        var target = node.Tag == "template" ? TemplateContent(node) : node;
        styleDirty(target, true);
        if (value.Contains("<style", StringComparison.OrdinalIgnoreCase) || value.Contains("<link", StringComparison.OrdinalIgnoreCase)) computedSheet = null;
        var old = target.Children.ToArray();
        Html.Insert(target, "replace", value);
        Changed("childList", target, added: target.Children, removed: old);
        dirty();
    }
    public int parent(int id) => Id(NodeFor(id).Parent is { Element: true } p ? p : null);
    public string tagName(int id) => NodeFor(id).Tag;
    public string getAttribute(int id, string key) => NodeFor(id)[key];
    public void setAttribute(int id, string key, string value)
    {
        if (key.Length is 0 or > 128 || value.Length > 65536) throw new ArgumentException("属性超限");
        var n = NodeFor(id); if (n.Tag is "style" or "link") styleDirty(n); Changed("attributes", n, key, n.Attr.GetValueOrDefault(key)); n.Attr[key] = value; dirty();
    }
    public string textGet(int id)
    {
        var node = NodeFor(id);
        return node.Tag is "#" or "#comment" ? node.Data : node.Content;
    }
    public void textSet(int id, string value)
    {
        if (value.Length > 65536) throw new ArgumentException("文本过长");
        var node = NodeFor(id);
        styleDirty(node, true);
        if (node.Tag is "#" or "#comment") { Changed("characterData", node, old: node.Data); node.Data = value; }
        else { var old = node.Children.ToArray(); node.Replace(value); Changed("childList", node, added: node.Children, removed: old); }
        dirty();
    }
    public void appendChild(int parent, int child)
    {
        var n = NodeFor(parent); InsertTracked(n, NodeFor(child), n.Children.Count); dirty();
    }
    public void listen(int id, string type, JsValue fn, int flags) => register(id, type, fn, flags);
    CSSStyleDeclaration StyleFor(int id)
    {
        if (!styles.TryGetValue(id, out var style)) styles[id] = style = new(NodeFor(id), dirty);
        return style;
    }
    public string styleGet(int id, string key) => StyleFor(id).Get(key);
    public void styleSet(int id, string key, string value, string priority) { var n = NodeFor(id); string? old = n.Attr.GetValueOrDefault("style"); StyleFor(id).Set(key, value, priority); Changed("attributes", n, "style", old); }
    public string styleText(int id) => NodeFor(id)["style"];
    public void setStyleText(int id, string value)
    {
        if (value.Length > 65536) throw new ArgumentException("样式过长");
        var n = NodeFor(id); Changed("attributes", n, "style", n.Attr.GetValueOrDefault("style")); n.Attr["style"] = value; dirty();
    }
}

public sealed class CSSStyleDeclaration
{
    readonly Node node;
    readonly Action dirty;
    internal CSSStyleDeclaration(Node node, Action dirty) { this.node = node; this.dirty = dirty; }
    Dictionary<string, string> Read()
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        foreach (var part in CssSyntax.Split(node["style"], ';'))
        {
            int colon = part.IndexOf(':');
            if (colon > 0) values[part[..colon].Trim()] = part[(colon + 1)..].Trim();
        }
        return values;
    }
    public string Get(string key) => Read().GetValueOrDefault(key.StartsWith("--") ? key : key.ToLowerInvariant(), "");
    public void Set(string key, string value, string priority)
    {
        if (!Css.ValidPropertyName(key) || value.Length > 4096 || priority is not ("" or "important"))
            throw new ArgumentException("无效样式属性 " + key);
        key = key.StartsWith("--") ? key : key.ToLowerInvariant();
        var values = Read();
        if (value.Length == 0) values.Remove(key);
        else values[key] = value + (priority == "important" ? " !important" : "");
        node.Attr["style"] = string.Join("; ", values.Select(p => p.Key + ": " + p.Value));
        dirty();
    }
}
