using System.Net;
using System.Net.Sockets;
using System.Text;
using Kit;

static class QuickJSNetwork
{
    public static async Task Run(Action<bool, string> check)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var uri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        var server = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var socket = await listener.AcceptTcpClientAsync(stop.Token);
                    using var stream = socket.GetStream();
                    using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
                    var requestLine = (await reader.ReadLineAsync(stop.Token))!.Split(' ');
                    string path = requestLine[1];
                    int length = 0; bool testHeader = false;
                    while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 } header)
                    {
                        if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            int.TryParse(header.Split(':')[1].Trim(), out length);
                        if (header.Equals("X-Test: yes", StringComparison.OrdinalIgnoreCase)) testHeader = true;
                    }
                    if (length > 0) await reader.ReadBlockAsync(new char[length], stop.Token);
                    string body = path == "/post" ? (requestLine[0] == "POST" && testHeader && length == 5 ? "accepted" : "bad") : path == "/data" ? """{"color":"red"}""" : """
                        <!doctype html><div id="app" style="background:blue"></div>
                        <script>
                        const app=document.getElementById('app');
                        fetch('/data').then(r=>{console.log('response '+r.status);return r.json();}).then(data=>{app.style.background=data.color;console.log('done');}).catch(e=>console.log('failed '+e));
                        const xhr=new XMLHttpRequest();
                        xhr.open('GET','/data'); xhr.responseType='json';
                        xhr.onload=()=>{app.dataset.xhr=xhr.response.color;app.dataset.type=xhr.getResponseHeader('Content-Type');};
                        xhr.send();
                        (async()=>{for(let i=0;i<40;i++) await fetch('/data'); app.dataset.many='done';})().catch(e=>app.dataset.many=String(e));
                        fetch('/post',{method:'POST',headers:{'Content-Type':'text/plain','X-Test':'yes'},body:'hello'})
                          .then(r=>r.text()).then(t=>app.dataset.post=t);
                        </script>
                        """;
                    byte[] bytes = Encoding.UTF8.GetBytes(body);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: {(path == "/data" ? "application/json" : "text/html")}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"), stop.Token);
                    await stream.WriteAsync(bytes, stop.Token);
                }
            }
            catch (OperationCanceledException) { }
        });
        try
        {
            using var page = await Loader.Load(uri, stop.Token, webScript: true);
            for (int i = 0; i < 300 && page.Scheduled; i++)
            {
                page.Advance(i * 10);
                await Task.Delay(10, stop.Token);
            }
            var app = page.Dom.Find("app")!;
            check(page.Sheet.Compute(app, null).Get("background-color") == "red", "QuickJS same-origin fetch JSON updates style");
            check(!page.Scheduled, "QuickJS network promise settled");
            check(app["data-xhr"] == "red" && app["data-type"]!.StartsWith("application/json"), "XHR JSON and response headers");
            check(app["data-post"] == "accepted", "same-origin POST body and headers");
            check(app["data-many"] == "done", "page can complete more than 32 requests during its lifetime");
        }
        finally { await stop.CancelAsync(); await server; }
    }
}
