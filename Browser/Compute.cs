using System.Runtime.InteropServices;
namespace Kittensurf;

// All structures follow the Vulkan 1.0 x64 ABI. Resources belong to one device.
unsafe sealed class Compute(nint device) : IDisposable
{
    const string Lib = "vulkan-1.dll";
    struct Module
    {
        public int type; public nint next; public uint flags; public nuint size; public byte* code;
    }
    struct Binding
    {
        public uint index, type, count, stages; public nint samplers;
    }
    struct ListInfo
    {
        public int type; public nint next; public uint flags, count; public void* items;
    }
    struct Push
    {
        public uint stages, offset, size;
    }
    struct PipelineLayout
    {
        public ListInfo sets; public uint count; public Push* ranges;
    }
    struct Stage
    {
        public int type; public nint next; public uint flags, stage; public nint module; public byte* entry; public nint specialization;
    }
    struct Pipeline
    {
        public int type; public nint next; public uint flags; public Stage stage; public nint layout, previous; public int index;
    }
    struct Pool
    {
        public int type; public nint next; public uint flags, max, count; public uint* sizes;
    }
    struct Allocate
    {
        public int type; public nint next, pool; public uint count; public nint* layouts;
    }
    struct Buffer
    {
        public nint handle; public ulong offset, length;
    }
    struct Write
    {
        public int type; public nint next, set; public uint binding, start, count, kind; public nint image; public Buffer* buffer; public nint views;
    }
    struct Barrier
    {
        public int type; public nint next; public uint source, target;
    }
    [DllImport(Lib)] static extern int vkCreateShaderModule(nint dev, Module* info, nint alloc, out nint result);
    [DllImport(Lib)] static extern int vkCreateDescriptorSetLayout(nint dev, ListInfo* info, nint alloc, out nint result);
    [DllImport(Lib)] static extern int vkCreatePipelineLayout(nint dev, PipelineLayout* info, nint alloc, out nint result);
    [DllImport(Lib)] static extern int vkCreateComputePipelines(nint dev, nint cache, uint count, Pipeline* info, nint alloc, out nint result);
    [DllImport(Lib)] static extern int vkCreateDescriptorPool(nint dev, Pool* info, nint alloc, out nint result);
    [DllImport(Lib)] static extern int vkAllocateDescriptorSets(nint dev, Allocate* info, out nint set);
    [DllImport(Lib)] static extern void vkUpdateDescriptorSets(nint dev, uint count, Write* writes, uint copies, nint copy);
    [DllImport(Lib)] static extern void vkCmdBindPipeline(nint cmd, uint point, nint pipeline);
    [DllImport(Lib)] static extern void vkCmdBindDescriptorSets(nint cmd, uint point, nint layout, uint first, uint count, nint* sets, uint offsets, nint values);
    [DllImport(Lib)] static extern void vkCmdPushConstants(nint cmd, nint layout, uint stages, uint offset, uint size, uint* data);
    [DllImport(Lib)] static extern void vkCmdDispatch(nint cmd, uint x, uint y, uint z);
    [DllImport(Lib)] static extern void vkCmdPipelineBarrier(nint cmd, uint src, uint dst, uint flags, uint n, Barrier* b, uint n2, nint b2, uint n3, nint b3);
    [DllImport(Lib)] static extern void vkDestroyShaderModule(nint dev, nint module, nint alloc);
    [DllImport(Lib)] static extern void vkDestroyDescriptorSetLayout(nint dev, nint layout, nint alloc);
    [DllImport(Lib)] static extern void vkDestroyPipelineLayout(nint dev, nint layout, nint alloc);
    [DllImport(Lib)] static extern void vkDestroyPipeline(nint dev, nint pipeline, nint alloc);
    [DllImport(Lib)] static extern void vkDestroyDescriptorPool(nint dev, nint pool, nint alloc);
    nint shader, setLayout, layout, pipeline, pool, set;
    static void Check(int result)
    {
        if (result != 0)
            throw new InvalidOperationException("VkCompute " + result);
    }
    public void Init(nint storage, ulong size)
    {
        if (size > 128UL * 1024 * 1024)
            throw new NotSupportedException("Frame exceeds storage limit");
        using var stream = typeof(Compute).Assembly.GetManifestResourceStream("page.spv")!;
        var code = new byte[stream.Length];
        stream.ReadExactly(code);
        fixed (byte* p = code)
        {
            Module m = new()
            {
                type = 16,
                size = (nuint)code.Length,
                code = p
            };
            Check(vkCreateShaderModule(device, &m, 0, out shader));
        }
        Binding b = new()
        {
            type = 7,
            count = 1,
            stages = 32
        };
        ListInfo setInfo = new()
        {
            type = 32,
            count = 1,
            items = &b
        };
        Check(vkCreateDescriptorSetLayout(device, &setInfo, 0, out setLayout));
        nint sl = setLayout;
        Push range = new()
        {
            stages = 32,
            size = 20
        };
        PipelineLayout pl = new()
        {
            sets = new()
            {
                type = 30,
                count = 1,
                items = &sl
            },
            count = 1,
            ranges = &range
        };
        Check(vkCreatePipelineLayout(device, &pl, 0, out layout));
        fixed (byte* name = "main\0"u8)
        {
            Pipeline pi = new()
            {
                type = 29,
                stage = new()
                {
                    type = 18,
                    stage = 32,
                    module = shader,
                    entry = name
                },
                layout = layout,
                index = -1
            };
            Check(vkCreateComputePipelines(device, 0, 1, &pi, 0, out pipeline));
        }
        uint* sizes = stackalloc uint[2] { 7, 1 };
        Pool poolInfo = new()
        {
            type = 33,
            max = 1,
            count = 1,
            sizes = sizes
        };
        Check(vkCreateDescriptorPool(device, &poolInfo, 0, out pool));
        Allocate ai = new()
        {
            type = 34,
            pool = pool,
            count = 1,
            layouts = &sl
        };
        Check(vkAllocateDescriptorSets(device, &ai, out set));
        Buffer buf = new()
        {
            handle = storage,
            length = size
        };
        Write write = new()
        {
            type = 35,
            set = set,
            count = 1,
            kind = 7,
            buffer = &buf
        };
        vkUpdateDescriptorSets(device, 1, &write, 0, 0);
    }
    public void Dispatch(nint cmd, uint width, uint height, uint top, uint bottom, bool hostRead = false, uint mode = 0)
    {
        nint descriptor = set;
        vkCmdBindPipeline(cmd, 1, pipeline);
        vkCmdBindDescriptorSets(cmd, 1, layout, 0, 1, &descriptor, 0, 0);
        uint* args = stackalloc uint[5] { width, height, top, bottom, mode };
        vkCmdPushConstants(cmd, layout, 32, 0, 20, args);
        vkCmdDispatch(cmd, (width + 15) / 16, (height + 15) / 16, 1);
        Barrier barrier = new()
        {
            type = 46,
            source = 0x40,
            target = hostRead ? 0x2000u : 0x800u
        };
        vkCmdPipelineBarrier(cmd, 0x800, hostRead ? 0x4000u : 0x1000u, 0, 1, &barrier, 0, 0, 0, 0);
    }
    public void Dispose()
    {
        if (pool != 0)
            vkDestroyDescriptorPool(device, pool, 0);
        if (pipeline != 0)
            vkDestroyPipeline(device, pipeline, 0);
        if (layout != 0)
            vkDestroyPipelineLayout(device, layout, 0);
        if (setLayout != 0)
            vkDestroyDescriptorSetLayout(device, setLayout, 0);
        if (shader != 0)
            vkDestroyShaderModule(device, shader, 0);
        pool = pipeline = layout = setLayout = shader = 0;
    }
}
