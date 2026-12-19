using System.Diagnostics;
using System.Text;
using System.Runtime.InteropServices;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;
namespace Kit;

// One document per process. The broker retains authority over resource fetching.
public static partial class Worker
{
    const int MaxPacket = 24000000;
    static readonly SemaphoreSlim slots = new(3);
    static readonly UTF8Encoding Utf8 = new(false, true);
    public static int MainLoop(Func<byte[], Raster>? decode = null, bool scripts = false, bool modules = false)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                LowIntegrity();
            using var input = Console.OpenStandardInput();
            using var output = Console.OpenStandardOutput();
            using var reader = new BinaryReader(input, Utf8);
            int size = reader.ReadInt32();
            if (size < 0 || size > 12000000)
                return 4;
            var bytes = new byte[size];
            input.ReadExactly(bytes);
            if (modules)
            {
                var result = ModuleScan.Scan(bytes);
                output.Write(BitConverter.GetBytes(result.Length));
                output.Write(result);
                output.Flush();
                return 0;
            }
            if (decode != null)
            {
                var result = (SvgRaster.LooksLikeSvg(bytes) ? SvgRaster.Decode(bytes) : decode(bytes)).Pack();
                output.Write(BitConverter.GetBytes(result.Length));
                output.Write(result);
                output.Flush();
                return 0;
            }
            Node root;
            var errors = new List<string>();
            if (scripts)
            {
                using var code = new BinaryReader(new MemoryStream(bytes), Utf8);
                root = Html.Document(code.ReadString());
                var nodes = Page.ScriptNodes(root).Where(n => !n["type"].Equals("module",StringComparison.OrdinalIgnoreCase)).ToArray();
                int count = code.ReadByte();
                if (count > 16)
                    return 4;
                Dictionary<Node, string> files = [];
                for (int i = 0; i < count; i++)
                {
                    int slot = code.ReadByte();
                    if (slot >= nodes.Length || nodes[slot]["src"] == "")
                        return 4;
                    files.Add(nodes[slot], code.ReadString());
                }
                if (!Page.HasPolicy(root))
                {
                    using var runtime = JsRuntime.Create(root);
                    runtime.RunScripts(root, files);
                    errors.AddRange(runtime.DrainErrors());
                }
            }
            else
                root = Html.Document(Utf8.GetString(bytes));
            using var packet = new MemoryStream();
            using var writer = new BinaryWriter(packet, Utf8, true);
            if (scripts)
                writer.Write((byte)errors.Count);
            void Emit(Node n, int depth)
            {
                writer.Write((byte)depth);
                writer.Write(n.Tag);
                writer.Write(n.Data);
                writer.Write(n.Attr.Count);
                foreach (var (k, v) in n.Attr)
                {
                    writer.Write(k);
                    writer.Write(v);
                }
                if (packet.Length > MaxPacket)
                    throw new InvalidDataException();
                foreach (var child in n.Children)
                    Emit(child, depth + 1);
            }
            Emit(root, 0);
            writer.Flush();
            output.Write(BitConverter.GetBytes((int)packet.Length));
            packet.WriteTo(output);
            output.Flush();
            return 0;
        }
        catch { return 5; }
    }
    static Node Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var r = new BinaryReader(stream, Utf8);
        Node[] parents = new Node[102];
        int last = -1, nodes = 0, totalAttributes = 0;
        while (stream.Position < stream.Length)
        {
            int depth = r.ReadByte();
            if (depth > last + 1 || depth >= parents.Length || (++nodes > 1 && depth == 0) || nodes > 81000)
                throw new InvalidDataException("无效 DOM 深度");
            var tag = r.ReadString();
            var data = r.ReadString();
            if (tag.Length == 0 || depth == 0 && tag != "root")
                throw new InvalidDataException("无效 DOM 标签");
            var parent = depth == 0 ? null : parents[depth - 1];
            var n = new Node(tag, parent, data);
            parent?.Children.Add(n);
            parents[depth] = n;
            last = depth;
            int attrs = r.ReadInt32();
            if (attrs is < 0 or > 4096 || (totalAttributes += attrs) > 100000)
                throw new InvalidDataException("属性过多");
            for (int i = 0; i < attrs; i++)
                n.Attr.Add(r.ReadString(), r.ReadString());
        }
        return parents[0] ?? throw new InvalidDataException("空数据");
    }
    public static async Task<Node> Parse(string source, CancellationToken token, bool scripts = false, IReadOnlyDictionary<int, string>? external = null, List<string>? log = null)
    {
        if (source.Length > 3000000)
            throw new InvalidDataException("页面过大");
        if (!scripts)
            return Decode(await Exchange(Utf8.GetBytes(source), "--parse-worker", token));
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write(source);
        if (external?.Count > 16)
            throw new InvalidDataException("脚本数量超限");
        writer.Write((byte)(external?.Count ?? 0));
        if (external != null)
            foreach (var (index, script) in external)
            {
                if (index is < 0 or >= 16 || script.Length > 16384)
                    throw new InvalidDataException("脚本超限");
                writer.Write((byte)index);
                writer.Write(script);
            }
        writer.Flush();
        var bytes = await Exchange(stream.ToArray(), "--script-worker", token);
        if (bytes[0] != 0)
            log?.Add($"脚本执行遇到 {bytes[0]} 个错误，页面可能不完整");
        return Decode(bytes[1..]);
    }
    public static async Task<Raster> Image(byte[] data, CancellationToken token)
    {
        if (data.Length is 0 or > 2000000)
            throw new InvalidDataException("图片文件过大或为空");
        return Raster.Unpack(await Exchange(data, "--image-worker", token));
    }
    static async Task<byte[]> Exchange(byte[] sourceBytes, string mode, CancellationToken token)
    {
        await slots.WaitAsync(token);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(10000);
            var ct = limit.Token;
            var exe = Environment.ProcessPath!;
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true };
            if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(System.Reflection.Assembly.GetEntryAssembly()!.Location);
            start.ArgumentList.Add(mode);
            using var child = Process.Start(start) ?? throw new IOException("解析进程启动失败");
            try
            {
                using var kill = ct.Register(() => { try { if (!child.HasExited) child.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { } });
                using var job = OperatingSystem.IsWindows() ? Limit(child) : null;

                var stdin = child.StandardInput.BaseStream;
                await stdin.WriteAsync(BitConverter.GetBytes(sourceBytes.Length), ct);
                await stdin.WriteAsync(sourceBytes, ct);
                await stdin.FlushAsync(ct);
                var stdout = child.StandardOutput.BaseStream;
                byte[] size = new byte[4];
                await stdout.ReadExactlyAsync(size, ct);
                int n = BitConverter.ToInt32(size);
                if (n <= 0 || n > MaxPacket)
                    throw new InvalidDataException("DOM 消息过大");
                var data = new byte[n];
                await stdout.ReadExactlyAsync(data, ct);
                await child.WaitForExitAsync(ct);
                if (child.ExitCode != 0)
                    throw new InvalidDataException("解析进程异常退出");
                return data;
            }
            finally { if (!child.HasExited) child.Kill(); }
        }
        finally { slots.Release(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Limits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinWorking, MaxWorking;
        public uint Active;
        public nuint Affinity;
        public uint Priority, Schedule;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Label
    {
        public nint Sid; public uint Attributes;
    }
    [DllImport("kernel32", SetLastError = true)] static extern SafeFileHandle CreateJobObjectW(nint security, nint name);
    [DllImport("kernel32", SetLastError = true)] static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref Limits limits, int size);
    [DllImport("kernel32", SetLastError = true)] static extern bool AssignProcessToJobObject(SafeFileHandle job, nint child);
    [DllImport("advapi32", SetLastError = true)] static extern bool OpenProcessToken(nint process, uint access, out SafeFileHandle token);
    [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool ConvertStringSidToSidW(string value, out nint sid);
    [DllImport("advapi32")] static extern int GetLengthSid(nint sid);
    [DllImport("advapi32", SetLastError = true)] static extern bool SetTokenInformation(SafeFileHandle token, int kind, ref Label data, int size);
    [DllImport("kernel32")] static extern nint LocalFree(nint ptr);
    [DllImport("kernel32", EntryPoint = "SetInformationJobObject", SetLastError = true)] static extern bool SetUI(SafeFileHandle job, int kind, ref uint value, int size);
    static SafeFileHandle Limit(Process child, bool session = false)
    {
        var job = CreateJobObjectW(0, 0);
        // A document can run indefinitely. Limit each JS exchange instead of
        // killing a healthy session after accumulating 30 seconds of CPU time.
        // One-shot image and parser workers still have a total CPU-time limit.
        var limits = new Limits { Flags = 0x2000 | 0x100 | 8 | (session ? 0u : 2u), Active = 1, ProcessMemory = (nuint)(session ? 768 : 384) * 1024 * 1024, ProcessTime = TimeSpan.FromSeconds(6).Ticks };
        // Prevent the HTML worker from accessing interactive desktop and clipboard APIs.
        uint ui = 0xff;
        if (job.IsInvalid || !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf<Limits>()) || !SetUI(job, 4, ref ui, 4) || !AssignProcessToJobObject(job, child.Handle))
        {
            var e = new Win32Exception();
            job.Dispose();
            throw e;
        }
        return job;
    }
    static void LowIntegrity()
    {
        if (!OpenProcessToken(-1, 0x80 | 8, out var token))
            throw new Win32Exception();
        using (token)
        {
            if (!ConvertStringSidToSidW("S-1-16-4096", out var sid))
                throw new Win32Exception();
            try
            {
                var label = new Label { Sid = sid, Attributes = 0x20 };
                if (!SetTokenInformation(token, 25, ref label, Marshal.SizeOf<Label>() + GetLengthSid(sid)))
                    throw new Win32Exception();
            }
            finally { LocalFree(sid); }
        }
    }
}
