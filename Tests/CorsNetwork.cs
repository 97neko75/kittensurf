using System.Net;
using System.Net.Sockets;
using System.Text;
using Kit;

static class CorsNetwork
{
    public static async Task Run(Action<bool, string> check)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var source = new TcpListener(IPAddress.Loopback, 0);
        using var target = new TcpListener(IPAddress.Loopback, 0);
        source.Start(); target.Start();
        string origin = $"http://127.0.0.1:{((IPEndPoint)source.LocalEndpoint).Port}";
        string cross = $"http://127.0.0.1:{((IPEndPoint)target.LocalEndpoint).Port}";
        async Task Serve(TcpListener listener, bool remote)
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    using var client = await listener.AcceptTcpClientAsync(stop.Token);
                    using var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
                    var line = (await reader.ReadLineAsync(stop.Token))!.Split(' ');
                    Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
                    while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 } header)
                    {
                        int colon = header.IndexOf(':');
                        if (colon > 0) headers[header[..colon]] = header[(colon + 1)..].Trim();
                    }
                    string body, extra = "";
                    if (remote)
                    {
                        string allow = line[1] == "/wild" ? "*" : origin;
                        extra = $"Access-Control-Allow-Origin: {allow}\r\nAccess-Control-Allow-Credentials: true\r\n" +
                            "Access-Control-Allow-Methods: GET, POST\r\nAccess-Control-Allow-Headers: x-kitten\r\n" +
                            "Access-Control-Expose-Headers: X-Visible\r\nX-Visible: yes\r\nX-Secret: hidden\r\n";
                        body = line[0] == "OPTIONS" ? "" : headers.ContainsKey("Cookie") ? "cookie" : "anonymous";
                    }
                    else if (line[1] == "/nocookie") body = headers.ContainsKey("Cookie") ? "cookie" : "anonymous";
                    else
                    {
                        extra = "Set-Cookie: sid=abc; Path=/\r\n";
                        body = """
                            <div id=out></div><script>
                            const out=document.getElementById('out');
                            fetch('__CROSS__/allow',{credentials:'include',headers:{'X-Kitten':'ok'}})
                              .then(async r=>{out.dataset.cross=await r.text();out.dataset.visible=r.headers.get('x-visible');out.dataset.secret=String(r.headers.get('x-secret'));})
                              .catch(e=>out.dataset.cross='failed '+e);
                            fetch('__CROSS__/wild',{credentials:'include'}).then(()=>out.dataset.wild='incorrect').catch(()=>out.dataset.wild='blocked');
                            fetch('/nocookie',{credentials:'omit'}).then(r=>r.text()).then(t=>out.dataset.omit=t);
                            const x=new XMLHttpRequest();x.open('GET','__CROSS__/allow');x.withCredentials=true;
                            x.onload=()=>out.dataset.xhr=x.responseText+':'+x.getResponseHeader('X-Visible');x.send();
                            </script>
                            """.Replace("__CROSS__", cross);
                    }
                    byte[] bytes = Encoding.UTF8.GetBytes(body);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\n{extra}Content-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"), stop.Token);
                    await stream.WriteAsync(bytes, stop.Token);
                }
            }
            catch (OperationCanceledException) { }
        }
        var sourceTask = Task.Run(() => Serve(source, false));
        var targetTask = Task.Run(() => Serve(target, true));
        try
        {
            using var page = await Loader.Load(new Uri(origin + "/"), stop.Token, webScript: true);
            for (int i = 0; i < 500 && page.Scheduled; i++)
            {
                page.Advance(i * 10);
                await Task.Delay(10, stop.Token);
            }
            var result = page.Dom.Find("out")!;
            check(result["data-cross"] == "cookie", "credentialed cross-origin request passes preflight and sends cookie " + string.Join(" | ", page.Log));
            check(result["data-visible"] == "yes" && result["data-secret"] == "null", "CORS response exposes only approved headers");
            check(result["data-wild"] == "blocked", "credentialed wildcard origin is rejected");
            check(result["data-omit"] == "anonymous", "fetch credentials omit suppresses same-origin cookie");
            check(result["data-xhr"] == "cookie:yes", "XHR withCredentials and exposed response header");
        }
        finally { await stop.CancelAsync(); await Task.WhenAll(sourceTask, targetTask); }
    }
}
