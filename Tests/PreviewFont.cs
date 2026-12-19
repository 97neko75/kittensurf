using SkiaSharp;
static class PreviewFont
{
    public static SKFont? Open(string weight)
    {
        string path = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), weight=="Bold" ? "arialbd.ttf" : "arial.ttf")
            : $"/usr/share/fonts/truetype/liberation/LiberationSans-{weight}.ttf";
        if (!File.Exists(path)) return null;
        using var face = SKTypeface.FromFile(path);
        return face == null ? null : new SKFont(face, 16) { Subpixel = true, LinearMetrics = true };
    }
}
