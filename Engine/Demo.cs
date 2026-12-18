namespace Kit;

public static class Demo
{
    public static Page Open(Uri url)
    {
        if (url.Host is "pulse" or "studio" or "workshop" or "sky" or "catalog" or "board")
        {
            using var reader = new StreamReader(typeof(Demo).Assembly.GetManifestResourceStream(url.Host + ".html")!);
            var studio = Page.From(url, reader.ReadToEnd());
            studio.EnableScript();
            return studio;
        }
        var page = Page.From(url, Header + (url.Host == "lab" ? Lab : Home) + "</main></body></html>");
        page.EnableScript();
        return page;
    }
    const string Header = """
    <!doctype html><html><head><title>kittensurf</title><style>
    body{background:linear-gradient(#e6f2ed,#faf5eb);color:#183b35;margin:0}
    main{max-width:820px;margin:36px auto;padding:0 24px}
    .brand{font-size:20px;font-weight:bold;margin-bottom:24px}
    .hero{background:#103d36;color:#ffffff;padding:38px;border-radius:22px}
    .overline{font-size:13px;color:#b2edce;font-weight:bold}
    h1{font-size:42px;margin:18px 0} h2{font-size:21px;margin:26px 0 14px}
    .hero a{color:#bcf6c7} a{color:#146458;text-decoration:none;font-weight:bold}
    .cards{display:grid;grid-template-columns:1fr 1fr;gap:16px}
    .tile{background:#fff;padding:22px;border-radius:16px}
    .mint{background:#c9efdb}.gold{background:#ffe4af}
    .note{color:#526d65;font-size:14px;margin-top:16px}
    .key{font-family:monospace;font-size:14px}
    </style></head><body><main><div class="brand">kittensurf &nbsp; / &nbsp; 08</div>
    """;
    const string Home = """
    <div class="hero"><div class="overline">KITTENSURF　 /　 WINDOWS　 x64</div>
    <h1>从这里出发。</h1><p>按 Ctrl + L 输入网址，或按 Ctrl + O 打开本地 HTML。</p>
    <br><a href="kit://pulse/">河岸观测手记　→</a>　　 <a href="kit://board/">今日计划　→</a>　　 <a href="kit://catalog/">离线书架　→</a>　　 <a href="kit://sky/">星图实验室　→</a>　　 <a href="kit://workshop/">星球制图室　→</a>　　 <a href="kit://studio/">潮汐观测站　→</a>　　 <a href="kit://lab/">探索排版实验室　→</a></div>
    <h2>快速访问</h2><div class="tile"><a href="https://www.bing.com/">必应</a>　　　 <a href="https://www.bilibili.com/">哔哩哔哩</a>　　　 <a href="https://www.baidu.com/">百度</a></div>
    <div class="cards"><a class="tile mint" href="https://example.com/">Example Domain　↗<p>测试 HTTPS 与英文排版</p></a>
    <a class="tile gold" href="kit://lab/#grid">Grid　→<p>查看等宽网格与中文换行</p></a></div>
    <h2>常用操作</h2><div class="tile key">Ctrl + T　新标签　　 Ctrl + D　收藏　　 Ctrl + F　查找　　 Ctrl + U　源码</div>
    <p class="note">实验版本 · 默认关闭网络脚本。仅用于可信测试页面，请勿输入敏感信息。</p>
    """;
    const string Lab = """
    <div class="hero"><div class="overline">ENGINE LAB</div><h1>排版实验室</h1>
    <div id="result">脚本未执行</div><script>let n = 19 + 23; document.getElementById('result').textContent = 'DOM 更新成功，计算结果为 ' + n;</script>
    <p><a href="kit://home/">← 返回起始页</a></p></div>
    <button class="tile mint" onclick="n = n + 1; document.getElementById('result').textContent = '计数更新为 ' + n;">点击计数 +1</button>
    <h2>文本与链接</h2><div class="tile">一段混排文字，包含 <strong>粗体</strong>、<em>italic</em>、
    <u>下划线</u>、<mark>高亮</mark> 和 <code>monospace</code>。调整窗口宽度，观察段落重排。
    <p><a href="#end">跳至页尾 ↓</a></p></div>
    <h2 id="grid">Grid</h2><div class="cards"><div class="tile mint">01　薄荷</div><div class="tile gold">02　杏黄</div>
    <div class="tile gold">03　Apricot</div><div class="tile mint">04　Mint</div></div>
    <h2>Flex</h2><div style="display:flex;gap:12px"><div class="tile">Alpha</div><div class="tile">Beta</div><div class="tile">Gamma</div></div>
    <h2>预格式化文本</h2><pre class="tile">main {
        max-width: 820px;
        margin: 36px auto;
    }</pre><p id="end"><a href="kit://home/">起始页 ↑</a></p>
    """;
}
