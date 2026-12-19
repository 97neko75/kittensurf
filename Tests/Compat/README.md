# 兼容性测试口径

在源码根目录运行 `dotnet run --project Tests -c Release -- --compat`。程序按组输出失败序号、输入、预期、实得和通过比例。单组低于 80% 时进程返回非零值。诊断文本截短到 120 字符，判定使用完整字符串。每个测试等权。请分别解读各组，不能外推到标准总体或网站比例。

## HTML 文档树

[Web Platform Tests tests1.dat](https://github.com/web-platform-tests/wpt/blob/master/html/syntax/parsing/resources/tests1.dat) 的本地快照，包含全部 112 条。逐项比较树形、文本、注释、属性、文档类型等序列化结果，不检查解析错误报告。未覆盖其他树构建文件、分词器全集、媒体、无障碍和 HTML API。0.7 使用当时网页工作进程的 Html.Parse，0.8 使用升级后的 Html.Document。片段入口仍为 Html.Parse。

## CSS 选择器

[cssselect2 0.10.1 源码包](https://pypi.org/project/cssselect2/0.10.1/) 的 tests/w3_selectors.py 所收录的 WPT valid_selectors 和 content.xhtml。207 条记录中按上游 exclude 标记去掉 document 或 html 不适用的 8 条，保留 199 条。按原顺序保存 selector 和 expect 两个字段，未删除标为预期失败的记录。沿用上游两个命名空间分组的 DOM 结构，但引擎尚无 XML 命名空间模型。按 HTML 片段载入，比较整份文档中按序返回的元素 ID 列表。没有为 :target 注入文档 URL 或为局部通配选择器切换上下文。这些限制也可能导致失败。未测非法选择器抛错，不包含全部 CSS 属性、绘制或像素比较。上述测试数据的许可见同目录 LICENSE.md。

## JavaScript

项目自编 js.txt 共 101 条表达式，在修改引擎之前确定，用 Node.js v24.24.0 执行生成 js.json 参考值。可用 `node Tests/Compat/reference.mjs` 重建，执行前应先确认本地 js.txt 未被篡改。每条在独立解释器内运行，经 DOM textContent 赋值后比较字符串。异常计为失败。字符串比较不能区分所有类型差异。样本聚焦操作符、常用内置对象、集合、函数、控制流和部分语言语法。没有抽样 Test262，也不测模块加载或完整浏览器环境。Node.js 不参与浏览器构建和运行。

## 复核

baseline.txt 记录开发前 0.7 运行相同输入的结果。复跑可将本目录和 Tests/Compatibility.cs 复制到 0.7 源码中，把测试入口 Html.Document 改回 Html.Parse，在 Tests.csproj 引入相同的 Compat 文件复制项，并在 Tests/Program.cs 增加 --compat 分支。参考值与输入在本轮修改内核前冻结，摘要见 SHA256SUMS。完整回归使用 `dotnet run --project Tests -c Release`。三个公网首页另用 `--sites`，默认禁用脚本，测量显示列表和命中结果。


## 扩展 HTML 样本

html 目录保存 WPT tests2–tests20 中可获取的文件。运行 --html-corpus。跳过含 document-fragment、script-on 或 script-off 标记的用例，逐项比较完整文档树，保留失败计数。测试退出码在通过率低于 80% 时为 1。来源和许可与 tests1.dat 相同。部分文件编号不存在于上游。

## 0.8.9 新增检查

- `dotnet run --project Tests -c Release -- --089` 运行新增 DOM、CSS、表单、布局检查以及 Flex 坐标组。原回归里将只有 checked 属性的普通文本框当成勾选框的用例已改为 checkbox，另测文本框不能命中 :checked。
- `--flex-geometry` 读取 flex.json 的 63 组手工公式参考数据。前 24 组为方向和主轴分布，接着 8 组测对齐，12 组测换行，9 组测溢出、RTL、自动外边距，最后 10 组测弹性基准、约束冻结、顺序与拉伸。示例中 400px 行减去 40、60、44px 三项、9px 外边距及 20px 间隔，剩余 227px，居中起点偏移 113.5px。被测的是布局矩形，不含文字像素和网络页面。
- 可选独立复核需要安装 Python Playwright，并把 CHROME 环境变量设为本机 Chromium 可执行文件。运行 `python Tests/Compat/flex-reference.py` 产生独立的 flex-chromium.json。在 PowerShell 设置 `$env:KIT_FLEX_REFERENCE='flex-chromium.json'` 后重新执行 `dotnet run --project Tests -c Release -- --flex-geometry`。不会覆盖默认参考文件。当前构建环境无法启动 Chromium，未声称已运行此对照。
- `dotnet run --project Tests -c Release -- --preview C:\kittensurf\Examples\orbit.html orbit.svg 1280 950` 的地址参数应传入本地绝对文件路径或 file URI。SVG 来自引擎显示列表，文本由 SVG 查看器渲染。
表单参与 :invalid 匹配后，Modern.cs 同时断言表单以及三个无效控件的 ID，并继续检查纠正输入后不再匹配。
