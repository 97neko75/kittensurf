using System.Globalization;
namespace Kit;

public static class CssColor
{
    // CSS hexadecimal alpha is last. Win32 ARGB puts it first.
    public static bool TryArgb(string css, out int argb)
    {
        argb = 0;
        if (css.Length is 0 or > 120)
            return false;
        var s = css.Trim().ToLowerInvariant();
        if (s == "transparent")
            return true;
        if (s == "rebeccapurple") { argb = unchecked((int)0xff663399); return true; }
        if (s.Length <= 24 && s.All(char.IsAsciiLetter))
        {
            var named = System.Drawing.Color.FromName(s);
            if (named.IsKnownColor) { argb = named.ToArgb(); return true; }
        }
        if (s.StartsWith('#') && s.Length is 4 or 5 or 7 or 9)
        {
            string hex = s[1..];
            if (hex.Length <= 4)
                hex = string.Concat(hex.Select(x => new string(x, 2)));
            if (hex.Length == 6)
                hex += "ff";
            if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var raw))
                return false;
            argb = unchecked((int)((raw >> 8) | (raw << 24)));
            return true;
        }
        bool hsl = s.StartsWith("hsl(") || s.StartsWith("hsla(");
        if (!s.EndsWith(')') || !(hsl || s.StartsWith("rgb(") || s.StartsWith("rgba(")))
            return false;
        var channels = s[(s.IndexOf('(') + 1)..^1].Split([',', ' ', '/', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (channels.Length is not (3 or 4))
            return false;
        int a = 255;
        if (hsl)
        {
            if (!Gradient.Angle(channels[0], out float angle))
                return false;
            float Percent(string v) => v.EndsWith('%') && float.TryParse(v[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) && float.IsFinite(x) ? Math.Clamp(x / 100, 0, 1) : float.NaN;
            float sat = Percent(channels[1]), light = Percent(channels[2]);
            if (!float.IsFinite(sat + light))
                return false;
            int Channel(int offset)
            {
                float k = (offset + angle / 30 + 12) % 12;
                float c = light - sat * Math.Min(light, 1 - light) * Math.Clamp(Math.Min(k - 3, 9 - k), -1, 1);
                return (int)Math.Round(c * 255, MidpointRounding.AwayFromZero);
            }
            argb = (Channel(0) << 16) | (Channel(8) << 8) | Channel(4);
        }
        for (int i = hsl ? 3 : 0; i < channels.Length; i++)
        {
            var word = channels[i];
            bool percent = word.EndsWith('%');
            if (!float.TryParse(percent ? word[..^1] : word, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value))
                return false;
            int c = (int)MathF.Round(255 * Math.Clamp(value / (percent ? 100 : i == 3 ? 1 : 255), 0, 1), MidpointRounding.AwayFromZero);
            if (i == 3)
                a = c;
            else
                argb = argb * 256 + c;
        }
        argb |= a << 24;
        return true;
    }
}
