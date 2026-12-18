namespace Kit;

public sealed partial class Script
{
    static int Bound(double index, int count)
    {
        if (double.IsNaN(index))
            return 0;
        int i = (int)Math.Clamp(index, -count, count);
        return i < 0 ? count + i : i;
    }
    static (int start, int count) Slice(int size, object[] args)
    {
        int start = args.Length == 0 ? 0 : Bound(Num(args[0]), size);
        int end = args.Length < 2 ? size : Bound(Num(args[1]), size);
        return (start, Math.Max(0, end - start));
    }
    static string SliceString(string value, object[] args)
    {
        var (start, count) = Slice(value.Length, args);
        return value.Substring(start, count);
    }
    static string Repeat(string s, double count)
    {
        if (!double.IsFinite(count) || count < 0 || count > 16384 || count * s.Length > 16384)
            throw new InvalidDataException("重复次数超限");
        return string.Concat(Enumerable.Repeat(s, (int)count));
    }
    static string ReplaceFirst(string s, string src, string replacement)
    {
        int at = s.IndexOf(src, StringComparison.Ordinal);
        return at < 0 ? s : Limited(s[..at] + replacement + s[(at + src.Length)..]);
    }
}
