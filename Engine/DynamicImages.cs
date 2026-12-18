namespace Kit;

public partial record Page
{
    readonly object imageGate = new();
    readonly HashSet<string> imagesInFlight = new(StringComparer.Ordinal);
    readonly Dictionary<string, DateTimeOffset> failedImages = new(StringComparer.Ordinal);
    readonly Dictionary<Node, string> notifiedImages = [];

    // URL discovery is performed by the caller on the document thread. Fetching
    // and decoding use the same resource policy and isolated decoder as initial images.
    public async Task<Dictionary<string, Raster>> LoadAdditionalImagesAsync(IEnumerable<string> urls, CancellationToken cancellationToken)
    {
        var basis = BaseUrl;
        var chosen = new List<(string key, byte[]? existing)>();
        lock (imageGate)
        {
            foreach (string key in urls.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).Take(512))
            {
                if (chosen.Count == 12) break;
                if (key.Length > 2700000 || imagesInFlight.Contains(key)) continue;
                if (failedImages.TryGetValue(key, out var retry) && retry > DateTimeOffset.UtcNow) continue;
                imagesInFlight.Add(key);
                Images.TryGetValue(key, out var bytes);
                chosen.Add((key, bytes));
            }
        }
        using var slots = new SemaphoreSlim(4);
        async Task<(string key, byte[]? bytes, Raster? raster, string? error)> Load((string key, byte[]? existing) item)
        {
            try
            {
                await slots.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var bytes = item.existing ?? await Loader.AdditionalImage(Url, basis, item.key, cancellationToken).ConfigureAwait(false);
                    if (bytes == null) return (item.key, null, null, "资源类型或地址不受支持");
                    var raster = await Worker.Image(bytes, cancellationToken).ConfigureAwait(false);
                    return (item.key, bytes, raster, null);
                }
                finally { slots.Release(); }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return (item.key, null, null, null); }
            catch (Exception e) { return (item.key, null, null, e.Message); }
        }
        var results = await Task.WhenAll(chosen.Select(Load)).ConfigureAwait(false);
        Dictionary<string, Raster> decoded = [];
        lock (imageGate)
        {
            foreach (var (key, bytes, raster, error) in results)
            {
                imagesInFlight.Remove(key);
                if (raster != null && bytes != null)
                {
                    Images[key] = bytes;
                    decoded[key] = raster;
                    failedImages.Remove(key);
                }
                else if (error != null)
                {
                    failedImages[key] = DateTimeOffset.UtcNow.AddSeconds(15);
                    if (Log.Count < 64) Log.Add("图片加载失败 " + error);
                }
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return decoded;
    }

    public bool CanLoadAdditionalImage(string key)
    {
        lock (imageGate)
            return !string.IsNullOrWhiteSpace(key) && key.Length <= 2700000 && !imagesInFlight.Contains(key) &&
                (!failedImages.TryGetValue(key, out var retry) || retry <= DateTimeOffset.UtcNow);
    }

    // Image callbacks run inside the page worker, with dimensions visible to JS.
    public bool NotifyImageReady(Node node, int width, int height)
    {
        if (node.Tag != "img" || node.ImageSource == "" || width <= 0 || height <= 0) return false;
        string source = node.ImageSource;
        if (notifiedImages.TryGetValue(node, out var previous) && previous == source) return false;
        notifiedImages[node] = source;
        if (Live == null) return false;
        bool changed = Live.Step(EventTime?.Invoke() ?? 0, node, "load", imageWidth: width, imageHeight: height, imageSource: source);
        if (LayoutDirty) Refresh();
        return changed;
    }
}

public sealed partial class Loader
{
    internal static async Task<byte[]?> AdditionalImage(Uri page, Uri basis, string key, CancellationToken token)
    {
        if (key.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            int comma = key.IndexOf(',');
            if (comma <= 0 || comma >= 64 || !key[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return null;
            var data = Convert.FromBase64String(key[(comma + 1)..]);
            return data.Length <= 2000000 ? data : null;
        }
        if (key.Length > 4096 || !Uri.TryCreate(basis, key, out var child)) return null;
        bool sibling = Sibling(page, child, false);
        if (!sibling && !AssetAllowed(page, child)) return null;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(10000);
        await requests.WaitAsync(deadline.Token).ConfigureAwait(false);
        try
        {
            var response = await Read(child, 2000000, deadline.Token, sibling ? null : page).ConfigureAwait(false);
            return sibling || response.mime is "image/png" or "image/jpeg" or "image/gif" or "image/bmp" or "image/svg+xml" or "image/webp"
                ? response.data : null;
        }
        finally { requests.Release(); }
    }
}
