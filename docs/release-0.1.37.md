# Yreader 0.1.37

## 已实现

- 退出 Ctrl+B 纯文字透明模式时，窗口左上角保持退出前的位置，不恢复旧位置、不居中。恢复尺寸导致窗口超过屏幕边缘时，也不为了完全显示而自动移动窗口。
- 切换完成后激活主窗口并设置键盘/逻辑焦点；排版完成后再确认一次，避免原先的工具栏或目录失去焦点后覆盖新焦点。
- 去掉正文容器重复叠加的微透明背景，正文自身背景像素为零 Alpha；主窗口只保留一层 1/255 黑色命中表面。

## 真透明与鼠标交互的研究结论

当前使用 WPF AllowsTransparency=True，即 Windows 分层窗口。Windows 原生命中测试会让零 Alpha 像素透过鼠标，WPF 的透明 Brush 命中规则无法直接覆盖这一行为。

原版本的 WindowFrame、ReaderLayout、ReaderBackground 多层 1/255 背景叠加会产生更明显的底色。0.1.37 将其减少为单层，但依然不是完全透明背景。

可行的底层方向是非分层窗口 + WS_EX_NOREDIRECTIONBITMAP + DirectComposition：由窗口接收完整矩形区域的输入，透明画面由独立合成表面提供。微软示例明确展示了完全透明客户区仍可以完整命中鼠标并获得焦点。

这一方案需要改造透明模式的显示宿主与输入处理，并验证文字选择、滚轮、长按拖动、边缘缩放、点击穿透开关、Boss 隐藏、DPI 与多显示器行为。0.1.37 未实现该架构，也不把单层 1/255 描述为真透明。

参考：

- [Window Features / Layered Windows](https://learn.microsoft.com/en-us/windows/win32/winmsg/window-features)
- [Extended Window Styles](https://learn.microsoft.com/en-us/windows/win32/winmsg/extended-window-styles)
- [High-Performance Window Layering Using the Windows Composition Engine](https://learn.microsoft.com/en-us/archive/msdn-magazine/2014/june/windows-with-c-high-performance-window-layering-using-the-windows-composition-engine)

## 验证范围

位置策略、尺寸记忆、正文布局与背景 Alpha 通过不显示窗口的自动测试。未启动软件或操作桌面；真实激活/焦点、屏幕上的坐标以及鼠标交互仍由用户验证。
