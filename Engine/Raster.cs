using System.Buffers.Binary;
using System.IO.Compression;
namespace Kit;

// Straight-alpha BGRA, tightly packed. No file format data reaches the UI decoder.
public record Raster(int Width, int Height, byte[] Pixels)
{
    public static int Size(int w, int h)
    {
        if (w is < 1 or > 16384 || h is < 1 or > 16384 || (long)w * h > 5000000)
            throw new InvalidDataException("图片尺寸超限");
        return checked(4 * w * h);
    }
    public byte[] Pack()
    {
        if (Pixels.Length != Size(Width, Height))
            throw new InvalidDataException();
        var packet = new byte[Pixels.Length + 8];
        BinaryPrimitives.WriteInt32LittleEndian(packet, Width);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), Height);
        Pixels.CopyTo(packet, 8);
        return packet;
    }
    public byte[] EncodePng()
    {
        if (Pixels.Length != Size(Width, Height)) throw new InvalidDataException("像素长度不匹配");
        using var result = new MemoryStream();
        result.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string name, byte[] data)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            result.Write(number);
            byte[] bytes = new byte[data.Length + 4];
            System.Text.Encoding.ASCII.GetBytes(name, bytes.AsSpan(0, 4));
            data.CopyTo(bytes, 4);
            result.Write(bytes);
            BinaryPrimitives.WriteUInt32BigEndian(number, Crc(bytes));
            result.Write(number);
        }
        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Height);
        header[8] = 8; header[9] = 6;
        Chunk("IHDR", header);
        using var payload = new MemoryStream();
        using (var zlib = new ZLibStream(payload, CompressionLevel.Fastest, true))
        {
            byte[] row = new byte[Width * 4 + 1];
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int input = (y * Width + x) * 4, output = x * 4 + 1;
                    row[output] = Pixels[input + 2]; row[output + 1] = Pixels[input + 1];
                    row[output + 2] = Pixels[input]; row[output + 3] = Pixels[input + 3];
                }
                zlib.Write(row);
            }
        }
        Chunk("IDAT", payload.ToArray());
        Chunk("IEND", []);
        return result.ToArray();
    }
    public static Raster Unpack(byte[] packet)
    {
        if (packet.Length < 8)
            throw new InvalidDataException();
        int w = BinaryPrimitives.ReadInt32LittleEndian(packet), h = BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(4));
        if (packet.Length != 8 + Size(w, h))
            throw new InvalidDataException("像素长度不匹配");
        return new(w, h, packet[8..]);
    }
    public static bool IsPng(ReadOnlySpan<byte> data) => data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
    internal static uint Crc(ReadOnlySpan<byte> bytes)
    {
        uint n = uint.MaxValue;
        foreach (var b in bytes)
        {
            n ^= b;
            for (int j = 0; j < 8; j++)
                n = (n & 1) == 0 ? n >> 1 : 0xedb88320u ^ (n >> 1);
        }
        return ~n;
    }
    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, x = Math.Abs(p - a), y = Math.Abs(p - b), z = Math.Abs(p - c);
        return x <= y && x <= z ? a : y <= z ? b : c;
    }
    public static Raster Png(ReadOnlySpan<byte> bytes)
    {
        if (!IsPng(bytes) || bytes.Length > 2000000)
            throw new InvalidDataException("PNG 文件无效");
        int w = 0, h = 0, kind = -1, channels = 0;
        byte[] palette = [], alpha = [];
        using var payload = new MemoryStream();
        bool done = false;
        for (int i = 8; i <= bytes.Length - 12;)
        {
            int count = BinaryPrimitives.ReadInt32BigEndian(bytes[i..]);
            if (count < 0 || count > bytes.Length - i - 12)
                throw new InvalidDataException("PNG 块长度");
            var code = bytes.Slice(i + 4, 4);
            var chunk = bytes.Slice(i + 8, count);
            if (Crc(bytes.Slice(i + 4, count + 4)) != BinaryPrimitives.ReadUInt32BigEndian(bytes[(i + 8 + count)..]))
                throw new InvalidDataException("PNG CRC");
            if (code.SequenceEqual("IHDR"u8))
            {
                if (i != 8 || count != 13)
                    throw new InvalidDataException();
                w = BinaryPrimitives.ReadInt32BigEndian(chunk);
                h = BinaryPrimitives.ReadInt32BigEndian(chunk[4..]);
                Size(w, h);
                if (chunk[8] != 8 || chunk[10] != 0 || chunk[11] != 0 || chunk[12] != 0)
                    throw new NotSupportedException("PNG 位深或交错");
                kind = chunk[9];
                channels = kind switch
                {
                    0 or 3 => 1,
                    2 => 3,
                    4 => 2,
                    6 => 4,
                    _ => throw new InvalidDataException()
                };
            }
            else if (kind < 0)
                throw new InvalidDataException();
            else if (code.SequenceEqual("PLTE"u8))
            {
                if (count > 768 || count % 3 != 0)
                    throw new InvalidDataException();
                palette = chunk.ToArray();
            }
            else if (code.SequenceEqual("tRNS"u8))
            {
                if (count > 256)
                    throw new InvalidDataException();
                alpha = chunk.ToArray();
            }
            else if (code.SequenceEqual("IDAT"u8))
                payload.Write(chunk);
            else if (code.SequenceEqual("IEND"u8))
            {
                done = count == 0;
                break;
            }
            else if ((code[0] & 32) == 0)
                throw new InvalidDataException();
            i += count + 12;
        }
        if (!done || payload.Length == 0)
            throw new InvalidDataException();
        payload.Position = 0;
        using var z = new ZLibStream(payload, CompressionMode.Decompress);
        var pixels = new byte[Size(w, h)];
        var line = new byte[w * channels];
        var prior = new byte[line.Length];
        int pos = 0;
        for (int y = 0; y < h; y++)
        {
            int filter = z.ReadByte();
            z.ReadExactly(line);
            for (int i = 0; i < line.Length; i++)
            {
                int a = i < channels ? 0 : line[i - channels], b = prior[i], c = i < channels ? 0 : prior[i - channels];
                int pred = filter switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => throw new InvalidDataException("PNG filter")
                };
                line[i] = unchecked((byte)(line[i] + pred));
            }
            for (int i = 0; i < line.Length; i += channels)
            {
                byte r = line[i], g = r, b = r, a = 255;
                if (kind == 3)
                {
                    int k = r;
                    if (k * 3 + 2 >= palette.Length)
                        throw new InvalidDataException();
                    r = palette[k * 3];
                    g = palette[k * 3 + 1];
                    b = palette[k * 3 + 2];
                    if (k < alpha.Length)
                        a = alpha[k];
                }
                else if (kind is 2 or 6)
                {
                    g = line[i + 1];
                    b = line[i + 2];
                    if (kind == 6)
                        a = line[i + 3];
                    else if (alpha.Length == 6 && alpha[1] == r && alpha[3] == g && alpha[5] == b)
                        a = 0;
                }
                else if (kind == 4)
                    a = line[i + 1];
                else if (alpha.Length == 2 && alpha[1] == r)
                    a = 0;
                pixels[pos++] = b;
                pixels[pos++] = g;
                pixels[pos++] = r;
                pixels[pos++] = a;
            }
            (prior, line) = (line, prior);
        }
        if (z.ReadByte() != -1)
            throw new InvalidDataException();
        return new(w, h, pixels);
    }
}
