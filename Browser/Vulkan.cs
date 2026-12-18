// Vulkan 1.0 + VK_KHR_win32_surface + VK_KHR_swapchain. x64 ABI.
// A single in-flight frame. The CPU rasterizer supplies tightly packed BGRA pixels.
using System.Runtime.InteropServices;
using System.Drawing;
#if WINDOWS
using System.Drawing.Imaging;
#endif
namespace Kittensurf;

unsafe sealed class Vulkan : IDisposable
{
    const string Lib = "vulkan-1.dll";
    [DllImport("kernel32.dll")] static extern nint GetModuleHandleW(nint name);
    [DllImport(Lib)] static extern int vkCreateInstance(InstanceInfo* info, nint alloc, out nint instance);
    [DllImport(Lib)] static extern void vkDestroyInstance(nint instance, nint alloc);
    [DllImport(Lib)] static extern int vkCreateWin32SurfaceKHR(nint instance, SurfaceInfo* info, nint alloc, out nint surface);
    [DllImport(Lib)] static extern void vkDestroySurfaceKHR(nint instance, nint surface, nint alloc);
    [DllImport(Lib)] static extern int vkEnumeratePhysicalDevices(nint instance, uint* count, nint* devices);
    [DllImport(Lib)] static extern void vkGetPhysicalDeviceQueueFamilyProperties(nint gpu, uint* count, uint* props);
    [DllImport(Lib)] static extern int vkGetPhysicalDeviceSurfaceSupportKHR(nint gpu, uint family, nint surface, out uint ok);
    [DllImport(Lib)] static extern int vkGetPhysicalDeviceSurfaceFormatsKHR(nint gpu, nint surface, uint* count, uint* formats);
    [DllImport(Lib)] static extern int vkGetPhysicalDeviceSurfaceCapabilitiesKHR(nint gpu, nint surface, out Caps caps);
    [DllImport(Lib)] static extern int vkCreateDevice(nint gpu, DeviceInfo* info, nint alloc, out nint device);
    [DllImport(Lib)] static extern void vkDestroyDevice(nint device, nint alloc);
    [DllImport(Lib)] static extern void vkGetDeviceQueue(nint device, uint family, uint index, out nint queue);
    [DllImport(Lib)] static extern int vkCreateSwapchainKHR(nint device, SwapInfo* info, nint alloc, out nint swap);
    [DllImport(Lib)] static extern void vkDestroySwapchainKHR(nint device, nint swap, nint alloc);
    [DllImport(Lib)] static extern int vkGetSwapchainImagesKHR(nint device, nint swap, uint* count, nint* images);
    [DllImport(Lib)] static extern int vkAcquireNextImageKHR(nint device, nint swap, ulong timeout, nint semaphore, nint fence, out uint index);
    [DllImport(Lib)] static extern int vkCreateBuffer(nint device, BufferInfo* info, nint alloc, out nint buffer);
    [DllImport(Lib)] static extern void vkDestroyBuffer(nint device, nint buffer, nint alloc);
    [DllImport(Lib)] static extern void vkGetBufferMemoryRequirements(nint device, nint buffer, out Requirements req);
    [DllImport(Lib)] static extern void vkGetPhysicalDeviceMemoryProperties(nint gpu, uint* props);
    [DllImport(Lib)] static extern int vkAllocateMemory(nint device, MemoryInfo* info, nint alloc, out nint mem);
    [DllImport(Lib)] static extern int vkBindBufferMemory(nint device, nint buffer, nint mem, ulong offset);
    [DllImport(Lib)] static extern int vkMapMemory(nint device, nint mem, ulong offset, ulong size, uint flags, out nint pointer);
    [DllImport(Lib)] static extern void vkUnmapMemory(nint device, nint mem);
    [DllImport(Lib)] static extern void vkFreeMemory(nint device, nint mem, nint alloc);
    [DllImport(Lib)] static extern int vkCreateCommandPool(nint device, PoolInfo* info, nint alloc, out nint pool);
    [DllImport(Lib)] static extern void vkDestroyCommandPool(nint device, nint pool, nint alloc);
    [DllImport(Lib)] static extern int vkAllocateCommandBuffers(nint device, CommandInfo* info, out nint cmd);
    [DllImport(Lib)] static extern int vkBeginCommandBuffer(nint cmd, BeginInfo* info);
#if WINDOWS
    [DllImport(Lib)] static extern void vkCmdPipelineBarrier(nint cmd, uint src, uint dst, uint flags, uint m, nint memory, uint b, nint buffers, uint count, Barrier* images);
#endif
#if WINDOWS
    [DllImport(Lib)] static extern void vkCmdCopyBufferToImage(nint cmd, nint buffer, nint image, uint layout, uint count, Region* regions);
#endif
    [DllImport(Lib)] static extern int vkEndCommandBuffer(nint cmd);
    [DllImport(Lib)] static extern int vkCreateFence(nint device, Header* info, nint alloc, out nint fence);
    [DllImport(Lib)] static extern void vkDestroyFence(nint device, nint fence, nint alloc);
    [DllImport(Lib)] static extern int vkWaitForFences(nint device, uint count, nint* fences, uint all, ulong timeout);
    [DllImport(Lib)] static extern int vkResetFences(nint device, uint count, nint* fences);
    [DllImport(Lib)] static extern int vkQueueSubmit(nint queue, uint count, Submit* info, nint fence);
#if WINDOWS
    [DllImport(Lib)] static extern int vkQueuePresentKHR(nint queue, PresentInfo* info);
#endif
    [DllImport(Lib)] static extern int vkDeviceWaitIdle(nint device);
    struct Header
    {
        public int type; public nint next; public uint flags;
    }
    struct InstanceInfo
    {
        public int type; public nint next; public uint flags; public nint app; public uint layers; public nint layerNames; public uint extensions; public byte** names;
    }
    struct SurfaceInfo
    {
        public int type; public nint next; public uint flags; public nint module, window;
    }
    struct QueueInfo
    {
        public int type; public nint next; public uint flags, family, count; public float* priority;
    }
    struct DeviceInfo
    {
        public int type; public nint next; public uint flags, count; public QueueInfo* queues; public uint layers; public nint layerNames; public uint extensions; public byte** names; public nint features;
    }
    struct Caps
    {
        public uint min, max, width, height, minW, minH, maxW, maxH, layers, transforms, transform, alpha, usage;
    }
    struct SwapInfo
    {
        public int type; public nint next; public uint flags; public nint surface; public uint count, format, color, width, height, layers, usage, sharing, families; public nint indices; public uint transform, alpha, mode, clipped; public nint old;
    }
    struct BufferInfo
    {
        public int type; public nint next; public uint flags; public ulong size; public uint usage, sharing, count; public nint indices;
    }
    struct Requirements
    {
        public ulong size, alignment; public uint bits;
    }
    struct MemoryInfo
    {
        public int type; public nint next; public ulong size; public uint index;
    }
    struct PoolInfo
    {
        public int type; public nint next; public uint flags, family;
    }
    struct CommandInfo
    {
        public int type; public nint next, pool; public uint level, count;
    }
    struct BeginInfo
    {
        public int type; public nint next; public uint flags; public nint inheritance;
    }
#if WINDOWS
    struct Barrier
    {
        public int type; public nint next; public uint src, dst, oldLayout, newLayout, srcFamily, dstFamily; public nint image; public uint aspect, mip, levels, layer, layers;
    }
#endif
#if WINDOWS
    struct Region
    {
        public ulong offset; public uint row, height, aspect, mip, layer, layers, x, y, z, w, h, d;
    }
#endif
    struct Submit
    {
        public int type; public nint next; public uint waits; public nint semaphores, stages; public uint count; public nint* commands; public uint signals; public nint signalSemaphores;
    }
#if WINDOWS
    struct PresentInfo
    {
        public int type; public nint next; public uint waits; public nint semaphores; public uint count; public nint* swaps; public uint* indices; public nint results;
    }
#endif
    nint instance, surface, device, queue, swap, buffer, memory, mapped, pool, cmd, fence;
    nint[] images = [];
    public Size Size
    {
        get; private set;
    }
    static void Check(int result)
    {
        if (result != 0)
            throw new InvalidOperationException($"VkResult {result}");
    }
    static void Require(bool ok)
    {
        if (!ok)
            throw new NotSupportedException("Vulkan surface or memory unsupported");
    }
    public void Init(nint window, Size size)
    {
        Size = size;
        fixed (byte* a = "VK_KHR_surface\0"u8, b = "VK_KHR_win32_surface\0"u8)
        {
            byte** ext = stackalloc byte*[2] { a, b };
            InstanceInfo ci = new()
            {
                type = 1,
                extensions = window == 0 ? 0u : 2u,
                names = ext
            };
            Check(vkCreateInstance(&ci, 0, out instance));
        }
        if (window != 0)
        {
            SurfaceInfo si = new()
            {
                type = 1000009000,
                module = GetModuleHandleW(0),
                window = window
            };
            Check(vkCreateWin32SurfaceKHR(instance, &si, 0, out surface));
        }
        uint count = 0;
        Check(vkEnumeratePhysicalDevices(instance, &count, null));
        Require(count is > 0 and <= 64);
        nint* gpus = stackalloc nint[(int)count];
        Check(vkEnumeratePhysicalDevices(instance, &count, gpus));
        nint gpu = 0;
        uint family = 0;
        uint* props = stackalloc uint[6 * 256];
        for (int i = 0; i < count && gpu == 0; i++)
        {
            uint n = 256;
            vkGetPhysicalDeviceQueueFamilyProperties(gpus[i], &n, props);
            for (uint j = 0; j < n; j++)
            {
                uint ok = 1;
                if (window != 0)
                    Check(vkGetPhysicalDeviceSurfaceSupportKHR(gpus[i], j, surface, out ok));
                if (ok != 0 && (props[6 * j] & 3) == 3)
                {
                    gpu = gpus[i];
                    family = j;
                    break;
                }
            }
        }
        Require(gpu != 0);
        float priority = 1;
        QueueInfo qi = new()
        {
            type = 2,
            count = 1,
            family = family,
            priority = &priority
        };
        fixed (byte* name = "VK_KHR_swapchain\0"u8)
        {
            byte* ext = name;
            DeviceInfo di = new()
            {
                type = 3,
                count = 1,
                queues = &qi,
                extensions = window == 0 ? 0u : 1u,
                names = &ext
            };
            Check(vkCreateDevice(gpu, &di, 0, out device));
        }
        vkGetDeviceQueue(device, family, 0, out queue);
        if (window != 0)
        {
            Check(vkGetPhysicalDeviceSurfaceCapabilitiesKHR(gpu, surface, out var c));
            Require((c.usage & 2) != 0 && (c.alpha & 1) != 0 && c.width == size.Width && c.height == size.Height);
            uint* formats = stackalloc uint[512];
            count = 256;
            Check(vkGetPhysicalDeviceSurfaceFormatsKHR(gpu, surface, &count, formats));
            uint format = 0;
            for (int i = 0; i < count; i++)
                if (formats[2 * i] is 44 or 50 && formats[2 * i + 1] == 0)
                {
                    format = formats[2 * i];
                    break;
                }
            Require(format != 0);
            SwapInfo sw = new()
            {
                type = 1000001000,
                surface = surface,
                count = Math.Clamp(c.min + 1, c.min, c.max == 0 ? uint.MaxValue : c.max),
                format = format,
                width = c.width,
                height = c.height,
                layers = 1,
                usage = 2,
                transform = c.transform,
                alpha = 1,
                mode = 2,
                clipped = 1
            };
            Check(vkCreateSwapchainKHR(device, &sw, 0, out swap));
            Check(vkGetSwapchainImagesKHR(device, swap, &count, null));
            images = new nint[count];
            fixed (nint* ptr = images)
                Check(vkGetSwapchainImagesKHR(device, swap, &count, ptr));
        }
        BufferInfo bi = new()
        {
            type = 12,
            size = (ulong)size.Width * (uint)size.Height * 4,
            usage = 33
        };
        Check(vkCreateBuffer(device, &bi, 0, out buffer));
        vkGetBufferMemoryRequirements(device, buffer, out var req);
        vkGetPhysicalDeviceMemoryProperties(gpu, props);
        uint idx = 0;
        while (idx < props[0] && ((req.bits & (1u << (int)idx)) == 0 || (props[1 + idx * 2] & 6) != 6))
            idx++;
        Require(idx < props[0]);
        MemoryInfo mi = new()
        {
            type = 5,
            size = req.size,
            index = idx
        };
        Check(vkAllocateMemory(device, &mi, 0, out memory));
        Check(vkBindBufferMemory(device, buffer, memory, 0));
        Check(vkMapMemory(device, memory, 0, bi.size, 0, out mapped));
        PoolInfo pi = new()
        {
            type = 39,
            flags = 2,
            family = family
        };
        Check(vkCreateCommandPool(device, &pi, 0, out pool));
        CommandInfo ai = new()
        {
            type = 40,
            count = 1,
            pool = pool
        };
        Check(vkAllocateCommandBuffers(device, &ai, out cmd));
        Header fi = new()
        {
            type = 8
        };
        Check(vkCreateFence(device, &fi, 0, out fence));
        compute = new(device);
        compute.Init(buffer, bi.size);
    }
    Compute? compute;
    public static bool Probe()
    {
        if (OperatingSystem.IsLinux())
            NativeLibrary.SetDllImportResolver(typeof(Vulkan).Assembly, (name, _, _) => name == Lib ? NativeLibrary.Load("libvulkan.so.1") : 0);
        using var v = new Vulkan();
        v.Init(0, new(37, 19));
        var pixels = new Span<uint>((void*)v.mapped, 37 * 19);
        for (uint mode = 0; mode <= 2; mode++)
        {
            pixels.Clear();
            pixels[1] = 0xff123456;
            pixels[2] = 0x80008000;
            BeginInfo begin = new()
            {
                type = 42,
                flags = 1
            };
            Check(vkBeginCommandBuffer(v.cmd, &begin));
            v.compute!.Dispatch(v.cmd, 37, 19, 0xff000000, 0xffffffff, true, mode);
            Check(vkEndCommandBuffer(v.cmd));
            nint command = v.cmd;
            Submit sub = new()
            {
                type = 4,
                count = 1,
                commands = &command
            };
            nint testFence = v.fence;
            Check(vkQueueSubmit(v.queue, 1, &sub, testFence));
            Check(vkWaitForFences(v.device, 1, &testFence, 1, ulong.MaxValue));
            Check(vkResetFences(v.device, 1, &testFence));
            if (mode == 0 && !(pixels[0] == 0xff000000 && pixels[1] == 0xff123456 && pixels[2] == 0xff008000 && pixels[^1] == 0xffffffff && (pixels[9 * 37] & 255) is 127 or 128))
                return false;
            if (mode == 1 && pixels[^1] != 0xffe8c999)
                return false;
            if (mode == 2 && pixels[2] != 0xff5c5c5c)
                return false;
        }
        return true;
    }
#if WINDOWS
    public void Frame(Action<Graphics> paint,uint top,uint bottom,uint mode)
    {
        using (var bmp = new Bitmap(Size.Width, Size.Height, Size.Width * 4, PixelFormat.Format32bppPArgb, mapped))
        using (var g = Graphics.FromImage(bmp))
            paint(g);
        Check(vkAcquireNextImageKHR(device, swap, 1000000000, 0, fence, out uint index));
        nint f = fence;
        Check(vkWaitForFences(device, 1, &f, 1, ulong.MaxValue));
        Check(vkResetFences(device, 1, &f));
        BeginInfo begin = new()
        {
            type = 42,
            flags = 1
        };
        Check(vkBeginCommandBuffer(cmd, &begin));
        compute!.Dispatch(cmd,(uint)Size.Width,(uint)Size.Height,top,bottom,false,mode);
        Barrier bar = new()
        {
            type = 45,
            dst = 0x1000,
            newLayout = 7,
            srcFamily = uint.MaxValue,
            dstFamily = uint.MaxValue,
            image = images[index],
            aspect = 1,
            levels = 1,
            layers = 1
        };
        vkCmdPipelineBarrier(cmd, 1, 0x1000, 0, 0, 0, 0, 0, 1, &bar);
        Region region = new()
        {
            aspect = 1,
            layers = 1,
            w = (uint)Size.Width,
            h = (uint)Size.Height,
            d = 1
        };
        vkCmdCopyBufferToImage(cmd, buffer, bar.image, 7, 1, &region);
        bar.src = bar.dst;
        bar.dst = 0;
        bar.oldLayout = 7;
        bar.newLayout = 1000001002;
        vkCmdPipelineBarrier(cmd, 0x1000, 0x2000, 0, 0, 0, 0, 0, 1, &bar);
        Check(vkEndCommandBuffer(cmd));
        nint command = cmd;
        Submit submit = new()
        {
            type = 4,
            count = 1,
            commands = &command
        };
        Check(vkQueueSubmit(queue,1,&submit,fence));
        Check(vkWaitForFences(device,1,&f,1,ulong.MaxValue));
        Check(vkResetFences(device,1,&f));
        nint chain = swap;
        PresentInfo present = new()
        {
            type = 1000001001,
            count = 1,
            swaps = &chain,
            indices = &index
        };
        Check(vkQueuePresentKHR(queue, &present));
    }
#endif
    public void Dispose()
    {
        if (device != 0)
        {
            vkDeviceWaitIdle(device);
            compute?.Dispose();
            if (fence != 0)
                vkDestroyFence(device, fence, 0);
            if (pool != 0)
                vkDestroyCommandPool(device, pool, 0);
            if (mapped != 0)
                vkUnmapMemory(device, memory);
            if (buffer != 0)
                vkDestroyBuffer(device, buffer, 0);
            if (memory != 0)
                vkFreeMemory(device, memory, 0);
            if (swap != 0)
                vkDestroySwapchainKHR(device, swap, 0);
            vkDestroyDevice(device, 0);
            device = 0;
        }
        if (surface != 0)
        {
            vkDestroySurfaceKHR(instance, surface, 0);
            surface = 0;
        }
        if (instance != 0)
        {
            vkDestroyInstance(instance, 0);
            instance = 0;
        }
    }
}