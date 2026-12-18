namespace Kit;

// Baseline sequential JPEG, one interleaved scan. All buffers are MCU-sized
// except the output. Unsupported frame formats stay with the Windows codec.
public sealed class Jpeg(byte[] data)
{
    int pos, end, bits, buffer, interval, width, height, mx, my;
    readonly int[][] quant = new int[4][];
    readonly Dictionary<int, int>[] codes = new Dictionary<int, int>[8];
    sealed class Component(int id, int h, int v, int q)
    {
        public readonly int Id = id, H = h, V = v, Q = q;
        public int Dc, Ac, Previous;
        public readonly byte[] Plane = new byte[h * v * 64];
    }
    Component[] components = [];
    static readonly int[] Zig = [
    0,1,8,16,9,2,3,10,17,24,32,25,18,11,4,5,
    12,19,26,33,40,48,41,34,27,20,13,6,7,14,21,28,
    35,42,49,56,57,50,43,36,29,22,15,23,30,37,44,51,
    58,59,52,45,38,31,39,46,53,60,61,54,47,55,62,63];
    static readonly float[] Basis = Enumerable.Range(0, 64).Select(i => (float)(Math.Cos((2 * (i / 8) + 1) * (i % 8) * Math.PI / 16) * (i % 8 == 0 ? Math.Sqrt(0.125) : 0.5))).ToArray();
    static void Check(bool condition)
    {
        if (!condition)
            throw new InvalidDataException("JPEG 数据无效");
    }
    int Next()
    {
        Check(pos < end);
        return data[pos++];
    }
    int Word() => Next() * 256 + Next();
    void Table()
    {
        int n = Next();
        Check((n & ~0x13) == 0);
        var table = codes[(n >> 4) * 4 + (n & 3)] = [];
        Span<int> count = stackalloc int[16];
        for (int i = 0; i < 16; i++)
            count[i] = Next();
        int code = 1;
        for (int len = 1; len <= 16; len++)
        {
            code *= 2;
            Check(code + count[len - 1] < (2 << len));
            for (int j = 0; j < count[len - 1]; j++)
                table.Add(code++, Next());
        }
        Check(table.Count <= 256);
    }
    int Bit()
    {
        if (bits == 0)
        {
            buffer = Next();
            if (buffer == 255)
                Check(Next() == 0);
            bits = 8;
        }
        return buffer >> --bits & 1;
    }
    int Symbol(int table)
    {
        int code = 1;
        for (int i = 0; i < 16; i++)
        {
            code = code * 2 + Bit();
            if (codes[table].TryGetValue(code, out int value))
                return value;
        }
        throw new InvalidDataException("JPEG Huffman");
    }
    int Signed(int size)
    {
        if (size == 0)
            return 0;
        int value = 0;
        for (int i = 0; i < size; i++)
            value = value * 2 + Bit();
        return value < (1 << (size - 1)) ? value + 1 - (1 << size) : value;
    }
    static byte Clip(float x) => (byte)Math.Clamp((int)(x + 0.5f), 0, 255);
    void Block(Component c, int left, int top)
    {
        var q = quant[c.Q];
        Span<float> block = stackalloc float[64], tmp = stackalloc float[64];
        block.Clear();
        int n = Symbol(c.Dc);
        Check(n <= 11);
        c.Previous += Signed(n);
        Check(Math.Abs(c.Previous) < 65536);
        block[0] = c.Previous * q[0];
        int k = 1;
        while (k < 64)
        {
            int rs = Symbol(c.Ac);
            if (rs == 0)
                break;
            if (rs == 240)
            {
                k += 16;
                Check(k <= 64);
                continue;
            }
            k += rs >> 4;
            int size = rs & 15;
            Check(k < 64 && size is >= 1 and <= 10);
            block[Zig[k]] = Signed(size) * q[k];
            k++;
        }
        int stride = c.H * 8;
        if (k == 1)
        {
            for (int y = 0; y < 8; y++)
                c.Plane.AsSpan((top + y) * stride + left, 8).Fill(Clip(128 + block[0] / 8));
            return;
        }
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                float sum = 0;
                for (int u = 0; u < 8; u++)
                    sum += Basis[x * 8 + u] * block[y * 8 + u];
                tmp[y * 8 + x] = sum;
            }
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                float sum = 0;
                for (int v = 0; v < 8; v++)
                    sum += Basis[y * 8 + v] * tmp[v * 8 + x];
                c.Plane[(top + y) * stride + left + x] = Clip(128 + sum);
            }
    }
    Raster Scan()
    {
        if (components.Length == 0 || Next() != components.Length)
            throw new NotSupportedException();
        foreach (var c in components)
        {
            if (Next() != c.Id)
                throw new NotSupportedException();
            int table = Next();
            c.Dc = table >> 4;
            c.Ac = 4 + (table & 15);
            Check(c.Dc < 4 && c.Ac < 8 && codes[c.Dc] != null && codes[c.Ac] != null && quant[c.Q] != null);
        }
        Check(Next() == 0 && Next() == 63 && Next() == 0 && pos == end);
        end = data.Length;
        byte[] pixels = new byte[Raster.Size(width, height)];
        int units = 0, rst = 0;
        for (int y = 0; y < height; y += my * 8)
            for (int x = 0; x < width; x += mx * 8)
            {
                if (interval != 0 && units != 0 && units % interval == 0)
                {
                    bits = 0;
                    Check(Word() == 0xffd0 + (rst++ & 7));
                    foreach (var c in components)
                        c.Previous = 0;
                }
                units++;
                foreach (var c in components)
                    for (int j = 0; j < c.V; j++)
                        for (int i = 0; i < c.H; i++)
                            Block(c, i * 8, j * 8);
                for (int j = 0; j < my * 8 && y + j < height; j++)
                    for (int i = 0; i < mx * 8 && x + i < width; i++)
                    {
                        int Sample(Component c) => c.Plane[j * c.V / my * c.H * 8 + i * c.H / mx];
                        float luma = Sample(components[0]), cb = 0, cr = 0;
                        if (components.Length == 3)
                        {
                            cb = Sample(components[1]) - 128;
                            cr = Sample(components[2]) - 128;
                        }
                        int offset = ((y + j) * width + x + i) * 4;
                        pixels[offset] = Clip(luma + 1.772f * cb);
                        pixels[offset + 1] = Clip(luma - 0.344136f * cb - 0.714136f * cr);
                        pixels[offset + 2] = Clip(luma + 1.402f * cr);
                        pixels[offset + 3] = 255;
                    }
            }
        Check(Word() == 0xffd9);
        return new(width, height, pixels);
    }
    public Raster Decode()
    {
        end = data.Length;
        Check(Word() == 0xffd8);
        while (pos < data.Length)
        {
            end = data.Length;
            Check(Next() == 255);
            int type = Next();
            while (type == 255)
                type = Next();
            int length = Word();
            Check(length >= 2 && length - 2 <= end - pos);
            end = pos + length - 2;
            switch (type)
            {
                case 0xc0:
                    if (Next() != 8)
                        throw new NotSupportedException();
                    height = Word();
                    width = Word();
                    Raster.Size(width, height);
                    int count = Next();
                    if (count is not (1 or 3))
                        throw new NotSupportedException();
                    components = new Component[count];
                    for (int i = 0; i < count; i++)
                    {
                        int id = Next(), sampling = Next(), q = Next(), h = sampling >> 4, v = sampling & 15;
                        Check(h is >= 1 and <= 4 && v is >= 1 and <= 4 && q < 4);
                        if (count == 1)
                            h = v = 1;
                        if (count == 3 && id != i + 1)
                            throw new NotSupportedException();
                        components[i] = new(id, h, v, q);
                    }
                    Check(components.Sum(c => c.H * c.V) <= 10);
                    mx = components.Max(c => c.H);
                    my = components.Max(c => c.V);
                    break;
                case 0xc4:
                    while (pos < end)
                        Table();
                    break;
                case 0xdb:
                    while (pos < end)
                    {
                        int q = Next();
                        if (q > 3)
                            throw new NotSupportedException();
                        var values = quant[q] = new int[64];
                        for (int i = 0; i < 64; i++)
                        {
                            values[i] = Next();
                            Check(values[i] > 0);
                        }
                    }
                    break;
                case 0xdd:
                    interval = Word();
                    break;
                case 0xda:
                    return Scan();
                case >= 0xe0 and <= 0xef or 0xfe:
                    pos = end;
                    break;
                default:
                    throw new NotSupportedException();
            }
            Check(pos == end);
        }
        throw new InvalidDataException("JPEG 缺少扫描段");
    }
}
