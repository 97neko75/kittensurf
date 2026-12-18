using System.Net.Http.Headers;
namespace Kit;

// Only anonymous, explicitly cacheable subresources. Never stores top-level navigations.
internal static class ResourceCache
{
    internal record Entry(byte[] Data, string Mime, string? Charset, DateTimeOffset Until, EntityTagHeaderValue? Tag);
    static readonly Dictionary<Uri, Entry> entries = [];
    const int Capacity = 16 * 1024 * 1024;
    static int used;
    public static void Clear()
    {
        lock (entries)
        {
            entries.Clear();
            used = 0;
        }
    }
    public static Entry? Lookup(Uri url, int limit)
    {
        lock (entries)
        {
            if (!entries.TryGetValue(url, out var hit) || hit.Data.Length > limit)
                return null;
            return hit;
        }
    }
    public static void Store(Uri url, HttpResponseMessage response, byte[] data, string mime, string? charset)
    {
        var headers = response.Headers;
        var cc = headers.CacheControl;
        lock (entries)
        {
            if (entries.Remove(url, out var old))
                used -= old.Data.Length;
            if (cc == null || cc.NoStore || cc.Private || headers.Vary.Count > 0 || headers.Contains("Set-Cookie") || data.Length > 2000000)
                return;
            var now = DateTimeOffset.UtcNow;
            var age = Math.Max(0, (now - (headers.Date ?? now)).TotalSeconds);
            age = Math.Max(age, headers.Age?.TotalSeconds ?? 0);
            double ttl = cc.NoCache ? 0 : Math.Clamp((cc.MaxAge?.TotalSeconds ?? 0) - age, 0, 600);
            if (ttl == 0 && headers.ETag == null)
                return;
            while (entries.Count >= 128 || used + data.Length > Capacity)
            {
                var key = entries.Keys.First();
                used -= entries[key].Data.Length;
                entries.Remove(key);
            }
            entries[url] = new(data, mime, charset, now.AddSeconds(ttl), headers.ETag);
            used += data.Length;
        }
    }
}
