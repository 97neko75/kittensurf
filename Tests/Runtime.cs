using System.Net;
using System.Net.Sockets;
using System.Text;
using Kit;
static class RuntimeChecks
{
    public static async Task Run(Action<bool, string> test)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = stop.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var host = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        const string source = """
        <style id=theme>p {color:red}</style><input id=q><button id=go>load</button><p class="one two" id=out>idle</p>
        <canvas id=chart></canvas>
        <script>
        const ctx=document.querySelector('#chart').getContext('2d');
        ctx.translate(2,3);
        const out=window.document.getElementsByClassName('two one')[0];
        globalThis.document.getElementsByTagName('button')[0].addEventListener('focus',()=>{window.setTimeout(()=>{out.dataset.clock='fired';},100);});
        let clicks=0;
        async function run(){
          const response=await fetch('/data');
          const payload=await response.json();
          const item={...payload, count:clicks};
          const {title:label,count}=item;
          const list=[...payload.values,9];
          const [first,second]=list;
          out.textContent=label+count+first+second;
          document.querySelector('#theme').textContent='p { color:green }';
          return label;
        }
        document.querySelector('#q').addEventListener('input',e=>{out.textContent=e.target.value;});
        document.querySelector('#go').addEventListener('click',e=>{
          e.preventDefault();
          clicks++;ctx.fillRect(0,0,clicks,12);
          run().then(value=>{out.dataset.label=value;});
        });
        setTimeout(()=>{out.textContent='ready';},25);
        fetch('/redirect').catch(()=>{out.dataset.blocked='yes';});
        fetch('file:///invalid').catch(()=>{out.dataset.local='no';});
        fetch('/missing').then(r=>{out.dataset.status=r.status;out.dataset.ok=r.ok;return r.text();}).then(v=>{out.dataset.error=v;});
        fetch('/bad').then(r=>r.json()).catch(()=>{out.dataset.invalid='yes';});
        </script>
        """;
        var server = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var socket = await listener.AcceptTcpClientAsync(token);
                    using var stream = socket.GetStream();
                    using var reader = new StreamReader(stream);
                    var path = (await reader.ReadLineAsync(token))!.Split(' ')[1];
                    while (!string.IsNullOrEmpty(await reader.ReadLineAsync(token)))
                    {
                    }
                    string body = path switch
                    {
                        "/" => source,
                        "/data" => """{"title":"结果","values":[3,4]}""",
                        "/missing" => "missing",
                        _ => "!"
                    };
                    string status = path switch
                    {
                        "/redirect" => "302 Found\r\nLocation: http://localhost:" + host.Port + "/never",
                        "/missing" => "404 Not Found",
                        _ => "200 OK"
                    };
                    var bytes = Encoding.UTF8.GetBytes(body);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nConnection: close\r\nContent-Length: {bytes.Length}\r\n\r\n"), token);
                    await stream.WriteAsync(bytes, token);
                }
            }
            catch (OperationCanceledException) { }
        });
        using var page = await Loader.Load(host, token, webScript: true, legacyScript: true);
        var output = page.Dom.Find("out")!;
        var go = page.Dom.Find("go")!;
        async Task Finish()
        {
            for (int i = 0; i < 200 && page.Scheduled; i++)
            {
                page.Advance(50 + i * 10);
                await Task.Delay(10, token);
            }
            if (page.Log.Count > 1)
                Console.WriteLine(string.Join(" | ", page.Log));
        }
        test(page.Scheduled, "session survives navigation initialization");
        await Finish();
        test(output.Content == "ready" && !page.Scheduled, "timer in independent worker");
        test(output["data-blocked"] == "yes" && output["data-local"] == "no", "reject cross-origin redirect and file scheme");
        test(output["data-status"] == "404" && output["data-ok"] == "false" && output["data-error"] == "missing", "fetch status and text");
        test(output["data-invalid"] == "yes", "invalid JSON rejection");
        var q = page.Dom.Find("q")!;
        q.Attr["value"] = "中文";
        test(page.Dispatch(q, "input") && output.Content == "中文", "form state round trip");
        for (int n = 1; n <= 2; n++)
        {
            test(page.Click(go) && page.DefaultPrevented, "cancel default action " + n);
            await Finish();
            test(output.Content == "结果" + n + "34" && output["data-label"] == "结果", "fetch await spread destructure and retained closure " + n);
            test(page.Dom.Find("chart")!.Canvas?.Commands.Last() is { Matrix.M31: 2 } op && op.Args[2] == n, "isolated canvas transform and draw " + n);
            test(page.Dom.Find("go") == go && page.Dom.Find("out") == output, "preserve target identity " + n);
        }
        test(page.Sheet.Compute(output, null).Get("color") == "green", "live style element recascade");
        page.EventTime = () => 10000;
        page.Dispatch(go, "focus");
        page.Advance(10050);
        test(output["data-clock"] == "", "timer starts at event time after idle");
        page.Advance(10100);
        test(output["data-clock"] == "fired", "window timeout resumes");
        page.Dispose();
        test(!page.Scheduled && !page.Click(go), "dispose drops callbacks");
        await stop.CancelAsync();
        await server;
    }
}
