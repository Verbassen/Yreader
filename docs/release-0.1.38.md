# Yreader 0.1.38

## 纯文字透明模式：拖动后快捷键

- 移除长按拖动路径中的 Keyboard.ClearFocus；这一步曾清空键盘焦点，拖动返回后又未恢复。
- DragMove 返回后恢复主窗口键盘及逻辑焦点，并在布局/原生循环完成后的空闲阶段再次确认。
- 观察 WM_EXITSIZEMOVE，覆盖系统边缘缩放结束后的焦点恢复。不消耗原生消息，不替代 Windows 的移动/缩放机制。
- 用户中途切到其他应用、隐藏软件或最小化时，不主动抢回焦点；停用/隐藏窗口会取消尚未执行的延迟焦点请求。

## 隐蔽缩放提示

- 平时没有可见边框、常驻按钮或背景遮罩。
- 鼠标进入边缘内侧 28 DIP 范围时，临时显示淡细边框及四个短 L 形角标。黑白细线组合兼顾明暗背景。
- 四角的原生斜向缩放区域扩大为 24×24 DIP；边缘缩放区域为 10 DIP。正常模式恢复原来的边缘设置。
- 通过 WindowChrome.ResizeGripDirection 指定角落的原生缩放方向，保留 Windows 的斜向光标和缩放行为。
- 监听非客户区鼠标移动、离开消息，保证光标进入原生缩放区后仍有提示。进入正文、离开软件、停用窗口、完成拖动/缩放或退出透明模式时隐藏；点击穿透开启时不显示。
- 角标是覆盖层，不参与正文布局，也不改变正文背景透明度。

## 验证边界

新增边缘检测、角标几何及极小窗口的自动测试，保留原有阅读定位/分页回归测试。测试不显示桌面窗口、不模拟真实用户输入。实际拖动后的键盘焦点与斜向缩放体验由用户自行验证。

原生行为参考：[WindowChrome](https://learn.microsoft.com/en-us/dotnet/api/system.windows.shell.windowchrome?view=windowsdesktop-10.0)、[Mouse Input Overview](https://learn.microsoft.com/en-us/windows/win32/inputdev/about-mouse-input)。
