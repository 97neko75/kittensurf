using System.Net;
using System.Text;
using System.Text.RegularExpressions;
namespace Kit;

public partial record Page(Uri Url, string Source, Node Dom, Css Sheet, Dictionary<string, byte[]> Images, List<string> Log) : IDisposable
{
    public Css Sheet { get; private set; } = Sheet;
    internal Worker.Session? Live;
    internal Dictionary<string, string> External = [];
    internal double ImageDensity = 1;
    string? previous;
    bool UpdateResponsiveImages()
    {
        bool changed = false;
        foreach (var node in Dom.DocumentTree().Where(n => n.Tag == "img"))
        {
            string before = node.ImageSource;
            node.SelectedImage = Loader.SelectImage(node, ImageDensity, Sheet.Viewport, Sheet.ViewportHeight);
            changed |= before != node.ImageSource;
        }
        return changed;
    }
    public void Dispose()
    {
        Live?.Dispose();
        Live = null;
        EventTime = null;
        script = null;
    }
    internal void Refresh(bool initialize = false)
    {
        var text = new StringBuilder();
        foreach (var node in Dom.DocumentTree())
        {
            string? value = node.Tag == "style" ? External.GetValueOrDefault("\0" + node.Content) ?? node.Content : node.Tag == "link" && !node.Attr.ContainsKey("disabled") && node["rel"].Split().Contains("stylesheet", StringComparer.OrdinalIgnoreCase) ? External.GetValueOrDefault(node["href"]) : null;
            if (value == null || text.Length + value.Length > 3000000)
                continue;
            var media = node["media"];
            text.AppendLine(media.Length is > 0 and < 256 && media.IndexOfAny(['{', '}']) < 0 ? "@media " + media + " {" + value + "}" : value);
        }
        var css = text.ToString();
        if (!initialize && previous != css)
            Sheet = new Css(css) { Viewport = Sheet.Viewport, ViewportHeight = Sheet.ViewportHeight };
        previous = css;
        UpdateResponsiveImages();
    }
    Script? script;
    public async Task<Dictionary<string, Raster>> DecodeImages(CancellationToken ct)
    {
        Dictionary<string, Raster> result = [];
        int pixels = 0;
        foreach (var group in Images.Chunk(3))
        {
            var pending = group.Select(async pair =>
            {
                try
                {
                    return (pair.Key, image: await Worker.Image(pair.Value, ct), error: "");
                }
                catch (Exception ex) when (!ct.IsCancellationRequested) { return (pair.Key, image: (Raster?)null, error: ex.Message); }
            });
            foreach (var (key, image, error) in await Task.WhenAll(pending))
            {
                if (image == null)
                {
                    Log.Add("图片解码失败 " + error);
                    continue;
                }
                int area = image.Width * image.Height;
                if (pixels + area > 12000000)
                {
                    Log.Add("页面图片面积超限");
                    continue;
                }
                result.Add(key, image);
                pixels += area;
            }
        }
        return result;
    }
    public Func<double>? EventTime
    {
        get; set;
    }
    public bool Scheduled => Live?.Scheduled == true || script?.Scheduled == true;
    public bool ResizeViewport(float width, float height)
    {
        Sheet.Viewport = Math.Clamp(width, 1, 16384);
        Sheet.ViewportHeight = Math.Clamp(height, 1, 16384);
        bool imagesChanged = UpdateResponsiveImages();
        if (Live == null) return imagesChanged;
        bool changed = Live.Step(EventTime?.Invoke() ?? 0, kind: "viewport", width: Sheet.Viewport, height: Sheet.ViewportHeight);
        if (LayoutDirty) Refresh();
        return changed || imagesChanged;
    }
    public bool LayoutDirty => Live?.Dirty == true || script?.LayoutDirty == true;
    public bool Advance(double time)
    {
        try
        {
            var change = Live?.Step(time) ?? (script?.Advance(time) == true);
            if (change && LayoutDirty)
                Refresh();
            return change;
        }
        catch (Exception ex) { Log.Add(ex.Message); return false; }
    }
    public void EnableScript(IReadOnlyDictionary<Node, string>? external = null)
    {
        Refresh(true);
        Dom.ScriptEnabled = true;
        script = new(Dom);
        RunScripts(script, Dom, external, Log);
        Refresh();
    }
    internal static bool HasPolicy(Node root) => root.Tree().Any(n => n.Tag == "meta" && n["http-equiv"].Trim().Equals("Content-Security-Policy", StringComparison.OrdinalIgnoreCase));
    internal static Node[] Classic(Node root) => root.Tree()
        .Where(n => n.Tag == "script" && n["type"].Trim().ToLowerInvariant() is "" or "text/javascript" or "application/javascript")
        .Where(n => Forms.Ancestor(n, "template") == null && Forms.Ancestor(n, "noscript") == null)
        .Take(48).OrderBy(n => n["src"] != "" && n.Attr.ContainsKey("defer")).ToArray();
    internal static Node[] ScriptNodes(Node root) => root.Tree()
        .Where(n => n.Tag == "script" && n["type"].Trim().ToLowerInvariant() is "" or "text/javascript" or "application/javascript" or "module")
        .Where(n => !n.Attr.ContainsKey("nomodule") || n["type"].Equals("module", StringComparison.OrdinalIgnoreCase))
        .Where(n => Forms.Ancestor(n, "template") == null && Forms.Ancestor(n, "noscript") == null)
        .Take(48).OrderBy(n => n["type"].Equals("module", StringComparison.OrdinalIgnoreCase) ||
            n["src"] != "" && n.Attr.ContainsKey("defer")).ToArray();
    internal static Uri ModuleAddress(Uri page, Node node, int index)
    {
        var basis = Loader.DocumentBase(page, RootOf(node));
        return node["src"] != "" && Uri.TryCreate(basis, node["src"], out var src) ? src :
            new UriBuilder(page) { Fragment = "__kit_module_" + index }.Uri;
    }
    static Node RootOf(Node n) { while (n.Parent != null) n = n.Parent; return n; }
    internal static void RunScripts(Script vm, Node root, IReadOnlyDictionary<Node, string>? external, List<string> log)
    {
        var nodes = Classic(root);
        foreach (var n in nodes)
        {
            string? code = !n.Attr.ContainsKey("src") ? n.Content : external?.GetValueOrDefault(n);
            if (code == null)
                continue;
            try
            {
                vm.Run(code);
            }
            catch (Exception ex) { log.Add(ex.Message); }
        }
        try
        {
            vm.Ready();
        }
        catch (Exception ex) { log.Add(ex.Message); }
    }
    public Uri BaseUrl => Loader.DocumentBase(Url, Dom);
    public bool Click(Node node)
    {
        bool handled = Dispatch(node, "click");
        if (DefaultPrevented)
            return true;
        if (Forms.Ancestor(node, "summary")?.Parent is { Tag: "details" } details)
        {
            if (!details.Attr.Remove("open"))
            {
                details.Attr["open"] = "";
                if (details["name"] != "")
                    foreach (var other in Dom.DocumentTree().Where(x => x.Tag == "details" && x != details && x["name"] == details["name"]).ToArray())
                        if (other.Attr.Remove("open"))
                            Dispatch(other, "toggle");
            }
            Dispatch(details, "toggle");
            return true;
        }
        return handled;
    }
    public bool DefaultPrevented
    {
        get; private set;
    }
    public bool Dispatch(Node node, string kind)
    {
        DefaultPrevented = false;
        if (script == null && Live == null)
            return false;
        try
        {
            script?.ResetDirty();
            double time = EventTime?.Invoke() ?? 0;
            script?.SyncTime(time);
            bool handled = Live?.Step(time, node, kind) ?? script!.Fire(node, kind);
            DefaultPrevented = Live?.Prevented ?? script!.Prevented;
            if (LayoutDirty)
                Refresh();
            return handled;
        }
        catch (Exception e) { Log.Add(e.Message); DefaultPrevented = true; return true; }
    }
    public string Title => Dom.DocumentTree().FirstOrDefault(n => n.Tag == "title")?.Content.Trim() is { Length: > 0 } t ? t : Url.Host;
    public static Page From(Uri url, string source)
    {
        var dom = Html.Parse(source);
        return new(url, source, dom, new Css(string.Join("\n", dom.DocumentTree().Where(n => n.Tag == "style").Select(n => n.Content))), [], []);
    }
}
public sealed partial class Loader
{
    static readonly HttpClient client = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(18),
        DefaultRequestHeaders = { { "User-Agent", "kittensurf/0.8.8" }, { "Accept-Language", "zh-CN,zh;q=0.9,en;q=0.7" } }
    };
    static readonly SemaphoreSlim requests = new(8);
    static readonly CookieContainer cookies = new();
    static readonly Dictionary<string, Dictionary<string, string>> storage = [];
    static string StorageOrigin(Uri uri) => uri.Scheme is "http" or "https" ? uri.GetLeftPart(UriPartial.Authority) : "";
    internal static Dictionary<string, string> ReadStorage(Uri uri)
    {
        lock (storage) return storage.TryGetValue(StorageOrigin(uri), out var data) ? new(data) : [];
    }
    internal static void WriteStorage(Uri uri, Dictionary<string, string> data)
    {
        string origin = StorageOrigin(uri);
        if (origin == "" || data.Count > 256 || data.Sum(p => (long)p.Key.Length + p.Value.Length) > 1048576) return;
        lock (storage)
            if (storage.Count < 128 || storage.ContainsKey(origin)) storage[origin] = new(data);
    }
    internal static string ScriptCookies(Uri uri) => uri.Scheme is "http" or "https"
        ? string.Join("; ", cookies.GetCookies(uri).Cast<Cookie>().Where(c => !c.HttpOnly).Select(c => c.Name + "=" + c.Value)) : "";
    internal static void SetScriptCookie(Uri uri, string value)
    {
        if (uri.Scheme is not ("http" or "https") || value.Length > 4096 ||
            value.Split(';').Skip(1).Any(p => p.Trim().Equals("HttpOnly", StringComparison.OrdinalIgnoreCase))) return;
        try { cookies.SetCookies(uri, value); } catch (CookieException) { }
    }
    public static void ClearCache() => ResourceCache.Clear();
    static Loader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    public static Uri Address(string input)
    {
        string s = input.Trim();
        if (s == "")
            s = "kit://home/";
        if (Path.IsPathFullyQualified(s))
            return new Uri(Path.GetFullPath(s));
        if (!s.Contains("://"))
            s = "https://" + s;
        var u = new Uri(s);
        if (u.Scheme is not ("http" or "https" or "kit" or "file") || u.UserInfo != "")
            throw new InvalidDataException("不支持该地址");
        return u;
    }
    public static Uri DocumentBase(Uri url, Node dom)
    {
        var raw = dom.DocumentTree().FirstOrDefault(n => n.Tag == "base" && n["href"] != "")?["href"];
        return raw != null && Uri.TryCreate(url, raw, out var candidate) && ResourcesAllowed(url, candidate) ? candidate : url;
    }
    public static bool ResourcesAllowed(Uri page, Uri child) => page.Scheme is "https" or "http" && page.Scheme == child.Scheme && page.Host == child.Host && page.Port == child.Port && child.UserInfo == "";
    // Passive resources only. Each redirect is checked against the document.
    public static bool AssetAllowed(Uri page, Uri child)
    {
        if (ResourcesAllowed(page, child))
            return true;
        if (page.Scheme != "https" || child.Scheme != "https" || !page.IsDefaultPort ||
            !child.IsDefaultPort || child.UserInfo != "")
            return false;
        bool Under(string zone) => child.IdnHost == zone || child.IdnHost.EndsWith("." + zone, StringComparison.OrdinalIgnoreCase);
        return page.IdnHost switch
        {
            "www.baidu.com" or "baidu.com" => Under("bdstatic.com") || Under("baidu.com"),
            "www.bing.com" or "cn.bing.com" or "bing.com" => Under("bing.com") || Under("bing.net"),
            "www.bilibili.com" or "bilibili.com" => Under("hdslb.com") || Under("biliimg.com") || Under("bilivideo.com"),
            _ => false
        };
    }
    // Classic scripts may be hosted on the site's own HTTPS CDN. Redirects
    // are checked against the same policy at every hop.
    public static bool ScriptAllowed(Uri page, Uri child) => ResourcesAllowed(page, child) ||
        page.Scheme == "https" && child.Scheme == "https" && child.IsDefaultPort && child.UserInfo == "" &&
        (page.IdnHost is "www.bilibili.com" or "bilibili.com") &&
        (child.IdnHost == "hdslb.com" || child.IdnHost.EndsWith(".hdslb.com", StringComparison.OrdinalIgnoreCase));
    static async Task<(Uri url, byte[] data, string mime, string? charset, bool allowInline)> Read(Uri url, int limit, CancellationToken ct, Uri? origin = null, bool scriptRequest = false, Action<int>? status = null, bool moduleRequest = false)
    {
        if (url.IsFile && origin == null && !url.IsUnc)
        {
            if (new FileInfo(url.LocalPath).Length > limit)
                throw new InvalidDataException("文件过大");
            return (url, await File.ReadAllBytesAsync(url.LocalPath, ct), Path.GetExtension(url.LocalPath).ToLowerInvariant() switch
            {
                ".txt" => "text/plain",
                ".png" => "image/png",
                ".gif" => "image/gif",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".bmp" => "image/bmp",
                ".svg" => "image/svg+xml",
                ".webp" => "image/webp",
                _ => "text/html"
            }, null, false);
        }
        for (int i = 0; i <= 6; i++)
        {
            if (url.Scheme is not ("http" or "https") || url.UserInfo != "" || origin != null && !(scriptRequest ? ScriptAllowed(origin, url) : AssetAllowed(origin, url)))
                throw new InvalidDataException("已阻止此资源");
            ct.ThrowIfCancellationRequested();
            var hit = origin == null || scriptRequest ? null : ResourceCache.Lookup(url, limit);
            if (hit != null && hit.Until > DateTimeOffset.UtcNow)
                return (url, hit.Data.ToArray(), hit.Mime, hit.Charset, false);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (hit?.Tag != null)
                request.Headers.IfNoneMatch.Add(hit.Tag);
            bool sameOrigin = origin == null || ResourcesAllowed(origin, url);
            if (sameOrigin && cookies.GetCookieHeader(url) is { Length: > 0 } cookie)
                request.Headers.TryAddWithoutValidation("Cookie", cookie);
            if (moduleRequest && origin != null)
                request.Headers.TryAddWithoutValidation("Origin", origin.GetLeftPart(UriPartial.Authority));
            using var res = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (res.StatusCode == HttpStatusCode.NotModified && hit?.Tag != null)
            {
                ResourceCache.Store(url, res, hit.Data, hit.Mime, hit.Charset);
                return (url, hit.Data.ToArray(), hit.Mime, hit.Charset, false);
            }
            if ((int)res.StatusCode is 301 or 302 or 303 or 307 or 308 && res.Headers.Location != null)
            {
                var next = new Uri(url, res.Headers.Location);
                if (url.Scheme == "https" && next.Scheme != "https")
                    throw new InvalidDataException("已阻止 HTTPS 降级");
                url = next;
                continue;
            }
            if (moduleRequest && origin != null && !sameOrigin &&
                (!res.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowed) ||
                 !allowed.Any(v => v == "*" || v == origin.GetLeftPart(UriPartial.Authority))))
                throw new InvalidDataException("模块跨域访问未获授权");
            if (sameOrigin && res.Headers.TryGetValues("Set-Cookie", out var setCookies))
                foreach (string value in setCookies)
                    try { cookies.SetCookies(url, value); } catch (CookieException) { }
            if (status == null)
                res.EnsureSuccessStatusCode();
            else
                status((int)res.StatusCode);
            await res.Content.LoadIntoBufferAsync(limit, ct);
            var type = res.Content.Headers.ContentType;
            var data = await res.Content.ReadAsByteArrayAsync(ct);
            var mime = type?.MediaType ?? "text/html";
            if (!scriptRequest && origin != null && res.StatusCode == HttpStatusCode.OK)
                ResourceCache.Store(url, res, data.ToArray(), mime, type?.CharSet);
            return (url, data, mime, type?.CharSet, !res.Headers.Contains("Content-Security-Policy"));
        }
        throw new InvalidDataException("重定向过多");
    }
    static string Decode(byte[] data, string? name)
    {
        if (string.IsNullOrEmpty(name))
            name = Regex.Match(Encoding.ASCII.GetString(data, 0, Math.Min(1024, data.Length)), """charset\s*=\s*["']?([\w-]+)""", RegexOptions.IgnoreCase).Groups[1].Value;
        Encoding enc = Encoding.UTF8;
        if (!string.IsNullOrEmpty(name))
            try
            {
                enc = Encoding.GetEncoding(name.Trim('"', '\''));
            }
            catch (ArgumentException) { }
        using var r = new StreamReader(new MemoryStream(data), enc, true);
        return r.ReadToEnd();
    }
    // Only sibling resources with known file types are available to file pages.
    static bool Sibling(Uri page, Uri child, bool css)
    {
        if (!page.IsFile || !child.IsFile || page.IsUnc || child.IsUnc)
            return false;
        var path = child.LocalPath;
        if (Path.GetDirectoryName(path) != Path.GetDirectoryName(page.LocalPath) || Path.GetFileName(path).Contains(':'))
            return false;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (!(css ? ext == ".css" : ext is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".svg" or ".webp"))
            return false;
        return File.Exists(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
    }
    public static string? SourceCandidate(string spec, double scale, float viewportWidth = 1024, float viewportHeight = 768, string sizes = "")
    {
        if (spec.Length > 16384 || !double.IsFinite(scale) || scale <= 0) return null;
        float sourceSize = Math.Max(1, viewportWidth);
        foreach (string rawSize in CssSyntax.Split(sizes, ',').Take(32))
        {
            string item = rawSize.Trim();
            if (item.Length == 0) continue;
            int depth = 0, split = -1;
            for (int i = 0; i < item.Length; i++)
            {
                if (item[i] == '(') depth++;
                else if (item[i] == ')') depth--;
                else if (depth == 0 && char.IsWhiteSpace(item[i])) split = i;
            }
            string condition = split < 0 ? "" : item[..split].Trim();
            string length = split < 0 ? item : item[(split + 1)..].Trim();
            if (condition.Length != 0 && !Css.MediaMatches(condition, viewportWidth, viewportHeight)) continue;
            float value;
            if (length.EndsWith("vw", StringComparison.OrdinalIgnoreCase) && float.TryParse(length[..^2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float vw))
                value = viewportWidth * vw / 100;
            else if (length.EndsWith("vh", StringComparison.OrdinalIgnoreCase) && float.TryParse(length[..^2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float vh))
                value = viewportHeight * vh / 100;
            else value = Style.Length(length, viewportWidth, 16, 0);
            if (value > 0 && float.IsFinite(value)) { sourceSize = value; break; }
        }
        var options = new SortedDictionary<double, string>();
        int pos = 0, count = 0;
        while (pos < spec.Length && count++ < 64)
        {
            while (pos < spec.Length && (char.IsWhiteSpace(spec[pos]) || spec[pos] == ',')) pos++;
            if (pos >= spec.Length) break;
            int start = pos;
            while (pos < spec.Length && !char.IsWhiteSpace(spec[pos])) pos++;
            string url = spec[start..pos];
            bool ended = url.EndsWith(',');
            if (ended) url = url.TrimEnd(',');
            string descriptor = "";
            if (!ended)
            {
                while (pos < spec.Length && char.IsWhiteSpace(spec[pos])) pos++;
                start = pos;
                while (pos < spec.Length && spec[pos] != ',') pos++;
                descriptor = spec[start..pos].Trim();
                if (pos < spec.Length) pos++;
            }
            if (url.Length == 0 || descriptor.Contains(' ') || descriptor.Contains('\t') || descriptor.Contains('\n')) continue;
            double candidate = 1;
            if (descriptor.Length > 0)
            {
                if (descriptor.EndsWith('x') && double.TryParse(descriptor[..^1], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double density)) candidate = density;
                else if (descriptor.EndsWith('w') && int.TryParse(descriptor[..^1], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out int pixels)) candidate = pixels / (double)sourceSize;
                else continue;
            }
            if (candidate > 0 && double.IsFinite(candidate)) options.TryAdd(candidate, url);
        }
        return options.FirstOrDefault(p => p.Key >= scale).Value ?? options.LastOrDefault().Value;
    }
    internal static string? SelectImage(Node node, double density, float width, float height)
    {
        string srcset = node["srcset"], sizes = node["sizes"];
        if (node.Parent?.Tag == "picture")
        {
            var source = node.Parent.Children.TakeWhile(n => n != node).FirstOrDefault(n => n.Tag == "source" &&
                (n["media"] == "" || Css.MediaMatches(n["media"], width, height)) &&
                n["type"] is "" or "image/png" or "image/jpeg" or "image/gif" or "image/webp" && n["srcset"] != "");
            if (source != null) { srcset = source["srcset"]; if (source["sizes"] != "") sizes = source["sizes"]; }
        }
        if (srcset != "" && SourceCandidate(srcset, density, width, height, sizes) is { } selected) return selected;
        if (node["src"] == "" || node["src"].StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            foreach (var lazy in new[] { "data-src", "data-original", "data-lazy-src" })
                if (node[lazy] != "") return node[lazy];
        return null;
    }
    // Only the broker fetches scripts. The worker receives source bytes, never a URL to open.
    static async Task<Dictionary<int, string>> ExternalScripts(Uri page, Node root, List<string> log, CancellationToken token)
    {
        var baseUri = DocumentBase(page, root);
        var nodes = Page.ScriptNodes(root);
        var pending = new Dictionary<Uri, Task<string?>>();
        var slots = new List<(int index, Task<string?> source)>();
        using var gate = new SemaphoreSlim(3);
        async Task<string?> Get(Uri url, bool module)
        {
            await gate.WaitAsync(token);
            try
            {
                await requests.WaitAsync(token);
                try
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                    limit.CancelAfter(9000);
                    var result = await Read(url, module ? PageModuleLoader.MaxModule : 1048576, limit.Token, page, true, moduleRequest: module);
                    if (result.mime is not ("application/javascript" or "text/javascript"))
                        return null;
                    string js = Decode(result.data, result.charset);
                    return js.Length <= (module ? PageModuleLoader.MaxModule : 1048576) ? js : null;
                }
                finally { requests.Release(); }
            }
            catch (Exception) when (!token.IsCancellationRequested) { return null; }
            finally { gate.Release(); }
        }
        for (int i = 0; i < nodes.Length; i++)
        {
            Node n = nodes[i];
            if (n["src"].Length is 0 or > 4096 || n.Attr.ContainsKey("integrity") || !Uri.TryCreate(baseUri, n["src"], out var target) || !ScriptAllowed(page, target))
                continue;
            if (!pending.TryGetValue(target, out var task))
            {
                if (pending.Count >= 24)
                    continue;
                pending[target] = task = Get(target, n["type"].Equals("module", StringComparison.OrdinalIgnoreCase));
            }
            slots.Add((i, task));
        }
        await Task.WhenAll(pending.Values);
        Dictionary<int, string> output = [];
        int total = 0, moduleTotal = 0;
        foreach (var slot in slots)
            if (await slot.source is { } code && (nodes[slot.index]["type"].Equals("module", StringComparison.OrdinalIgnoreCase)
                ? moduleTotal + code.Length <= PageModuleLoader.MaxGraph : total + code.Length <= 4 * 1024 * 1024))
            {
                output[slot.index] = code;
                if (nodes[slot.index]["type"].Equals("module", StringComparison.OrdinalIgnoreCase)) moduleTotal += code.Length;
                else total += code.Length;
            }
        log.Add($"经典脚本候选 {nodes.Length}，外部脚本读取 {output.Count}，共 {total} 字符");
        return output;
    }
    static async Task<string> ExpandStyles(Uri page, Uri basis, string css, CancellationToken token,
        HashSet<string>? visited = null, int depth = 0)
    {
        css = Regex.Replace(css, """^\s*@charset\s+["'][^"']+["']\s*;""", "",
            RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
        visited ??= new(StringComparer.Ordinal) { basis.AbsoluteUri };
        if (depth >= 5 || css.Length > 1000000) return CssResources.Resolve(css, basis);
        var result = new StringBuilder();
        int offset = 0;
        for (int n = 0; n < 16; n++)
        {
            var match = CssResources.Import.Match(css, offset);
            if (!match.Success) break;
            offset = match.Index + match.Length;
            string raw = Enumerable.Range(1, 5).Select(i => match.Groups[i]).First(g => g.Success).Value;
            string condition = match.Groups[6].Value.Trim();
            if (!Uri.TryCreate(basis, raw, out var target) || !visited.Add(target.AbsoluteUri)) continue;
            try
            {
                bool sibling = Sibling(page, target, true);
                if (!sibling && !AssetAllowed(page, target)) continue;
                var response = await Read(target, 1000000, token, sibling ? null : page);
                if (!sibling && response.mime != "text/css") continue;
                string child = await ExpandStyles(page, response.url, Decode(response.data, response.charset), token, visited, depth + 1);
                if (condition.StartsWith("layer(", StringComparison.OrdinalIgnoreCase))
                {
                    int close = condition.IndexOf(')');
                    if (close > 6)
                    {
                        string name = condition[6..close].Trim();
                        condition = condition[(close + 1)..].Trim();
                        if (condition != "") child = "@media " + condition + "{" + child + "}";
                        child = "@layer " + name + "{" + child + "}";
                        condition = "";
                    }
                }
                else if (condition == "layer") { child = "@layer{" + child + "}"; condition = ""; }
                if (condition != "") child = "@media " + condition + "{" + child + "}";
                if (result.Length + child.Length <= 3000000) result.AppendLine(child);
            }
            catch (Exception) when (!token.IsCancellationRequested) { }
            finally { visited.Remove(target.AbsoluteUri); }
        }
        if (result.Length + css.Length <= 3000000) result.Append(CssResources.Resolve(css[offset..], basis));
        return result.ToString();
    }
    // Stylesheets must be available to synchronous getComputedStyle calls
    // made by classic scripts. Reuse the same bytes for the display cascade.
    static async Task<Dictionary<string, string>> PreloadStyles(Uri page, Node root, CancellationToken token)
    {
        var basis = DocumentBase(page, root);
        var keys = root.DocumentTree().Where(n => n.Tag == "link" && !n.Attr.ContainsKey("disabled") &&
            n["rel"].Split().Contains("stylesheet", StringComparer.OrdinalIgnoreCase) &&
            !n["rel"].Contains("alternate", StringComparison.OrdinalIgnoreCase))
            .Select(n => n["href"]).Where(k => k.Length is > 0 and <= 4096).Distinct().Take(64).ToArray();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(12000);
        using var gate = new SemaphoreSlim(4);
        async Task<(string key, string? text)> Get(string key)
        {
            try
            {
                await gate.WaitAsync(budget.Token);
                try
                {
                    if (!Uri.TryCreate(basis, key, out var child)) return (key, null);
                    bool sibling = Sibling(page, child, true);
                    if (!sibling && !AssetAllowed(page, child)) return (key, null);
                    await requests.WaitAsync(budget.Token);
                    try
                    {
                        var res = await Read(child, 1000000, budget.Token, sibling ? null : page);
                        return (key, sibling || res.mime == "text/css" ?
                            await ExpandStyles(page, res.url, Decode(res.data, res.charset), budget.Token) : null);
                    }
                    finally { requests.Release(); }
                }
                finally { gate.Release(); }
            }
            catch (Exception) when (!token.IsCancellationRequested) { return (key, null); }
        }
        var result = await Task.WhenAll(keys.Select(Get));
        var sheets = result.Where(x => x.text != null).ToDictionary(x => x.key, x => x.text!);
        foreach (var node in root.DocumentTree().Where(n => n.Tag == "style" && n.Content.Contains("@import", StringComparison.OrdinalIgnoreCase)).Take(16))
            sheets["\0" + node.Content] = await ExpandStyles(page, basis, node.Content, budget.Token);
        return sheets;
    }
    static async Task<Dictionary<string, string>> ModuleSources(Uri page, Node root,
        Dictionary<int, string> files, CancellationToken token)
    {
        Dictionary<string, string> sources = [];
        var nodes = Page.ScriptNodes(root);
        for (int i = 0; i < nodes.Length; i++)
        {
            var n = nodes[i];
            if (!n["type"].Equals("module", StringComparison.OrdinalIgnoreCase)) continue;
            string? code = n["src"] == "" ? n.Content : files.GetValueOrDefault(i);
            if (code == null || code.Length > PageModuleLoader.MaxModule) continue;
            sources[Page.ModuleAddress(page, n, i).AbsoluteUri] = code;
        }
        HashSet<string> scanned = [];
        int total = sources.Values.Sum(v => v.Length);
        for (int depth = 0; depth < 12 && sources.Count < 48 && total <= PageModuleLoader.MaxGraph; depth++)
        {
            var batch = sources.Where(p => !scanned.Contains(p.Key)).ToDictionary();
            if (batch.Count == 0) break;
            foreach (var key in batch.Keys) scanned.Add(key);
            Dictionary<string, string[]> imports;
            try { imports = await Worker.ScanModules(batch, token); }
            catch (Exception) when (!token.IsCancellationRequested) { break; }
            foreach (var (key, specs) in imports)
            foreach (var spec in specs)
            {
                if (!(spec.StartsWith("./", StringComparison.Ordinal) || spec.StartsWith("../", StringComparison.Ordinal) ||
                    spec.StartsWith('/') || Uri.TryCreate(spec, UriKind.Absolute, out _)) ||
                    !Uri.TryCreate(new Uri(key), spec, out var target) || sources.ContainsKey(target.AbsoluteUri) ||
                    sources.Count >= 48 || total >= PageModuleLoader.MaxGraph) continue;
                try
                {
                    string code;
                    if (page.IsFile)
                    {
                        if (!target.IsFile || target.IsUnc || Path.GetDirectoryName(target.LocalPath) != Path.GetDirectoryName(page.LocalPath) ||
                            !target.LocalPath.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ||
                            new FileInfo(target.LocalPath) is not { Exists: true, Length: <= PageModuleLoader.MaxModule } info ||
                            info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                        code = await File.ReadAllTextAsync(target.LocalPath, token);
                    }
                    else
                    {
                        if (!ScriptAllowed(page, target)) continue;
                        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                        limit.CancelAfter(6000);
                        var response = await Read(target, PageModuleLoader.MaxModule, limit.Token, page, true, moduleRequest: true);
                        if (response.mime is not ("application/javascript" or "text/javascript")) continue;
                        code = Decode(response.data, response.charset);
                    }
                    if (total + code.Length <= PageModuleLoader.MaxGraph)
                    { sources[target.AbsoluteUri] = code; total += code.Length; }
                }
                catch (Exception) when (!token.IsCancellationRequested) { }
            }
        }
        return sources;
    }
    public static async Task<Page> Load(Uri url, CancellationToken ct, bool localScript = false, double density = 1, bool webScript = false, bool legacyScript = false, float viewportWidth = 1024, float viewportHeight = 768)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var token = timeout.Token;
        if (url.Scheme == "kit")
            return Demo.Open(url);
        var r = await Read(url, 3000000, token);
        url = r.url;
        if (r.mime is "image/png" or "image/jpeg" or "image/gif" or "image/bmp" or "image/svg+xml" or "image/webp")
        {
            if (r.data.Length > 2000000)
                throw new InvalidDataException("图片超出 2 MB 限制");
            var standalone = Page.From(url, "<title>Image</title><body><img src='image' alt='Image'></body>");
            standalone.Images["image"] = r.data;
            return standalone;
        }
        var source = Decode(r.data, r.charset);
        if (r.mime == "text/plain")
            source = "<pre>" + WebUtility.HtmlEncode(source) + "</pre>";
        else if (r.mime is not ("text/html" or "application/xhtml+xml"))
            throw new InvalidDataException("暂不支持 " + r.mime);
        var log = new List<string>();
        var root = await Worker.Parse(source, token);
        Worker.Session? live = null;
        Dictionary<string, string> preloaded = [];
        try
        {
            if (webScript && url.Scheme is "https" or "http")
            {
                if (!r.allowInline || Page.HasPolicy(root))
                    log.Add("检测到 CSP，未执行网页脚本");
                else
                {
                    using var init = CancellationTokenSource.CreateLinkedTokenSource(token);
                    try
                    {
                        preloaded = await PreloadStyles(url, root, token);
                        var files = await ExternalScripts(url, root, log, token);
                        var modules = legacyScript ? new Dictionary<string, string>() : await ModuleSources(url, root, files, token);
                        init.CancelAfter(25000);
                        live = await Task.Run(() => new Worker.Session(url, source, files, log, init.Token, useJint: !legacyScript,
                            styles: preloaded, viewportWidth: viewportWidth, viewportHeight: viewportHeight, modules: modules), init.Token);
                        root = live.Root;
                    }
                    catch (Exception) when (!token.IsCancellationRequested)
                    {
                        log.Add("脚本初始化失败，保留静态文档");
                    }
                }
            }
            var documentBase = DocumentBase(url, root);
            var images = new Dictionary<string, byte[]>();
            var styles = new StringBuilder();
            Dictionary<string, string> external = [];
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
            budget.CancelAfter(16000);
            using var perPage = new SemaphoreSlim(4);
            var downloads = new Dictionary<(Uri, bool), Task<(string? style, byte[]? data, string? error)>>();
            var ordered = new List<(string key, string media, Task<(string? style, byte[]? data, string? error)> item)>();
            async Task<(string?, byte[]?, string?)> Fetch(Uri child, bool css, bool sibling)
            {
                try
                {
                    await perPage.WaitAsync(budget.Token);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { return (null, null, "资源等待超时"); }
                try
                {
                    await requests.WaitAsync(budget.Token);
                    try
                    {
                        for (int attempt = 0; ; attempt++)
                        {
                            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
                            deadline.CancelAfter(css ? 7200 : 4800);
                            try
                            {
                                var a = await Read(child, css ? 1000000 : 2000000, deadline.Token, sibling ? null : url);
                                if (css && (sibling || a.mime == "text/css"))
                                    return (await ExpandStyles(url, a.url, Decode(a.data, a.charset), deadline.Token), null, null);
                                if (!css && (sibling || a.mime is "image/png" or "image/jpeg" or "image/gif" or "image/bmp" or "image/svg+xml" or "image/webp"))
                                    return (null, a.data, null);
                                return (null, null, "不支持的资源类型");
                            }
                            catch (Exception e) when (!sibling && attempt == 0 && !budget.IsCancellationRequested &&
                                (e is OperationCanceledException || e is HttpRequestException { StatusCode: null or HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout }))
                            {
                                await Task.Delay(200, budget.Token);
                            }
                        }
                    }
                    finally { requests.Release(); }
                }
                catch (Exception ex) when (!token.IsCancellationRequested) { return (null, null, ex.Message); }
                finally { perPage.Release(); }
            }
            // Keep cascade order independent of HTTP completion order.
            foreach (var node in root.Tree())
            {
                if (Forms.Ancestor(node, "template") != null)
                    continue;
                if (node.Tag == "style")
                {
                    string content = node.Content;
                    if (content.Contains("@import", StringComparison.OrdinalIgnoreCase))
                    {
                        string inlineKey = "\0" + content;
                        if (!preloaded.TryGetValue(inlineKey, out var expanded))
                            expanded = await ExpandStyles(url, documentBase, content, budget.Token);
                        external[inlineKey] = expanded;
                        content = expanded;
                    }
                    ordered.Add(("", node["media"], Task.FromResult<(string?, byte[]?, string?)>((content, null, null))));
                    continue;
                }
                bool css = node.Tag == "link" && node["rel"].Split().Contains("stylesheet", StringComparer.OrdinalIgnoreCase);
                if (!css && node.Tag != "img")
                    continue;
                if (css && (node.Attr.ContainsKey("disabled") || node["rel"].Contains("alternate", StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (!css) node.SelectedImage = SelectImage(node, density, viewportWidth, viewportHeight);
                string key = css ? node["href"] : node.ImageSource;
                if (!css && key.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = key.IndexOf(',');
                    if (comma > 0 && comma < 64 && key.Length < 2700000 && images.Count < 20 && key[..comma].ToLowerInvariant() is "data:image/png;base64" or "data:image/jpeg;base64" or "data:image/gif;base64" or "data:image/bmp;base64" or "data:image/webp;base64")
                    {
                        try
                        {
                            images.TryAdd(key, Convert.FromBase64String(key[(comma + 1)..]));
                        }
                        catch (FormatException) { log.Add("无效的内嵌图片"); }
                    }
                    continue;
                }
                if (css && preloaded.TryGetValue(key, out var cachedStyle))
                {
                    ordered.Add((key, node["media"], Task.FromResult<(string?, byte[]?, string?)>((cachedStyle, null, null))));
                    continue;
                }
                if (key.Length is 0 or > 4096 || !Uri.TryCreate(documentBase, key, out var child))
                    continue;
                if (!downloads.TryGetValue((child, css), out var task))
                {
                    if (downloads.Keys.Count(k => k.Item2 == css) >= (css ? 64 : 24))
                        continue;
                    try
                    {
                        bool sibling = Sibling(url, child, css);
                        if (!sibling && !AssetAllowed(url, child))
                            continue;
                        task = Fetch(child, css, sibling);
                        downloads[(child, css)] = task;
                    }
                    catch (Exception ex) { log.Add(ex.Message); continue; }
                }
                ordered.Add((key, node["media"], task));
            }
            await Task.WhenAll(downloads.Values);
            token.ThrowIfCancellationRequested();
            int total = images.Values.Sum(v => v.Length);
            foreach (var (key, media, item) in ordered)
            {
                var (style, data, error) = await item;
                if (error != null)
                {
                    if (log.Count < 64)
                        log.Add(key + " " + error);
                    continue;
                }
                if (data != null && !images.ContainsKey(key) && total + data.Length <= 12000000)
                {
                    images[key] = data;
                    total += data.Length;
                }
                if (style != null && key != "")
                    external[key] = style;
                if (style != null && styles.Length + style.Length <= 3000000)
                    styles.AppendLine(media.Length is > 0 and < 256 && media.IndexOfAny(['{', '}']) < 0 ? "@media " + media + " {" + style + "}" : style);
            }
            // CSS image references share the passive image policy and page budget.
            // External sheets have already had their URLs resolved against their own URL.
            var backgroundUrls = external.Values.Concat(root.DocumentTree().Where(n => n.Tag == "style")
                    .Select(n => n.Content)).Concat(root.DocumentTree().Where(n => n.Attr.ContainsKey("style"))
                    .Select(n => n["style"])).SelectMany(CssResources.Urls).Where(k =>
                    !Regex.IsMatch(k, @"\.(?:woff2?|ttf|otf|eot)(?:[?#]|$)", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking))
                    .Distinct().Take(24).ToArray();
            foreach (string key in backgroundUrls)
            {
                if (images.ContainsKey(key) || !Uri.TryCreate(documentBase, key, out var child)) continue;
                if (!downloads.TryGetValue((child, false), out var task))
                {
                    bool sibling = Sibling(url, child, false);
                    if ((!sibling && !AssetAllowed(url, child)) || downloads.Keys.Count(k => !k.Item2) >= 48) continue;
                    task = Fetch(child, false, sibling);
                    downloads[(child, false)] = task;
                }
                var (_, data, error) = await task;
                if (data != null && total + data.Length <= 12000000)
                {
                    images[key] = data;
                    total += data.Length;
                }
                else if (error != null && log.Count < 64) log.Add(key + " " + error);
            }
            root.ScriptEnabled = live != null;
            var page = new Page(url, source, root, new Css(styles.ToString()) { Viewport = viewportWidth, ViewportHeight = viewportHeight }, images, log)
                { Live = live, External = external, ImageDensity = density };
            if (live != null)
                page.Refresh(true);
            if (localScript && url.IsFile)
            {
                Dictionary<int, string> scripts = [];
                var classic = Page.ScriptNodes(root);
                for (int i = 0; i < classic.Length; i++)
                {
                    var n = classic[i];
                    if (n["src"] == "") continue;
                    if (!Uri.TryCreate(url, n["src"], out var child) || !child.IsFile || child.IsUnc)
                        continue;
                    string path = child.LocalPath;
                    if (Path.GetDirectoryName(path) != Path.GetDirectoryName(url.LocalPath) || Path.GetFileName(path).Contains(':') || !path.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
                        continue;
                    try
                    {
                        var file = new FileInfo(path);
                        if (file.Exists && file.Length <= (n["type"].Equals("module", StringComparison.OrdinalIgnoreCase) ? PageModuleLoader.MaxModule : 1048576) && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                            scripts[i] = await File.ReadAllTextAsync(path, token);
                    }
                    catch (IOException ex) { log.Add(ex.Message); }
                }
                if (!Page.HasPolicy(root))
                {
                    using var init = CancellationTokenSource.CreateLinkedTokenSource(token);
                    preloaded = await PreloadStyles(url, root, token);
                    var modules = legacyScript ? new Dictionary<string, string>() : await ModuleSources(url, root, scripts, token);
                    init.CancelAfter(25000);
                    live = await Task.Run(() => new Worker.Session(url, source, scripts, log, init.Token, useJint: !legacyScript,
                        styles: preloaded, viewportWidth: viewportWidth, viewportHeight: viewportHeight, modules: modules), init.Token);
                    live.Root.ScriptEnabled = true;
                    page = page with { Dom = live.Root, Live = live };
                    page.Refresh(true);
                }
                else log.Add("检测到 CSP，未执行本地脚本");
            }
            return page;
        }
        catch { live?.Dispose(); throw; }
    }
}
public class History
{
    readonly List<Uri> entries = [];
    int index = -1;
    public IReadOnlyList<Uri> Entries => entries.AsReadOnly();
    public int Current => index;
    public bool Back => index > 0;
    public bool Forward => index + 1 < entries.Count;
    public void Push(Uri url)
    {
        if (index >= 0 && entries[index] == url && entries[index].Fragment == url.Fragment)
            return;
        entries.RemoveRange(index + 1, entries.Count - index - 1);
        entries.Add(url);
        index++;
        if (entries.Count > 200)
        {
            entries.RemoveAt(0);
            index--;
        }
    }
    public Uri Move(int delta) => entries[index = Math.Clamp(index + delta, 0, entries.Count - 1)];
}
