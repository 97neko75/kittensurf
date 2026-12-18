using Kit;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace Kittensurf;

static class ImageCodec
{
    // Called only by the restricted image worker.
    public static Raster Decode(byte[] data) => ImageDecoding.Decode(data);
    public static Bitmap FromPixels(Raster r)
    {
        var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
        try
        {
            Copy(bmp, r.Pixels, true);
            return bmp;
        }
        catch { bmp.Dispose(); throw; }
    }
    static void Copy(Bitmap bitmap, byte[] bytes, bool upload)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var bits = bitmap.LockBits(rect, upload ? ImageLockMode.WriteOnly : ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int row = bitmap.Width * 4;
            for (int i = 0; i < bitmap.Height; i++)
            {
                nint p = bits.Scan0 + i * bits.Stride;
                if (upload)
                    Marshal.Copy(bytes, i * row, p, row);
                else
                    Marshal.Copy(p, bytes, i * row, row);
            }
        }
        finally { bitmap.UnlockBits(bits); }
    }
}
