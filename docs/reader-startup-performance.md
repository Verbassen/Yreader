# 阅读界面首次交互性能排查

2026-10-10。使用 Release 构建，在独立进程中创建真实 ReaderView，以合成书籍进行离屏布局。未启动 Yreader.App.App、显示窗口或弹出菜单，不读取用户书库。

## 已确认的问题与修改

1. 顶部和底部工具栏原先为 Collapsed。初始布局跳过其布局，首次鼠标移入才创建模板中的视觉内容并测量。改为 Hidden，随阅读界面完成布局，隐藏时仍不显示、不接收鼠标和键盘焦点。透明模式仍通过原有行高度控制正文空间。
2. 更多菜单原先每次点击都创建菜单、条目和事件处理器。改为每个阅读视图／Workspace 复用一个菜单，在布局后的 ContextIdle 优先级提前测量；点击前刷新主题、全屏、快捷键、分页／滚动勾选和自动阅读状态。窗口操作在执行时解析宿主，支持视图尚未连接到窗口时提前准备菜单。
3. 目录的 CanContentScroll=False 以及模板中的固定 False 禁用了虚拟化。1200 章会一次创建 1200 个条目。改为可传递的 CanContentScroll、容器回收和像素滚动，测量时只创建 11 个条目，保留目录居中和像素滚动条行为。[微软 WPF 控件性能说明](https://learn.microsoft.com/zh-cn/dotnet/desktop/wpf/advanced/optimizing-performance-controls)说明了关闭 CanContentScroll 会禁用 UI 虚拟化。

菜单与一个离屏 ToolTip 在空闲阶段提前布局，不通过打开原生弹窗进行预热。鼠标移动处理器不承担这些准备操作。

## 测量

1200 章，每章一个 500 字段落，640×400 布局，当前章节位于目录中部。修改前、修改后各取三个独立进程的结果；单位毫秒，列出中位数。initialLayout 包含排队的布局、目录居中及修改后的空闲准备。

| 阶段 | 修改前 | 修改后 |
| --- | ---: | ---: |
| ReaderView 构建 | 205.06 | 191.75 |
| 初始布局及排队工作 | 690.15 | 158.85 |
| 首次工具栏显示及布局 | 5.57 | 0.32 |
| 首次提示框离屏布局 | 2.14 | 0.98 |
| 首次菜单获取及布局 | 10.16 | 0.28 |
| 目录已创建条目 | 1200 | 11 |

初始布局中位耗时降低约 77%。初始布局的变化主要来自目录虚拟化；控件模板和菜单准备将额外开销移出了首次交互路径。实际耗时会随机器、书籍、字体和构建方式变化。

## 验证与复现

Release 构建成功，零警告、零错误；全部 91 个测试通过。阅读布局测试增加了长目录创建条目数量上限、隐藏工具栏提前布局、菜单提前创建但不打开、菜单复用，以及状态／快捷键／自动阅读文字更新检查。原有目录居中、滚动条拖动、分页与滚动、透明模式及位置恢复检查也通过。

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD '.dotnet-home'
$env:NUGET_PACKAGES = Join-Path $PWD '.packages'
& ./.tools/dotnet/dotnet.exe build tools/ReaderPerformanceProbe/ReaderPerformanceProbe.csproj -c Release -m:1 -p:UseSharedCompilation=false
& ./.tools/dotnet/dotnet.exe tools/ReaderPerformanceProbe/bin/Release/net10.0-windows10.0.19041.0/ReaderPerformanceProbe.dll 1200
```

当前环境无法访问 NuGet 漏洞查询服务，验证构建临时在命令行传入 `-p:NuGetAudit=false`，没有修改项目设置。测试采用直接运行测试程序集的方式避开测试驱动器的命名管道权限问题，并把 TEMP/TMP 指向工作区内的 artifacts/test-temp，保证临时设置文件可正常替换。

## 测量范围

探针不包含原生 Popup 窗口首次创建、桌面合成、真实输入事件延迟、磁盘冷缓存、真实书籍解析／全文索引的开销。因此这些数字不能作为整机鼠标响应时间，也不能证明所有首次悬浮卡顿已消失。实际冷启动后的菜单、各按钮悬浮和透明模式仍需在桌面上体验确认。如果仍有明显停顿，应对该进程采集 UI 线程 CPU／等待调用栈，继续区分原生 Popup 初始化、正文排版和 I/O 等待。
