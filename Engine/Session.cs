using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
namespace Kit;

public static partial class Worker
{
    record Row(int Id, int Depth, string Tag, string Text, Dictionary<string, string> Attr, string Validity, List<CanvasOp>? Ink);
    record Edit(int Id, string? Value, bool Checked, bool Selected, bool Open);
    record Command(string? Source = null, Dictionary<int, string>? Files = null, int Target = 0, string Kind = "", double Time = 0, List<Edit>? Changes = null, Reply[]? Replies = null, bool Jint = false, bool Online = false, string? Url = null,
        Dictionary<string, string>? Styles = null, float Width = 1024, float Height = 768,
        Dictionary<string, string>? Modules = null, string Cookie = "", Dictionary<string, string>? Storage = null,
        int ImageWidth = 0, int ImageHeight = 0, string ImageSource = "");
    record Snapshot(List<Row>? Tree, bool Active, bool Handled, bool Prevented, List<Request> Requests, List<string> Errors, List<string> Console, List<string> Cookies, Dictionary<string, string>? Storage);
    static readonly JsonSerializerOptions Json = new() { IncludeFields = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static T Receive<T>(Stream input)
    {
        Span<byte> size = stackalloc byte[4];
        input.ReadExactly(size);
        int n = BitConverter.ToInt32(size);
        if (n is <= 0 or > MaxPacket)
            throw new InvalidDataException("消息长度超限");
        byte[] packet = new byte[n];
        input.ReadExactly(packet);
        return JsonSerializer.Deserialize<T>(packet, Json) ?? throw new InvalidDataException();
    }
    static void Send<T>(Stream output, T payload)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, Json);
        if (bytes.Length > MaxPacket)
            throw new InvalidDataException("消息过大");
        output.Write(BitConverter.GetBytes(bytes.Length));
        output.Write(bytes);
        output.Flush();
    }
    public static int SessionLoop()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                LowIntegrity();
            using var input = Console.OpenStandardInput();
            using var output = Console.OpenStandardOutput();
            var first = Receive<Command>(input);
            var root = Html.Document(first.Source!);
            if (Page.HasPolicy(root))
                return 4;
            var scripts = Page.ScriptNodes(root);
            var files = first.Files!.ToDictionary(p => scripts[p.Key], p => p.Value);
            using var js = first.Jint ? JsRuntime.Create(root, first.Online, first.Url, first.Styles, first.Width, first.Height, first.Modules, first.Cookie, first.Storage) : null;
            var vm = js == null ? new Script(root) { Online = true } : null;
            Dictionary<Node, int> ids = [];
            Dictionary<int, Node> visible = [];
            Queue<Reply> replies = new();
            int next = 0;
            List<string> errors = [];
            if (js != null) js.RunScripts(root, files);
            else Page.RunScripts(vm!, root, files, errors);
            void Publish(bool dirty, bool handled, bool prevented)
            {
                List<Row>? rows = null;
                if (dirty)
                {
                    rows = [];
                    visible.Clear();
                    void Walk(Node n, int depth)
                    {
                        if (depth > 101 || rows.Count >= 81000)
                            throw new InvalidDataException();
                        if (!ids.TryGetValue(n, out int id))
                            ids[n] = id = ++next;
                        visible.Add(id, n);
                        rows.Add(new(id, depth, n.Tag, n.Data, n.Attr, n.CustomValidity, n.Canvas?.Commands));
                        foreach (var child in n.Children)
                            Walk(child, depth + 1);
                    }
                    Walk(root, 0);
                    ids = visible.ToDictionary(p => p.Value, p => p.Key);
                }
                if (js != null) errors.AddRange(js.DrainErrors());
                Send(output, new Snapshot(rows, replies.Count != 0 || (js?.Scheduled ?? vm?.Scheduled) == true, handled, prevented,
                    js?.Outbox ?? vm?.Outbox ?? [], errors, js?.DrainConsole() ?? [], js?.DrainCookies() ?? [], js?.DrainStorage()));
                js?.Outbox.Clear();
                vm?.Outbox.Clear();
                errors.Clear();
                vm?.ResetDirty();
                js?.ResetDirty();
            }
            Publish(true, false, false);
            while (true)
            {
                var c = Receive<Command>(input);
                foreach (var change in c.Changes!)
                {
                    var node = visible[change.Id];
                    void Set(string name, bool exists)
                    {
                        if (exists)
                            node.Attr.TryAdd(name, "");
                        else
                            node.Attr.Remove(name);
                    }
                    if (change.Value != null)
                        node.Attr["value"] = change.Value;
                    else
                        node.Attr.Remove("value");
                    Set("checked", change.Checked);
                    Set("selected", change.Selected);
                    Set("open", change.Open);
                }
                bool handled = false, prevented = false;
                foreach (var reply in c.Replies ?? []) replies.Enqueue(reply);
                var slice = Stopwatch.StartNew();
                try
                {
                    if (c.Kind == "viewport")
                        js?.Resize(root, Math.Clamp(c.Width, 1, 16384), Math.Clamp(c.Height, 1, 16384));
                    else if (c.Target != 0)
                    {
                        vm?.SyncTime(c.Time);
                        js?.SyncTime(c.Time);
                        if (js != null && c.Kind == "load" && c.ImageWidth > 0 && c.ImageHeight > 0)
                            js.ImageReady(visible[c.Target], c.ImageSource, c.ImageWidth, c.ImageHeight);
                        handled = js != null ? js.Fire(visible[c.Target], c.Kind) : vm!.Fire(visible[c.Target], c.Kind);
                        prevented = js?.Prevented ?? vm!.Prevented;
                    }
                }
                catch (Exception ex) { errors.Add(ex.Message); prevented = handled = c.Target != 0; }
                while (replies.Count != 0 && slice.ElapsedMilliseconds < 500)
                    try
                    {
                        var reply = replies.Dequeue();
                        if (js != null) js.Receive(reply);
                        else vm?.Receive(reply);
                    }
                    catch (Exception ex) { errors.Add(ex.Message); }
                // The legacy VM clears its dirty flag when advancing timers.
                // Preserve mutations made by network callbacks in this turn.
                bool dirtyBeforeTimers = vm?.LayoutDirty == true;
                if (c.Target == 0 && c.Kind != "viewport" && slice.ElapsedMilliseconds < 500)
                    try
                    {
                        if (js != null) js.Advance(c.Time);
                        else vm?.Advance(c.Time);
                    }
                    catch (Exception ex) { errors.Add(ex.Message); }
                Publish(js?.Dirty ?? (dirtyBeforeTimers || vm!.LayoutDirty), handled, prevented);
            }
        }
        catch (EndOfStreamException) { return 0; }
        catch (Exception ex)
        {
            try { Console.Error.WriteLine(ex.ToString()); } catch { }
            return 5;
        }
    }

    internal sealed class Session : IDisposable
    {
        static readonly SemaphoreSlim sessions = new(8);
        readonly Process child;
        readonly SafeFileHandle? job;
        readonly CancellationTokenSource cancel = new();
        readonly List<Task<Reply>> pending = [];
        readonly List<string> log;
        readonly System.Collections.Concurrent.ConcurrentQueue<string> diagnostics = new();
        readonly Uri origin;
        Dictionary<int, Node> nodes = [];
        Dictionary<Node, int> index = [];
        Dictionary<Node, Edit> controls = [];
        bool active, closed;
        internal Node Root => nodes[1];
        internal bool Scheduled => !closed && (active || pending.Count != 0);
        internal bool Dirty, Prevented;
        internal Session(Uri uri, string html, Dictionary<int, string> scripts, List<string> messages, CancellationToken token, bool useJint = false, Dictionary<string, string>? styles = null,
            float viewportWidth = 1024, float viewportHeight = 768, Dictionary<string, string>? modules = null)
        {
            origin = uri;
            log = messages;
            var exe = Environment.ProcessPath!;
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(System.Reflection.Assembly.GetEntryAssembly()!.Location);
            start.ArgumentList.Add("--session-worker");
            if (!sessions.Wait(0))
                throw new IOException("脚本会话过多");
            try
            {
                child = Process.Start(start) ?? throw new IOException();
                child.ErrorDataReceived += (_, e) => { if (e.Data != null && diagnostics.Count < 8) diagnostics.Enqueue(e.Data); };
                child.BeginErrorReadLine();
            }
            catch { sessions.Release(); throw; }
            try
            {
                if (OperatingSystem.IsWindows())
                    job = Limit(child, session: true);
                Exchange(new(html, scripts, Jint: useJint, Online: uri.Scheme is "http" or "https", Url: uri.AbsoluteUri,
                    Styles: styles, Width: viewportWidth, Height: viewportHeight, Modules: modules,
                    Cookie: Loader.ScriptCookies(uri), Storage: Loader.ReadStorage(uri)), token);
                _ = Root;
            }
            catch { Dispose(); throw; }
        }
        static Edit State(int id, Node n) => new(id, n.Attr.GetValueOrDefault("value"), n.Attr.ContainsKey("checked"), n.Attr.ContainsKey("selected"), n.Attr.ContainsKey("open"));
        void Replace(List<Row> rows)
        {
            if (rows.Count is 0 or > 81000)
                throw new InvalidDataException();
            var stack = new Node[102];
            Dictionary<int, Node> next = [];
            int depth = -1, attrs = 0;
            // Validate the complete snapshot before touching the displayed document.
            foreach (var r in rows)
            {
                if (r.Id <= 0 || r.Depth < 0 || r.Depth > depth + 1 || r.Depth >= stack.Length ||
                  (r.Depth == 0) != (next.Count == 0) || r.Depth == 0 && (r.Id != 1 || r.Tag != "root") ||
                  string.IsNullOrEmpty(r.Tag) || r.Text == null || r.Attr.Count > 4096 || (attrs += r.Attr.Count) > 100000 ||
                  r.Attr.Values.Any(v => v == null))
                    throw new InvalidDataException();
                var n = nodes.GetValueOrDefault(r.Id) ?? new Node(r.Tag, null, r.Text);
                if (n.Tag != r.Tag || n.Data != r.Text && n.Tag != "#")
                    throw new InvalidDataException();
                if (r.Ink != null)
                {
                    if (r.Tag != "canvas" || r.Ink.Count > 2048)
                        throw new InvalidDataException();
                    foreach (var op in r.Ink)
                    {
                        var m = op.Matrix;
                        if (op.Alpha is < 0 or > 1 || op.Width is <= 0 or > 256 || op.Args.Length > 4096 ||
                            op.Args.Any(f => Math.Abs(f) > 1000000) || new[] { m.M11, m.M12, m.M21, m.M22, m.M31, m.M32 }.Any(f => Math.Abs(f) > 32768) ||
                            op.Color == null || op.Text == null || !(op.Kind switch
                            {
                                "stroke" or "fill" => op.Args.Length >= 4 && op.Args.Length % 2 == 0,
                                "fillRect" or "clearRect" or "strokeRect" => op.Args.Length == 4,
                                "fillText" => op.Args.Length == 2,
                                _ => false
                            }))
                            throw new InvalidDataException();
                    }
                }
                next.Add(r.Id, n);
                depth = r.Depth;
            }
            foreach (var old in nodes.Values)
            {
                old.Parent = null;
                old.Children.Clear();
            }
            controls.Clear();
            foreach (var r in rows)
            {
                var n = stack[r.Depth] = next[r.Id];
                if (n.Tag == "#") n.Data = r.Text;
                if (r.Depth != 0)
                {
                    n.Parent = stack[r.Depth - 1];
                    n.Parent.Children.Add(n);
                }
                n.Attr.Clear();
                foreach (var pair in r.Attr)
                    n.Attr[pair.Key] = pair.Value;
                n.CustomValidity = r.Validity;
                if (r.Ink != null)
                {
                    n.Canvas = new Canvas2D(n);
                    n.Canvas.Commands.AddRange(r.Ink);
                }
                if (n.Tag is "input" or "textarea" or "select" or "option" or "details")
                    controls[n] = State(r.Id, n);
            }
            nodes = next;
            index = next.ToDictionary(p => p.Value, p => p.Key);
        }
        bool Exchange(Command command, CancellationToken token)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(command.Source == null ? 12000 : 25000);
            using var registration = deadline.Token.Register(Kill);
            Snapshot result;
            try
            {
                Send(child.StandardInput.BaseStream, command);
                result = Receive<Snapshot>(child.StandardOutput.BaseStream);
            }
            catch (Exception ex) when (deadline.IsCancellationRequested && !token.IsCancellationRequested)
            {
                throw new TimeoutException("脚本进程响应超时", ex);
            }
            deadline.Token.ThrowIfCancellationRequested();
            if (result.Tree != null)
                Replace(result.Tree);
            Dirty = result.Tree != null;
            active = result.Active;
            Prevented = result.Prevented;
            foreach (var message in result.Console)
            {
                System.Diagnostics.Debug.WriteLine(message);
                if (log.Count < 64) log.Add("console: " + message);
            }
            foreach (var error in result.Errors.Take(Math.Max(0, 64 - log.Count)))
                log.Add(error);
            if (result.Storage != null) Loader.WriteStorage(origin, result.Storage);
            foreach (string cookie in result.Cookies.Take(64)) Loader.SetScriptCookie(origin, cookie);
            if (result.Requests.Count + pending.Count > 64)
                throw new InvalidDataException();
            if (result.Requests.Count != 0)
            {
                var basis = Loader.DocumentBase(origin, Root);
                var ct = cancel.Token;
                foreach (var item in result.Requests)
                    pending.Add(Task.Run(() => Loader.Download(origin, basis, item, ct)));
            }
            return result.Handled;
        }
        internal bool Step(double time, Node? target = null, string kind = "", float width = 1024, float height = 768,
            int imageWidth = 0, int imageHeight = 0, string imageSource = "")
        {
            Dirty = Prevented = false;
            if (closed || kind != "viewport" && target == null && !active && !pending.Any(t => t.IsCompleted))
                return false;
            int id = target == null ? 0 : index.GetValueOrDefault(target);
            if (target != null && id == 0)
                return false;
            try
            {
                List<Edit> edits = [];
                foreach (var (n, old) in controls)
                {
                    var current = State(old.Id, n);
                    if (current != old)
                    {
                        edits.Add(current);
                        controls[n] = current;
                    }
                }
                var completed = pending.Where(t => t.IsCompleted).ToArray();
                foreach (var task in completed)
                    pending.Remove(task);
                bool handled = Exchange(new(Target: id, Kind: kind, Time: time, Changes: edits, Replies: completed.Select(t => t.Result).ToArray(),
                    Width: width, Height: height, ImageWidth: imageWidth, ImageHeight: imageHeight, ImageSource: imageSource), cancel.Token);
                return handled || Dirty;
            }
            catch (Exception ex)
            {
                try { child.WaitForExit(250); } catch { }
                string reason = diagnostics.TryDequeue(out var first) ? " · " + first : "";
                try { if (child.HasExited) reason += " · exit=" + child.ExitCode; } catch { }
                log.Add("脚本进程停止 " + ex.Message + reason);
                Dispose();
                return Prevented = target != null;
            }
        }
        void Kill()
        {
            try
            {
                if (!child.HasExited)
                    child.Kill();
            }
            catch (Exception) { }
        }
        public void Dispose()
        {
            if (closed)
                return;
            closed = true;
            cancel.Cancel();
            Kill();
            job?.Dispose();
            child.Dispose();
            sessions.Release();
            cancel.Dispose();
        }
    }
}
