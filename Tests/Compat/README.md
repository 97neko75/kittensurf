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
