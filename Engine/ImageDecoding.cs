using System.Runtime.InteropServices;
using SkiaSharp;

namespace Kit;

public static class ImageDecoding
{
    public static bool IsWebP(ReadOnlySpan<byte> data) => data.Length >= 12 &&
        data[..4].SequenceEqual("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8);

    static void ValidatePngChunks(ReadOnlySpan<byte> data)
    {
        int position = 8;
        bool ended = false;
        while (position <= data.Length - 12)
        {
            int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data[position..]);
            if (length < 0 || length > data.Length - position - 12) throw new InvalidDataException("PNG 块长度");
            var chunk = data.Slice(position + 4, length + 4);
            uint expected = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.Slice(position + 8 + length, 4));
            if (Raster.Crc(chunk) != expected) throw new InvalidDataException("PNG CRC");
            position += length + 12;
            if (chunk[..4].SequenceEqual("IEND"u8)) { ended = length == 0; break; }
        }
        if (!ended) throw new InvalidDataException("PNG 结束块缺失");
    }

    // This method is called by the restricted image worker, never by the UI.
    // Inspect dimensions before allocating the output buffer.
    public static Raster Decode(byte[] data)
    {
        if (data.Length is 0 or > 2000000) throw new InvalidDataException("图片文件过大或为空");
        if (Raster.IsPng(data))
            try { return Raster.Png(data); }
            catch (NotSupportedException) { ValidatePngChunks(data); }
        if (data is [255, 216, ..])
            try { return new Jpeg(data).Decode(); } catch (Exception e) when (e is InvalidDataException or NotSupportedException or EndOfStreamException) { }
        using var source = SKData.CreateCopy(data);
        using var codec = SKCodec.Create(source) ?? throw new InvalidDataException("不支持的图片格式");
        var metadata = codec.Info;
        byte[] pixels = new byte[Raster.Size(metadata.Width, metadata.Height)];
        var output = new SKImageInfo(metadata.Width, metadata.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            var status = codec.GetPixels(output, pin.AddrOfPinnedObject());
            if (status != SKCodecResult.Success) throw new InvalidDataException("图片解码失败 " + status);
        }
        finally { pin.Free(); }
        return new Raster(metadata.Width, metadata.Height, pixels);
    }
}
