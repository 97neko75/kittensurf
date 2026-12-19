# kittensurf 0.8.12

Windows x64 浏览器实验版本。使用 .NET 10、项目原有 HTML 解析器、NetSurf LibCSS、QuickJS 与 Vulkan。请解压到新目录，保留 DLL、Examples 和 Licenses 目录。

## 0.8.12 变更

- LibCSS 提供词法分析、样式表事件和选择器编译结果。原生接口 kc_tokens 记录原始字节跨度，资源路径替换会保留字符串、注释及转义字符。Engine/ComputedValues.cs 根据已解析的词元做布局所需的值计算。
- QuickJS 负责经典脚本、模块、模块依赖扫描和 Promise。直接创建的页面也可执行内联 ES 模块。自研 HTML 解析器和 WebView2 兼容窗口均保留。
- 请将压缩包解压到新目录。新的 kitcss.dll 与 Engine.dll 必须一起更新。

## 选择打开方式

- kittensurf.exe 默认使用自研 HTML、LibCSS、QuickJS 和 Vulkan。demo.cmd 进入 Orbit。点 Popular 切换排序，点卡片更新主图，点 Recent 回看，点 Discover 重置。桌面布局可按国家或标题搜索。
- 打开复杂网站可在地址栏输入网址后点“兼容打开”。也可从发布目录双击 compat.cmd，或运行 kittensurf.exe --compat-web https://www.bilibili.com/ 。此窗口使用 Microsoft Edge WebView2 Runtime，需要在 Windows 上安装该运行时。使用独立的本地目录，不转移自研内核的登录状态。仅支持 HTTP 和 HTTPS。不会自动切换。
- 自研模式下若网页脚本进程在首次输出前异常终止且同时加载了模块和外部脚本，会尝试在新进程内保留模块和内联脚本，跳过外部经典脚本。仍失败时保留静态页面。重试不保证交互完整。

## 运行

- 预编译版需要 .NET 10 Desktop Runtime x64。双击 kittensurf.exe 打开浏览器，或双击 demo.cmd 打开 Orbit 动态卡片页。
- 默认优先使用 Vulkan。前景仍由 GDI+ 绘制，Vulkan 负责计算合成及呈现。初始化或绘制异常时回退到软件绘制。也可以运行 kittensurf.exe --software。
- 本地和网页脚本默认启用，可传入 --no-local-script 和 --no-web-script 关闭。实验性进程隔离和资源限额无法提供成熟浏览器的安全保障。建议用测试页面，避免输入账号密码。
- check.cmd 在发布目录内执行窗口、点击后像素变化、子进程和 Vulkan 检查。check-sites.cmd 会访问公网并输出现场检查结果。

## 编译与验证

在 Windows x64 上安装 .NET 10 SDK。首次还原需要 NuGet 网络连接或已缓存的包。双击源码根目录 build.cmd 构建、运行完整测试、发布并执行窗口检查。成功后打开 out/kittensurf.exe。需要保留控制台日志时在命令提示符运行 build.cmd。compile.cmd 只构建和发布。预编译着色器、Windows DLL 及 Linux x64 测试用 SO 已随源码附带，常规构建无需安装 C 编译器或 Vulkan SDK。

可独立执行以下命令。

```console
dotnet build kittensurf.sln -c Release -m:1
dotnet run --project Tests -c Release --no-build
dotnet run --project Tests -c Release --no-build -- --0812
dotnet run --project Tests -c Release --no-build -- --compat
dotnet run --project Tests -c Release --no-build -- --html-corpus
dotnet run --project Tests -c Release --no-build -- --flex-geometry
dotnet run --project Tests -c Release --no-build -- --gpu
```

完整测试需要本机回环网络和子进程。--compat 的 HTML 树、选择器和 JS 表达式均为有限样本。详见 Tests/Compat/README.md。结果不能推算整站兼容率。

## 引擎分工

- Engine/Html.cs 保留项目原有 DOM 和 HTML 树构建。Native/cssbridge.c 通过 LibCSS 的解析事件和编译后选择器结构传给 Engine/LibCss.cs。内联声明和样式表均经过原生库。
- Engine/LibCssDom.cs 适配 DOM 状态及部分现代伪类。Engine/SelectorMatch.cs 将编译后的条件与 Node 匹配。未支持的选择器跳过。C# 层保留级联、变量、属性值计算、媒体条件、动画及 Flex/Grid 布局。LibCSS 的完整计算样式 API 未接管这些工作。
- Native/qbridge.c 连接 QuickJS，Engine/QuickEngine.cs 管理句柄。由 QuickJS 编译和执行脚本、扫描模块依赖、处理 Promise。Engine/JsRuntime.cs 提供 DOM、事件和宿主接口。每个运行时限制 128 MiB JS 堆，远程页面每次调用最多允许 32 次 QuickJS 中断轮询，本地和内置页面允许 2048 次，同时设有 5 秒计时及句柄上限。大型脚本可能提前中断。网页加载另有资源和进程限制。
- 尚未覆盖完整的 CSS 命名空间、动态模块加载、Web API 和视频播放。脚本初始化失败时保留静态文档，页面日志记录失败原因。

## 重建原生库

在 Linux x64 下用 Bash 运行以下命令。修改 C 源码后需先刷新原生库，再执行 .NET 构建。已包含生成的属性、编码及选择器源文件。

```bash
bash Native/build.sh linux
ZIG=/path/to/zig bash Native/build.sh win
```

Linux 构建使用 GCC，Windows 交叉编译使用 Zig 0.13.0。组件来源及调整见 Native/NOTICE.txt。Windows QuickJS 未启用 Atomics。原生库内部 ABI 与当前快照配套，请勿单独替换。重新编译着色器可在安装 Vulkan SDK 后运行 build.cmd -RecompileShader。
