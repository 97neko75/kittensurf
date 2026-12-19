using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Kittensurf;

// A user-selected, separate browser profile. Never forward the native DOM,
// credentials, local files or script callbacks into the compatibility process.
sealed class CompatibilityWindow : Form
{
    readonly WebView2 view = new() { Dock = DockStyle.Fill };
    readonly ToolStripTextBox address = new() { AutoSize = false, Width = 440 };
    readonly ToolStripStatusLabel status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripButton back, forward, reload;
    bool busy;
    static bool Web(string? raw, out Uri? uri) =>
        Uri.TryCreate(raw, UriKind.Absolute, out uri) && uri.Scheme is "https" or "http" &&
        uri.Host.Length > 0 && uri.UserInfo.Length == 0;
    public CompatibilityWindow(string? first)
    {
        Text="kittensurf · WebView2 兼容窗口";
        ClientSize=new(1240,800);
        MinimumSize=new(680,420);
        StartPosition=FormStartPosition.CenterScreen;
        Font=new Font("Segoe UI",10);
        var bar=new ToolStrip { GripStyle=ToolStripGripStyle.Hidden,Padding=new(8,6,8,6) };
        var footer=new StatusStrip();
        footer.Items.Add(status);
        Controls.AddRange([view,bar,footer]);
        ToolStripButton Button(string caption,Action click)
        {
            var button=new ToolStripButton(caption){DisplayStyle=ToolStripItemDisplayStyle.Text};
            button.Click+=(_,_)=>click();
            bar.Items.Add(button);
            return button;
        }
        back=Button("←",()=>view.GoBack());
        forward=Button("→",()=>view.GoForward());
        reload=Button("刷新",()=>{if(busy)view.Stop();else view.Reload();});
        bar.Items.Add(address);
        var go=Button("前往",Navigate);
        bar.Items.Add(new ToolStripLabel("WebView2 兼容模式"));
        bar.Resize+=(_,_)=>address.Width=Math.Max(200,bar.Width-360);
        address.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Navigate();}};
        first=first?.Trim();
        if(!string.IsNullOrWhiteSpace(first)&&!first.Contains("://")&&!Path.IsPathRooted(first))
            first="https://"+first;
        address.Text=Web(first,out var target)?target!.AbsoluteUri:"";
        back.Enabled=forward.Enabled=reload.Enabled=go.Enabled=address.Enabled=false;
        status.Text="正在启动 WebView2…";
        Shown+=async (_,_)=>{
            try
            {
                string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"kittensurf","Compatibility");
                var env=await CoreWebView2Environment.CreateAsync(null,folder);
                if(IsDisposed)return;
                await view.EnsureCoreWebView2Async(env);
                if(IsDisposed)return;
                var core=view.CoreWebView2;
                core.Settings.AreHostObjectsAllowed=false;
                core.Settings.IsWebMessageEnabled=false;
                core.Settings.IsScriptEnabled=!Environment.GetCommandLineArgs().Contains("--no-web-script");
                core.NavigationStarting+=(_,e)=>{
                    if(!Web(e.Uri,out var parsed)){e.Cancel=true;status.Text="仅支持 HTTP 与 HTTPS 网页";return;}
                    busy=true;reload.Text="停止";status.Text="正在加载…";
                };
                core.SourceChanged+=(_,_)=>address.Text=core.Source;
                core.NavigationCompleted+=(_,e)=>{
                    busy=false;reload.Text="刷新";address.Text=core.Source;
                    status.Text=e.IsSuccess?"WebView2 · "+core.Source:"网页未能载入 · "+e.WebErrorStatus;
                };
                core.HistoryChanged+=(_,_)=>{back.Enabled=core.CanGoBack;forward.Enabled=core.CanGoForward;};
                core.DocumentTitleChanged+=(_,_)=>Text=core.DocumentTitle+"  ·  kittensurf 兼容窗口";
                core.NewWindowRequested+=(_,e)=>{
                    e.Handled=true;
                    if(e.IsUserInitiated&&Web(e.Uri,out var parsed))new CompatibilityWindow(e.Uri).Show();
                };
                core.ProcessFailed+=(_,e)=>status.Text="网页进程已停止，请重新打开兼容窗口";
                reload.Enabled=go.Enabled=address.Enabled=true;
                if(address.Text!="")Navigate();
                else {status.Text="输入网址后按 Enter";address.Focus();}
            }
            catch(Exception ex)
            {
                if(IsDisposed)return;
                status.Text="未能启动 WebView2";
                MessageBox.Show(this,"请检查 Microsoft Edge WebView2 Runtime 是否已安装。\n"+ex.Message,"kittensurf");
            }
        };
    }
    void Navigate()
    {
        if(view.CoreWebView2==null)return;
        var raw=address.Text.Trim();
        if(!raw.Contains("://"))raw="https://"+raw;
        if(!Web(raw,out var url)){status.Text="请输入有效的 HTTP 或 HTTPS 地址";return;}
        view.CoreWebView2.Navigate(url!.AbsoluteUri);
        view.Focus();
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        if(keyData==(Keys.Control|Keys.L)){address.Focus();address.SelectAll();return true;}
        if(keyData==Keys.F5&&reload.Enabled){view.Reload();return true;}
        if(keyData==(Keys.Control|Keys.W)){Close();return true;}
        return base.ProcessCmdKey(ref msg,keyData);
    }
}
