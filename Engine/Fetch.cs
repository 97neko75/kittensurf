namespace Kit;

internal record Request(int Id, string Url, string Method = "GET", string? Headers = null, string? Body = null, string Credentials = "same-origin");
internal record Reply(int Id, string Url, int Status, string Body, string ContentType = "", Dictionary<string, string>? Headers = null);
public sealed partial class Script
{
    internal List<Request> Outbox = [];
    readonly Dictionary<int, Future> waiting = [];
    int serial;
    internal bool Online;
    sealed record Response(Reply Data)
    {
        public bool Used;
    }
    Future Fetch(object[] args)
    {
        if (!Online || args.Length != 1 || args[0] is not string url || url.Length > 4096 || serial == int.MaxValue || waiting.Count >= 64)
            return Promise("reject", ["fetch unavailable"]);
        var f = new Future();
        waiting.Add(++serial, f);
        Outbox.Add(new(serial, url));
        return f;
    }
    internal void Receive(Reply reply)
    {
        if (!waiting.Remove(reply.Id, out var f))
            return;
        budget = 40000;
        depth = 0;
        if (reply.Status == 0)
            Settle(f, "Network error", true);
        else
            Settle(f, new Response(reply));
        Drain();
    }
    object ReadResponse(Response response, string member)
    {
        var data = response.Data;
        switch (member)
        {
            case "ok":
                return data.Status is >= 200 and <= 299;
            case "status":
                return (double)data.Status;
            case "url":
                return data.Url;
            case "bodyUsed":
                return response.Used;
            case "text":
            case "json":
                if (response.Used)
                    return Promise("reject", ["Body already read"]);
                response.Used = true;
                try
                {
                    return Promise("resolve", [member == "text" ? data.Body : ParseJson(data.Body)]);
                }
                catch (System.Text.Json.JsonException) { return Promise("reject", ["Invalid JSON"]); }
            default:
                throw new InvalidDataException("Response 成员未实现");
        }
    }
}
public sealed partial class Loader
{
    static bool CorsAllows(HttpResponseMessage response, Uri origin, bool credentials)
    {
        if (!response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values)) return false;
        string expected = origin.GetLeftPart(UriPartial.Authority);
        bool matches = values.Any(value => value == expected || !credentials && value == "*");
        return matches && (!credentials || response.Headers.TryGetValues("Access-Control-Allow-Credentials", out var allow) &&
            allow.Any(value => value.Equals("true", StringComparison.OrdinalIgnoreCase)));
    }

    internal static async Task<Reply> Download(Uri origin, Uri basis, Request call, CancellationToken ct)
    {
        try
        {
            if (call.Url.Length > 4096 || !Uri.TryCreate(basis, call.Url, out var target) ||
                target.Scheme is not ("http" or "https") || target.UserInfo != "" ||
                call.Method is not ("GET" or "HEAD" or "POST" or "PUT" or "PATCH" or "DELETE") ||
                call.Credentials is not ("omit" or "same-origin" or "include") ||
                (call.Body?.Length ?? 0) > 65536 || (call.Headers?.Length ?? 0) > 16384)
                throw new InvalidDataException();
            var headers = call.Headers == null ? new Dictionary<string, string>() :
                System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(call.Headers) ?? [];
            if (headers.Count > 32) throw new InvalidDataException();
            foreach (var (key, value) in headers)
                if (key.Length is 0 or > 128 || value.Length > 4096 || value.Contains('\r') || value.Contains('\n') ||
                    !System.Text.RegularExpressions.Regex.IsMatch(key, "^[!#$%&'*+.^_`|~0-9A-Za-z-]+$") ||
                    key.Equals("cookie", StringComparison.OrdinalIgnoreCase) || key.Equals("host", StringComparison.OrdinalIgnoreCase) ||
                    key.Equals("origin", StringComparison.OrdinalIgnoreCase) || key.Equals("content-length", StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith("sec-", StringComparison.OrdinalIgnoreCase) || key.StartsWith("proxy-", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(15000);
            await requests.WaitAsync(limit.Token).ConfigureAwait(false);
            try
            {
                string method = call.Method;
                for (int hop = 0; hop <= 5; hop++)
                {
                    bool same = ResourcesAllowed(origin, target);
                    bool credentials = call.Credentials == "include" || same && call.Credentials == "same-origin";
                    bool api = origin.Scheme == "https" && target.Scheme == "https" && target.IsDefaultPort &&
                        (origin.IdnHost is "www.bilibili.com" or "bilibili.com") && target.IdnHost == "api.bilibili.com";
                    bool localPeer = origin.IsLoopback && target.IsLoopback;
                    if (!same && !AssetAllowed(origin, target) && !api && !localPeer) throw new InvalidDataException();
                    if (origin.Scheme == "https" && target.Scheme != "https") throw new InvalidDataException();
                    bool SimpleHeader(KeyValuePair<string, string> item)
                    {
                        if (item.Key.Equals("accept", StringComparison.OrdinalIgnoreCase) || item.Key.Equals("accept-language", StringComparison.OrdinalIgnoreCase) ||
                            item.Key.Equals("content-language", StringComparison.OrdinalIgnoreCase)) return item.Value.Length <= 128;
                        if (!item.Key.Equals("content-type", StringComparison.OrdinalIgnoreCase)) return false;
                        string mime = item.Value.Split(';')[0].Trim();
                        return mime.Equals("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) ||
                            mime.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase) || mime.Equals("text/plain", StringComparison.OrdinalIgnoreCase);
                    }
                    var unsafeHeaders = headers.Where(item => !SimpleHeader(item)).Select(item => item.Key.ToLowerInvariant()).Distinct().Order().ToArray();
                    if (!same && (method is not ("GET" or "HEAD" or "POST") || unsafeHeaders.Length > 0))
                    {
                        using var preflight = new HttpRequestMessage(HttpMethod.Options, target);
                        preflight.Headers.TryAddWithoutValidation("Origin", origin.GetLeftPart(UriPartial.Authority));
                        preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Method", method);
                        if (unsafeHeaders.Length != 0) preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", string.Join(", ", unsafeHeaders));
                        using var preflightResponse = await client.SendAsync(preflight, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
                        if (!preflightResponse.IsSuccessStatusCode || !CorsAllows(preflightResponse, origin, credentials) ||
                            !preflightResponse.Headers.TryGetValues("Access-Control-Allow-Methods", out var methods) ||
                            !methods.SelectMany(value => value.Split(',')).Any(value => value.Trim().Equals(method, StringComparison.OrdinalIgnoreCase) || !credentials && value.Trim() == "*"))
                            throw new InvalidDataException();
                        if (unsafeHeaders.Length > 0 && (!preflightResponse.Headers.TryGetValues("Access-Control-Allow-Headers", out var allowedHeaders) ||
                            unsafeHeaders.Any(header => !allowedHeaders.SelectMany(value => value.Split(',')).Any(value =>
                                value.Trim().Equals(header, StringComparison.OrdinalIgnoreCase) || !credentials && value.Trim() == "*"))))
                            throw new InvalidDataException();
                    }
                    using var request = new HttpRequestMessage(new HttpMethod(method), target);
                    if (credentials && cookies.GetCookieHeader(target) is { Length: > 0 } cookie)
                        request.Headers.TryAddWithoutValidation("Cookie", cookie);
                    if (!same) request.Headers.TryAddWithoutValidation("Origin", origin.GetLeftPart(UriPartial.Authority));
                    if (method is not ("GET" or "HEAD") && call.Body != null)
                        request.Content = new StringContent(call.Body, System.Text.Encoding.UTF8);
                    foreach (var (key, value) in headers)
                    {
                        if (key.Equals("content-type", StringComparison.OrdinalIgnoreCase))
                        {
                            if (request.Content != null && System.Net.Http.Headers.MediaTypeHeaderValue.TryParse(value, out var type))
                                request.Content.Headers.ContentType = type;
                        }
                        else request.Headers.TryAddWithoutValidation(key, value);
                    }
                    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
                    if (!same && !CorsAllows(response, origin, credentials)) throw new InvalidDataException();
                    if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location != null)
                    {
                        var next = new Uri(target, response.Headers.Location);
                        if (next.Scheme is not ("http" or "https") || next.UserInfo != "" ||
                            target.Scheme == "https" && next.Scheme != "https" || !ResourcesAllowed(target, next)) throw new InvalidDataException();
                        if ((int)response.StatusCode == 303 || (int)response.StatusCode is 301 or 302 && method == "POST") method = "GET";
                        target = next;
                        continue;
                    }
                    if (credentials && response.Headers.TryGetValues("Set-Cookie", out var setCookies))
                        foreach (string value in setCookies)
                            try { cookies.SetCookies(target, value); } catch (System.Net.CookieException) { }
                    HashSet<string> exposed = new(StringComparer.OrdinalIgnoreCase)
                    { "cache-control", "content-language", "content-length", "content-type", "expires", "last-modified", "pragma" };
                    bool allExposed = false;
                    if (!same && response.Headers.TryGetValues("Access-Control-Expose-Headers", out var exposedValues))
                        foreach (var name in exposedValues.SelectMany(value => value.Split(',')).Select(value => value.Trim()))
                            if (name == "*" && !credentials) allExposed = true; else exposed.Add(name);
                    var responseHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var header in response.Headers.Concat(response.Content.Headers))
                        if (!header.Key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase) &&
                            !header.Key.Equals("Set-Cookie2", StringComparison.OrdinalIgnoreCase) && (same || allExposed || exposed.Contains(header.Key)))
                            responseHeaders[header.Key.ToLowerInvariant()] = string.Join(", ", header.Value);
                    await response.Content.LoadIntoBufferAsync(131072, limit.Token).ConfigureAwait(false);
                    var data = await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false);
                    return new(call.Id, target.AbsoluteUri, (int)response.StatusCode,
                        System.Text.Encoding.UTF8.GetString(data).TrimStart('\uFEFF'), response.Content.Headers.ContentType?.ToString() ?? "", responseHeaders);
                }
                throw new InvalidDataException();
            }
            finally { requests.Release(); }
        }
        catch (Exception) { }
        return new(call.Id, "", 0, "");
    }
}
