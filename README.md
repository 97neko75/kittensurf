# kittensurf 0.8.7-alpha

面向 Windows x64 的实验浏览器。HTML、DOM、样式、布局和脚本子集由 C# 实现。没有嵌入 Chromium、WebView2、WebKit 或 Gecko。

## 0.8.7 · 首页布局与动态资源

- 修复跨多行网格忽略行高的问题，支持显式行、隐式行和确定高度下的分数轨道。
- 为动态插入的图片和背景图安排下载与重绘，并将尺寸与加载事件送回脚本。响应式图片支持宽度候选、`sizes` 和 `<picture>` 媒体条件，原始 `src` 保持不变。
- 增加 WebP 解码，保留现有隔离解码进程。解码回退使用 SkiaSharp，许可证与第三方声明在 `ThirdParty/SkiaSharp`。
- 改进模板片段、DOM 类型标识、样式表缓存、过滤型 `:nth-child()` 和站点脚本的请求容量。跨域请求在允许的目标范围内支持预检、凭据与响应头过滤。
- 修复 `noframes`、`noembed` 的原始文本和外来命名空间中的 `plaintext`。脚本定时器与网络回调分批执行，避免单次事件处理累积超时；Windows 脚本进程不再因为累计运行 30 秒而结束。
- 运行 `dotnet run --project Tests -c Release -- --087` 检查新增功能。打开 `Examples/grid-showcase.html` 可检查跨行大图与两排卡片。
- 公开站点结果受访问地区、账号状态、网络和站点版本影响。当前环境取得的 B 站为海外版页面，未能在此环境验证用户参考图中的国内版轮播。Windows 原生画面仍需实机检查。

## 0.8.6 · 宽屏布局与网页脚本

- 修复压缩媒体查询中紧邻右括号的逻辑运算符，增加范围比较、嵌套条件和视口变化通知。窗口大小变化时更新计算样式及 `matchMedia`。
- 改进 SVG 类型与属性大小写、命名空间和通配属性选择器匹配，补充 SVG DOM 类型与命名空间。HTML 解析保留 Unicode 分隔符并按 HTML 空白规则处理表格文本。
- 提高 ES 模块加载容量，修复未映射动态导入的拒绝行为，增加 DOM 变更观察与导航性能接口。
- 增加异步 XMLHttpRequest、请求方法与请求头、响应内容类型，以及未处理 Promise 拒绝诊断。跨域请求仍受到资源策略和 CORS 限制。
- 使用 `dotnet run --project Tests -c Release -- --086` 检查本版回归。预览指定宽屏尺寸可用 `--preview https://www.bilibili.com/ preview.svg 2040 1115`。
- 公网 B 站页面根据地区和服务端策略变化。当前环境取得的是海外版首页，无法复现参考图中的全部国内导航及轮播。预览为显示列表的近似渲染，Windows 原生画面仍需实机检查。

## 0.8.5 · 页面渲染与脚本

- 修正含图片、SVG 和文本的 Flex/Grid 布局，增加弹性尺寸冻结、换行、对齐、溢出裁剪与命中裁剪。
- 改进 CSS 选择器转义及属性校验，支持样式表导入、背景图片、边框长属性及 SVG 符号引用。SVG 图片通过独立进程光栅化。
- 改进 HTML 脚本转义状态、ruby、frameset 和外来内容解析。
- Jint 支持预加载的 ES 模块及静态依赖，计算样式使用已加载的外部样式与初始视口。增加 DOM 几何查询、事件、URL、Cookie 和按源隔离的内存存储。
- 运行 `dotnet run --project Tests -c Release -- --085` 检查新增功能。使用 `--jint-compat` 测试 Jint 表达式，`--html-corpus` 测试扩展 HTML 文档树。
- 使用 `dotnet run --project Tests -c Release -- --preview https://www.bilibili.com/ preview.svg` 导出布局预览。预览使用估算字宽和 SVG 绘制，不能代替 Windows 原生画面截图。

兼容性仍不完整。公网首页内容会变化，哔哩哔哩的部分脚本仍报错，跨域模块受 CORS 和资源限制约束。完整视频播放、登录、所有 Web API、完整 CSS 排版及 HTML 错误恢复尚未实现。Cookie 和本地存储仅在浏览器进程内保留。Windows 原生画面请使用发布包中的 `check-sites.cmd` 检查。详见 verification.txt。

## 0.8.4 · HTML、CSS 和 JavaScript

- CSS 增加层顺序、嵌套层、重要声明和内联声明的层叠处理，完善选择器语法检查与 HTML 属性匹配。表格使用共享列宽，处理行列跨区。
- HTML 改进表单栈和表格片段解析。Jint 增加节点关系、片段替换、集合查询、事件捕获和 once、内联事件、基础 Canvas 2D、定时器以及同源 GET fetch。
- 网络页面默认尝试运行经典脚本。用 `--no-web-script` 关闭，用 `--no-local-script` 关闭本地脚本。CSP 页面仍跳过脚本。资源、执行时间与内存继续受限。旧解释器可用 `--legacy-script` 选择。
- 运行 `dotnet run --project Tests -c Release` 执行回归。单独使用 `--jint`、`--jint-network`、`--compat` 和 `--html-corpus` 复测。扩展 HTML 样本低于 80% 时返回非零值。
- 使用 `--sites-js` 检查启用脚本时的三个公网首页结构。Windows 包可运行 `check-sites.cmd` 生成截图，供目视检查。

兼容性尚未达到 100%。测试样本比例不能代表标准总体。脚本环境仍缺少完整模块、导航、网络与浏览器 API。计算样式查询未纳入外部样式表和视口条件。公网检查验证结构、命中与表单地址，不能证明像素一致或站点动态功能完整。详见 verification.txt。

## 0.8.3 · Jint

本地 HTML 默认通过 Jint 4.18.2 执行经典脚本。打开 `Examples/test.html`，应显示蓝色方块，点击后变红。Visual Studio 的 Debug 输出窗口会收到 console.log。发布包保留 Jint.dll 和 Acornima.dll。可用 `--no-local-script` 禁用本地脚本。

`JsRuntime` 在每个脚本工作进程内采用单例。C# Window 和 Document 注入全局，JS 外观通过桥接访问元素、属性和 CSSStyleDeclaration。事件回调保存在 C#，鼠标释放时命中测试并派发，修改后更新 DOM 和样式并重排重绘。支持事件冒泡、取消默认行为、定时器和动画帧。脚本工作进程继续使用现有的 Windows 隔离及执行限额。

网络脚本默认关闭。可信测试站点可用 `--web-script` 开启。Jint 的 DOM 和 Web API 覆盖仍有限，尚未实现 fetch、Canvas、模块等完整浏览器环境。需要旧解释器的实验功能时，可同时传入 `--legacy-script`。内置 kit 页面继续使用原有解释器。

源码运行 `dotnet run --project Tests -c Release -- --jint` 可验证日志、初始颜色、命中、点击后颜色、DOM、事件和定时器。Windows 发布目录的 `check.cmd` 包含方块像素与模拟鼠标检查。真实 Windows 桌面检查需在 Windows 上运行。

## 0.8.2

HTML 修正表格外置节点的开放元素栈、选择框中的表格标签、frameset 和部分段落作用域。CSS 增加方向和可编辑状态伪类、Grid 行列跨区和长属性定位、分数轨道的最小尺寸分配，以及按层叠上下文排序的绘制与命中检测。

运行 `dotnet run --project Tests -c Release -- --html-corpus` 复测扩展 HTML 文档树样本。通过 547/705，约 77.59%，另有 38 条跳过。该命令仍以 80% 为退出门槛。单独的 `--compat` 测试通过 HTML 103/112、CSS 194/199、JS 98/101。数据范围见 Tests/Compat/README.md。上述比例仅代表这些样本，完整 HTML 和 CSS 标准兼容性尚未达到。公网首页结构检查另用 `--sites`，实际内容随网络和站点变化。详见 verification.txt。

## 0.8.1

选择器支持嵌套函数、相对 :has()、带 of 筛选的 nth-child 和组合器回溯。Grid 支持矩形多行命名区域，纵向 Flex 增加主轴空间分配和对齐。HTML 增加外来内容命名空间、CDATA、部分作用域检查和格式元素重建。

运行 `dotnet run --project Tests -c Release -- --html-corpus` 可复测扩展 WPT 文档树样本。705 条参与比较，38 条因片段或脚本开关上下文跳过。499 条通过，约 70.78%。扩展集未达到 80%。具体逐文件结果见 verification.txt。该测试不覆盖完整 HTML 标准。完整兼容性仍未达到。

## 0.8 兼容性与复测

网络文档在解析和脚本进程中都使用 Html.Document。增加隐式 html、head、body，保留注释与文档类型，处理部分错嵌套格式标签、列表、表格和表格中的文本。片段解析保持独立。尚未实现完整 HTML 树构建算法。

CSS 支持部分选择器转义、属性标记、:lang、:target、媒体范围查询、水平书写模式的逻辑尺寸与边距、Grid 单行命名区域、显式行列定位、dense 回填和 place-self。多行跨区、竖向书写和复杂轨道尺寸仍有缺口。

自研脚本增加数值字面量、位运算、指数、部分隐式转换、默认和剩余参数、参数展开、同步 try/catch/finally、简单类和实例字段、静态方法、Map、Set、部分 UTC 日期方法、Symbol、数组排序和扁平化、字符串及对象方法。未完整实现继承、原型、异常语义、正则字面量、BigInt、ES 模块及框架所需的全部 Web API。网络脚本仍为可信页面可选功能。

运行 `dotnet run --project Tests -c Release -- --compat`，三组分别设 80% 门槛。范围和来源见 Tests/Compat/README.md。门槛仅适用于随包提供的 HTML 树构建、CSS 选择器和 JS 表达式测试。包内 verification.txt 保留基线、复测结果及失败项。独立运行 `--features` 可检查新增排版坐标、DOM 和脚本。

## 0.7 版体验

在地址栏输入 `kit://pulse/`，打开离线的河岸观测手记。点“下一条记录”，水位应从 84 变为 91，再变为 79。缩窄窗口到 560 CSS 像素以内，两列数据应变为一列。示例使用内联 SVG、嵌套 CSS、伪元素、Promise 和异步事件。

- 网络页面可在独立子进程中保留闭包、事件、微任务、定时器和 Canvas 绘图指令。开启方式见下文。每个浏览器实例至多保留 8 个脚本会话，换页或关闭标签时释放。Windows 作业对象的累计 CPU 限额仍为 6 秒，内存上限为 384 MiB。交互时同步等待子进程回复，超过 750 毫秒会尝试终止进程。大型 DOM 更新可能造成卡顿。网络请求异步进行。
- 支持同源无 Cookie 的 `fetch(url)` GET，每页限 32 次、同时至多 6 次、响应至多 128 KiB，重定向逐跳检查。同源 HTTP 404 仍可读取 status、ok 和 text()。支持 url、bodyUsed 和 json()。未支持自定义请求参数、流式读取或跨域授权。
- 支持简单 async 函数及箭头函数，函数顶层可按顺序写 `const r = await fetch('/data'); const data = await r.json();`，还有独立 await 语句与 return await。复杂嵌套表达式、循环和 try/catch 中的 await 未实现。支持基本可选链、浅层数组和对象展开、简单解构。按标签和类名查询返回快照。脚本改动 style 元素会触发重新层叠，新增外部链接和图片不会自动下载。
- CSS 增加部分 @supports 条件、嵌套选择器、嵌套媒体查询及 ::before、::after 文字和 attr()。伪元素尚无完整独立盒模型。HTML 字符引用使用 2,231 个命名条目，含允许省略分号的形式。表格由 Tools/entities.py 使用 Python 标准库 html.entities.html5 生成，运行和编译时不需要 Python。
- 支持内联 SVG 的 viewBox、分组、基础变换、填色与描边、矩形、圆、椭圆、折线、多边形和路径 M/L/H/V/C/S/Q/T/A/Z。曲线采用折线采样。未实现外部 SVG、use、文字、滤镜、蒙版和完整的渐变。
- `dotnet run --project Tests -c Release -- --runtime` 启动临时回环 HTTP 服务验证脚本会话和异步请求。`--display` 单测字符引用、样式、矢量几何和内置示例。两组均纳入完整回归。

## 0.6 版体验

打开 `kit://board/` 查看离线的“今日计划”。添加、完成或删除一条任务，再把窗口缩窄，检查卡片换列、按钮悬停和输入框焦点。数据只存于当前页面，刷新后恢复示例。源码在 Examples/board.html。

- CSS 新增简单的 :is、:where、:not 列表及 :has 的子元素和后代匹配，支持 nth-child 系列、按类型筛选、表单状态及部分鼠标和焦点伪类。媒体查询可用逗号、宽高、方向和 em/rem。支持嵌套变量回退、HSL、渐变色标、aspect-ratio、纵向 Flex、Grid 的 minmax 和 repeat(auto-fit/auto-fill)，滚动时固定元素参与绘制和命中检测。未实现完整的嵌套选择器语法、CSS Grid 二维放置或 sticky 吸附。
- HTML 增加表格缺省行组和行、分组 details、模板内容查询与克隆、同文档 form 关联、fieldset 禁用及 legend 例外、多选、提交按钮覆盖、邮箱和数值等约束校验。pattern 使用受限的 .NET 正则子集。表单继续限于同源 GET，不提交密码或文件。
- JavaScript 新增模板字符串、数组 reduce/splice/slice、innerHTML 与片段插入、closest、matches、事件冒泡、once、移除监听、阻止默认行为、微任务及 Promise 的构造、链式调用、all、resolve 和 reject。微任务与当前脚本共享执行预算，每轮至多执行 1,024 个微任务。尚无完整 ECMAScript 和模块系统。
- 在源码目录执行 `dotnet run --project Tests -c Release -- --modern` 可单独运行 73 项新版测试。完整回归包含这些检查。Windows 下 `check.cmd` 也会绘制离线任务页。

## 网页兼容性

起始页可直接打开必应、哔哩哔哩和百度。它们走同一个 HTML 解析、样式计算和排版流程。程序没有捆绑这些网站的 HTML、截图或仿制页面。默认显示服务器返回的静态内容。搜索框可点击编辑，用 Enter 触发标准 GET 表单。依赖脚本的控件可能没有响应。

- HTML 增加标题、段落、定义列表、嵌套锚点及部分省略结束标签的处理，修正原始文本结束边界、首行换行和 SVG 自闭合。支持部分 picture 候选图和常见延迟加载属性。
- CSS 按选择器末尾的标记索引规则，按源码顺序层叠，最多 12,000 条。支持属性运算符、嵌套宽度媒体查询、继承变量、font 简写、RGB 和透明度、calc/min/max/clamp、vh/vw/vmin/vmax、inline-block、inline-flex、相对和绝对定位、固定定位、封面裁剪及多行标题限制。尚无完整的层叠上下文、浮动和所有溢出裁剪。
- 样式和图片默认限制在同源。另允许三个站点使用 Engine/Page.cs 中 AssetAllowed 列出的 HTTPS 静态资源域，每次重定向重新检查。该许可不授予表单、脚本或 base 地址。每页至多发起 64 个不同的样式表请求和 24 个不同的外部图片请求，单个样式表至多 1 MB。子资源共享 16 秒等待预算，临时网络故障或网关超时最多重试一次，超时可能缺图或缺样式。
- 输入 `kit://catalog/` 可用内置书架测试脚本。输入“科学”时，六本书应筛选为两本。页面实际执行 JSON 解析、对象访问、箭头函数、闭包、数组过滤、for…of、DOM 创建和输入事件。另支持部分短路运算、三元表达式、dataset、map、find、some、every、DOMContentLoaded、load。
- `--local-script` 仅用于可信本地文档，允许内联 JS 及同目录普通 .js 文件，支持简单 defer 排序。`--web-script` 是可选实验模式，默认关闭，仅在可信测试站点使用。开启后会在页面专属子进程中尝试执行经典脚本。此参数作用于本次启动的所有网络标签。每页考虑前 16 个经典脚本，外部脚本最多请求 6 个不同的同源地址，每次重定向重新检查同源。要求 JavaScript MIME，单份外部文件最多 65,536 字节，每个脚本最多 16,384 个 UTF-16 代码单元。遇到 CSP 响应头或同名 meta 时跳过执行，带 integrity 的外部脚本也会跳过。暂不处理模块、完整的 async 和 defer 调度。脚本进程超限或异常退出后保留最近一次显示内容，交互停止。

### 可复现检查

Windows 发布目录中双击 `check-sites.cmd`。程序将依次访问三个首页，在当前目录的 site-check-时间戳 文件夹写入三张 PNG 和 results.txt。它使用真实 WinForms 排版和绘制、文本编辑控件及表单回调，截获生成的搜索地址，不会发出搜索请求。返回码为失败站点数，仍需目视检查截图。每站响应可能因网络、地区、时间或验证码而不同。

源码目录也可以执行 `dotnet run --project Tests -c Release -- --sites`。这个跨平台检查使用估算字宽，检查 1366×768、1024×720 和 800×600 下的显示列表。它验证搜索框可见性、命中和查询编码，百度标志与提交按钮的相对位置，以及视频链接、封面尺寸、网格列数和封面中心命中。添加 `--trace` 可输出部分布局项目。普通自动化测试不访问这三个网站。

已知缺口包括必应动态壁纸和建议、哔哩哔哩站内脚本搜索、推荐流更新和视频播放、百度联想及登录。遇到仅有脚本的验证页，会提示缺少静态内容。未验证搜索结果页面、账号或验证码流程。

## 首次启动

完整解压 Windows 包，双击 kittensurf.exe。保留旁边的 DLL 和 JSON。依赖 .NET 10 Desktop Runtime x64。用 PowerShell 执行 `dotnet --list-runtimes`，应能看到 Microsoft.WindowsDesktop.App 10.0.x。程序未做数字签名。

建议先打开 `kit://sky/` 星图实验室。三条轨道使用数组、Canvas 和 requestAnimationFrame 绘制。试试暂停、加速、复位和缩窄窗口。F8 循环切换原色、暖色和灰度。此设置只影响当前标签页的页面画面，不处理浏览器工具栏和原生编辑框。

打开 kit://workshop/ 进入星球制图室。修改星球名称，切换表面颜色，隐藏星环或点击旋转按钮。视口宽度不超过 760 个 CSS 像素时，双栏自动切换为单栏。F11 切换全屏，F12 打开 DOM 检查器，选择节点可以查看属性、样式、布局坐标。检查器展示打开时的布局，重排后请重新打开查看。

输入框支持 Windows 文本编辑、复制粘贴和 Tab 切换。表单支持同源 HTTP(S) GET，字段值会出现在网址和历史记录中，勿提交敏感数据。暂不支持 POST、密码和文件上传。脚本对事件的处理是简化实现。

起始页、实验室和“潮汐观测站”均已嵌入程序，可离线使用。推荐在地址栏输入 `kit://studio/`。顶部橙色短条应往返移动，左侧 Canvas 应显示波形和橙色采样点。点击“记录一次”应更新次数、状态和波形。若要看页面如何调用内核，按 Ctrl+U 打开源码。

在发布目录里可以运行下列命令。

```powershell
.\kittensurf.exe kit://studio/
.\kittensurf.exe --vulkan kit://studio/
.\kittensurf.exe --local-script .\Examples\studio.html
.\kittensurf.exe .\Examples\index.html
```

默认软件绘制。Vulkan 模式通过菜单中的“页面信息”查看当前后端和失败原因。Vulkan 初始化或提交返回错误时尝试切换回软件路径。内置页面执行内置脚本。--local-script 允许当前进程打开的本地 HTML 执行内联脚本。网络页面默认禁用脚本。

**使用范围** 仅建议打开可信测试文档。HTML 解析和图片解码在受限子进程中执行，CSS、布局、绘制及内置和本地脚本仍在浏览器进程内。未实现完整站点隔离或对所有文件读取、网络访问的强制封锁。避免用此版本登录账号、处理敏感信息或浏览不可信页面。

## M1 至 M10 的实现与验收

| 阶段 | 本版实现 | 验收方法及限制 |
|---|---|---|
| M1 | WinForms 承载 Win32 窗口和消息循环，处理 WM_APPCOMMAND、滚轮、右键操作、输入、全屏、DPI 与重排 | 调整窗口，测试鼠标侧键、键盘前进后退。Windows 宿主依赖 WinForms |
| M2 | GDI+ 字体测量、文字和图形光栅化。Vulkan 计算管线通过 SPIR-V 将预乘透明度的 BGRA 前景合成至渐变背景并应用滤镜，再传送到 Win32 交换链 | --check-gpu 验证离屏像素。--vulkan 在实际窗口检查呈现。使用围栏等待本帧命令，文字仍由 CPU 绘制 |
| M3 | HTML 分词和树构建、实体、注释、原始文本、列表和表格隐式闭合、details 展开、同源 base 地址。支持 DOM 读写、插入、移除及层级检查 | Tests 运行 DOM 与进程往返用例。未覆盖完整 HTML5 错误恢复 |
| M4 | 标签、类、ID、后代、直接子代、兄弟选择器、简单 :not、:checked、:empty、简单属性及结构伪类。优先级、继承、important、行内样式、有限 CSS 变量与 min-width / max-width 像素媒体查询 | 观测站使用 :root、var()、:last-child 和子选择器。媒体查询及复杂组合规则尚不完整 |
| M5 | 盒模型、基本边框和圆角、行内和块排版、中文换行、pre-wrap、nowrap、vw 单位、锚点、列表和简单等宽表格和表单控件 | 在 kit://lab/ 缩放和查找。没有完整的浮动、定位、跨行跨列和双向文本实现 |
| M6 | HttpClient HTTP(S)、重定向、解压、字符编码、同源样式与图片、Base64 内嵌图片、srcset 的 x 倍率、本地同目录资源。单页 4 个并发下载，全局最多 8 个，重复请求合并，按文档顺序层叠 | 使用本地 HTTP 测试服务器故意倒置 CSS 到达顺序。支持同源 GET 与显式可缓存的子资源。16 MiB 内存缓存，最多 128 项，支持 max-age、no-store、ETag 与 304。未实现 Cookie 会话与下载管理 |
| M7 | 地址栏、链接、新标签、标签搜索、视口导出、恢复关闭标签、收藏、每标签历史列表、查找、缩放、源码、页面信息和 DOM 检查器 | Ctrl+H 查看当前标签的历史，Ctrl+Shift+T 恢复最近关闭的地址。收藏写入 %LOCALAPPDATA%\kittensurf\favorites.txt，其余历史在内存中 |
| M8 | 自研脚本子集，变量、算术、比较、函数、返回值、if/else、for、while、数组、定时器、requestAnimationFrame、classList、querySelectorAll、部分 Math、DOM 查询和修改、click、input、change、reset、submit、toggle 和事件对象子集 | 观测站脚本可作为示例。脚本有长度、调用深度和执行步数限制。支持简单词法闭包，支持部分 Promise 接口，缺少完整对象模型和模块 |
| M9 | Flex 排序、行分配、增长收缩、换行和对齐。Grid 的 px、百分比、fr、repeat、grid-column 跨列。关键帧平移与透明度、动画命中测试。Canvas 2D 矩形、路径、圆弧、文字、贝塞尔曲线、透明度、平移、缩放、旋转、描边填充和状态栈 | 运行观测站。只支持部分 CSS 动画和 Canvas 接口，尚无完整图层合成及 WebGL |
| M10 | HTML 和图片使用短生命周期子进程，经有界管道返回 DOM 或 BGRA 像素。Windows 低完整性令牌和 Job Object 限制活动进程、CPU 时间、内存以及桌面和剪贴板访问。父进程限制并发、超时并检查数据。按显示列表分组裁剪视口，复用字体测量 | --check-worker 覆盖 Windows 子进程启动与回传。解析失败不降级为主进程解析。此隔离覆盖 HTML 解析和图片解码 |

## 图片与动画限制

- 直接打开 PNG、JPEG、BMP 或 GIF 的首帧，也可使用网页中的 img。自研 PNG 解码器支持 8 位非交错灰度、灰度透明、RGB、RGBA、索引色与五种行滤波。自研 JPEG 解码支持基线顺序模式的灰度与交错 YCbCr 图片。其他受支持格式通过 Windows 子进程的 GDI+ 解码。
- 每张压缩图片最多 2,000,000 字节，解码后最多 500 万像素。单页合计最多保留 1,200 万像素。图片解码失败时保留 alt 文本并在页面信息中记录错误。
- srcset 按首次加载的 DPI 与页面缩放选择 x 描述符，不支持完整的 sizes 与 w 算法。显示比例变化后可刷新页面。
- 脚本每页最多排队 128 个回调。定时器按界面时钟触发，后台标签暂停刷新。动画不是实时调度，复杂页面可能丢帧。
- 控件与菜单使用 Windows 原生组件。PNG 导出保存页面当前视口，不包括窗口边框、地址栏和桌面。右键可复制链接或视口内的排版文本。

## 键盘操作

| 操作 | 快捷键 |
|---|---|
| 标签搜索、保存当前视口 | Ctrl+Shift+A、Ctrl+Shift+S |
| 色彩滤镜、全屏、检查器 | F8、F11、F12 |
| 地址栏、打开文件 | Ctrl+L、Ctrl+O |
| 新建、切换、关闭、恢复标签页 | Ctrl+T、Ctrl+Tab、Ctrl+W、Ctrl+Shift+T |
| 历史、后退、前进 | Ctrl+H、Alt+左、Alt+右 |
| 刷新、停止加载 | F5、Esc |
| 查找、下一个、上一个 | Ctrl+F、Enter、Shift+Enter |
| 添加或取消收藏、查看源码 | Ctrl+D、Ctrl+U |
| 缩放、复原 | Ctrl+滚轮、Ctrl+0 |
| 新标签打开链接 | Ctrl+单击或中键 |

## 从源码构建

在 Windows x64 上安装 .NET 10 SDK，在项目根目录运行 `.\build.cmd` 即可编译、运行测试并发布到 out。无需修改 PowerShell 策略。也可使用 `.\build.ps1`。脚本构建项目、执行内核测试、发布到 out 并运行 Windows 自检。也可逐条运行以下命令。

```powershell
dotnet build kittensurf.sln -c Release -m:1
dotnet run --project Tests -c Release
dotnet run --project Browser -c Release -- --vulkan kit://studio/
dotnet publish Browser -c Release -r win-x64 --self-contained false -o out
```

Tests 是控制台程序，失败时返回非零退出码。常规测试只依赖 .NET 和回环网络。可选命令 `dotnet run --project Tests -c Release -- --gpu` 需要 Vulkan 1.0 及支持图形和计算的队列。GLSL 与已编译的 SPIR-V 随源码提供。修改着色器后，安装 Vulkan SDK 并执行 `.\build.ps1 -RecompileShader`。

## 验证范围

324 项自动化测试通过，另有 Vulkan 离屏验证。本次验证环境为 Linux x64，目标为 Windows x64。包内 verification.txt 记录构建与测试结果。Vulkan 像素测试使用 Mesa 软件 Vulkan 实现执行与发布程序相同的计算管线，校验透明前景、实色、渐变、暖色、灰度及非整工作组边界。未在真实 Windows 桌面上测试 WinForms、GDI+、输入、低完整性策略、实际交换链及物理显卡，已对以上三个公网 HTTPS 首页执行独立的结构检查，详见 verification.txt。

在 Windows 发布包中双击 check.cmd 可分别检查窗口绘制、独立 HTML 与图片进程和 Vulkan 计算。该脚本不会修改系统配置。若独立进程检查失败，请记录退出结果与系统版本，内置页面仍可打开。

### 0.8.8-alpha core selector API

`Css.ParseCoreSelector(string?)` compiles a tag/class/id selector with descendant and child combinators. `Css.QueryCoreAll(root, selector)` returns an empty sequence for unsupported or malformed syntax. The existing advanced CSS and DOM selector APIs are retained. Run the focused regression suite with `dotnet run --project Tests -c Release -- --088`.
