<p align="center"><img src="src/Yreader.App/Assets/Yreader-128.png" width="80" alt="Yreader 图标"></p>
<h1 align="center">Yreader Match</h1>
<p align="center">Windows 本地阅读器 · TXT 与 EPUB · 透明阅读 · 截图匹配排版</p>
<p align="center">
  <a href="https://github.com/Verbassen/Yreader/releases/download/Match1.7.0/Yreader-Match-1.7.0-win-x64-setup.exe"><strong>下载安装版</strong></a>　·　
  <a href="https://github.com/Verbassen/Yreader/releases/download/Match1.7.0/Yreader-Match-1.7.0-win-x64-portable.zip"><strong>下载便携版</strong></a>　·　
  <a href="https://github.com/Verbassen/Yreader/releases/tag/Match1.7.0">1.7.0 发行说明</a>
</p>

![日间书架，顶部可继续上次阅读，下方按封面浏览书籍](docs/screenshots/shelf-illustrated.png)

**1.7.0 会记住你退出时的阅读方式。** 晚上读到一半，第二天打开就能接着读。如果上次用的是单行透明窗口，重启后文字会直接出现在原来的位置，窗口大小、字体和行距也会保留。

## 选择适合你的版本

支持 Windows 10（内部版本 19044 及以上）和 Windows 11 x64。两个版本都自带 .NET 运行环境，无需另装 SDK 或下载识别模型。

| 版本 | 怎么开始 | 书库、进度和设置保存在哪里 |
| --- | --- | --- |
| [安装版 · 56.4 MiB](https://github.com/Verbassen/Yreader/releases/download/Match1.7.0/Yreader-Match-1.7.0-win-x64-setup.exe) | 运行安装程序，之后从开始菜单打开 Yreader Match | `%LOCALAPPDATA%\Yreader-Match` |
| [便携版 · 77.6 MiB](https://github.com/Verbassen/Yreader/releases/download/Match1.7.0/Yreader-Match-1.7.0-win-x64-portable.zip) | 完整解压到可写目录，双击 `Yreader.exe` | 解压目录下的 `Data` |

升级前请右键托盘图标选择 **退出**。安装版和便携版各自保存进度。升级便携版时请先备份并保留原来的 `Data` 文件夹。书库记录的是原书路径，换电脑时还要带上 TXT 或 EPUB 文件。

## 从书架开始

点击 **导入**，或把文件拖进窗口。双击书籍打开，读过的书可以从顶部 **继续阅读**。如果原文件换了位置，在书籍的 **•••** 菜单里选择 **重新定位源文件**。

| 夜间书架 | 隐藏封面 |
| --- | --- |
| ![夜间书架的月色车站和书籍封面](docs/screenshots/shelf-night.png) | ![关闭封面后以紧凑列表显示书名和进度](docs/screenshots/shelf-private-night.png) |
| 按 **F10** 切换日夜主题。EPUB 优先用书内封面，TXT 和缺少封面的书使用本地绘制的书名封面。 | 点击书架右上角的眼睛，或在 **设置 → 书架外观** 关闭封面和首页插画。**书名和进度仍然可见**，章首插画可单独关闭。 |

## 阅读与查找

按 **F11** 进入全屏。把鼠标移到顶部或底部就能调出工具栏和进度条。可以切换分页或滚动阅读，点击底栏的 ▶ 开始自动阅读，分页时按间隔翻页，滚动时按设定速度移动。

![全屏双栏阅读，工具栏收起后正文占用整个屏幕](docs/screenshots/reader-fullscreen.png)

<table>
<tr>
<td width="32%"><img src="docs/screenshots/search-sidebar.png" alt="搜索单字“去”，按章节列出带高亮的正文摘录"></td>
<td>

**想找一句读过的话？** 打开侧栏的放大镜，输入关键词后按回车。单个汉字也能搜，结果按章节分组。点击摘录跳到原文，用底栏的撤回按钮回到刚才的位置。

**想留住这一页？** 按 **Ctrl + M** 添加书签。以后可以在侧栏的书签页或书架的书签列表里找到它。

</td>
</tr>
</table>

<details>
<summary>查看日间与夜间阅读页设计稿</summary>

以下是阅读界面的设计参考。其余配图均来自 1.7.0 测试书库的实际窗口。

| 日间 · 水墨车站 | 夜间 · 月下站台 |
| --- | --- |
| ![日间阅读页设计稿](src/Yreader.App/Assets/StationDay.png) | ![夜间阅读页设计稿](src/Yreader.App/Assets/StationNight.png) |

</details>

## 透明阅读与启动恢复

阅读时按 **Ctrl + B** 切换纯文字透明模式。拖动窗口调整位置和宽高，用 **Ctrl + T** 切换置顶。可以单独调节文字与背景的透明度，也可以只显示一行。

| 完全退出时的界面 | 下次启动 |
| --- | --- |
| 普通或全屏阅读 | 回到原书、章节和进度，恢复窗口、侧栏、置顶和全屏状态 |
| 纯文字透明模式 | 直接恢复透明窗口的位置、宽高、单行布局和文字样式 |
| 书架、设置或操作指南 | 打开书架 |
| 原书已移走或无法读取 | 返回书架，等待重新定位 |

默认点击右上角的关闭按钮会隐藏到托盘。要验证恢复效果，升级后先打开一本书，保持阅读界面，右键托盘图标选择 **退出**，再启动应用。想让下次打开时显示书架，就先回到书架再退出。

点击穿透、自动阅读和临时隐藏需要手动重新开启。若开启穿透后无法点击窗口，右键托盘图标选择 **关闭点击穿透** 或 **恢复正常阅读**。

## 用截图匹配排版

看到一段舒服的排版，可以让 Yreader 参照它调整正文。截图和识别在本机完成。下图左侧是原图，右侧是预览，两边的字中心距均为 40 px，行距均为 72 px。

![截图匹配排版，原图与阅读预览并排，可分别勾选字号、字距和行距](docs/screenshots/font-match.png)

1. **取样**　按 **Ctrl + Alt + F**，框选同一段内 4 至 6 行清晰正文，避开标题和分栏。只匹配字距时，至少选中四个连续汉字。
2. **选字体**　在匹配窗口按 **Ctrl + F**，输入中文或英文字体名。自动推荐的是相近字体，字重可手动调整。
3. **对齐字距**　先调字号，再点字距旁的 **按原图**。字中心距是相邻汉字中心之间的距离，字距框显示的是额外间隔。设为 0 恢复默认，负值让文字更紧凑。
4. **应用**　只勾选需要更改的项目。例如只勾选行距，就能保留当前字体与字号。结果不理想时可在匹配窗口撤销。

<details>
<summary>查看排版设置与常用快捷键</summary>

![阅读排版设置，含预览、字体、字距、行高和透明度](docs/screenshots/settings.png)

| 默认按键 | 功能 |
| --- | --- |
| ↑ / ←　或　↓ / → | 上一页或下一页 |
| Ctrl + [　或　Ctrl + ] | 上一章或下一章 |
| Ctrl + M | 添加书签 |
| F10 / F11 | 切换昼夜主题或全屏 |
| Ctrl + B / Ctrl + T | 切换纯文字透明模式或置顶 |
| Ctrl + Alt + F | 框选截图匹配排版 |
| Ctrl + F | 在匹配窗口搜索字体 |

快捷键可在设置中修改，操作指南会显示当前绑定。

</details>

## 从源码构建

`match` 分支基于 0.1.56 的本机字体匹配版独立开发。在 Windows x64 上准备 [.NET 10 SDK](global.json)。构建安装包还需将 Inno Setup 编译器放在 `.tools\innosetup\ISCC.exe`。在本分支根目录按需选择一条命令运行。

```powershell
# 只生成便携版
./build-match.ps1 -SkipInstaller

# 同时生成便携版和安装包
./build-match.ps1
```

首次构建会还原 NuGet 依赖。已有完整的本地缓存时可加 `-Offline`。脚本运行测试后将产物写入 `artifacts`。同版本输出目录已存在时脚本会停止，以免覆盖。分发包生成并校验后，本机开发版才会连接到 [固定开发书库](docs/development-data.md)。

1.7.0 独立构建通过，211 项测试全部通过。阅读恢复测试使用临时书库和隐藏窗口。

[完整更新记录](docs/release-1.7.0.md) · [测试记录](releases/Match1.7.0-validation.json) · [SHA-256 校验值](releases/SHA256SUMS-Match1.7.0.txt) · [第三方组件](THIRD-PARTY-NOTICES.md)
