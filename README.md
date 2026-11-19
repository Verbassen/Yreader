# Yreader Match1.3.0

本分支 `match` 保存 **Yreader Match 1.3.0** 最新源码，版本标签为 `Match1.3.0`。基于接入 FontID 前的 0.1.56 源码备份继续开发，不依赖字体识别模型。完整更新见 [本版说明](docs/release-1.3.0.md)。

## 本版功能

- Windows 本地 TXT / EPUB 阅读、书库、进度、书签、搜索和自动阅读。
- 本机字体和视觉字号匹配，支持目标应用缩放后的截图取样。
- 正文行高支持 0.5–3 倍；自动测量要求同段四行可靠文字，样本不足时仍可手动调整。小于 1 倍时文字可能重叠。
- 设置中调整字体粗细（100–900，400 为常规）；识别窗口手动调节并实时对照截图，支持独立应用和撤销。暂不自动识别粗细，效果取决于字体提供的字重。
- 隐蔽模式下调整字体保持文本框大小；字体识别可在阅读窗口隐藏或最小化时独立呼出，Esc 取消或关闭。
- 开发书库、进度、快捷键和外观统一保存在 `UserData/Match`，升级继续沿用；详见 [固定数据说明](docs/development-data.md)。

## 版本区分

| 方向 | 用途 | 维护约定 |
| --- | --- | --- |
| Classic | 经典阅读 | 独立维护，未来可使用 `classic` 分支 |
| **Match** | **无模型的本机字体、字号、行距与粗细调节** | **当前 `match` 分支，版本标记 `Match1.3.0`** |
| Vision | FontID 模型识别 | 独立维护，未来可使用 `vision` 分支 |

本次只更新 Match，不修改现有 `main` 和历史标签。分支只放当前源码和必要说明，个人数据、模型、依赖缓存、历史分发包及本机开发目录不提交。

## 构建

需要 Windows 10/11 x64、.NET SDK 10.0.401 或兼容的 10.0 SDK；生成安装包另需 Inno Setup。

```powershell
# 便携包；首次构建需要联网还原 NuGet 依赖
./build-match.ps1 -SkipInstaller

# 同时生成安装包：先将 Inno Setup 放在 .tools/innosetup/ISCC.exe
./build-match.ps1

# 本机已有完整依赖缓存时可加 -Offline
```

构建流程先运行完整测试，再生成 `artifacts/Yreader-Match-1.3.0-direct` 和便携 ZIP；安装包可选。分发包生成后，开发目录才连接到 `UserData/Match`，分发包不包含个人数据。

开发和仅测试可使用：

```powershell
dotnet build Yreader.slnx -c Release
dotnet tests/Yreader.Tests/bin/Release/net10.0-windows10.0.19041.0/Yreader.Tests.dll -noLogo
```

发布前完整检查 **178 项通过，0 失败**。本次只调整分支入口、构建目录和说明，应用与测试源码与本机通过检查的 Match 1.3.0 保持一致。分发包摘要见 [SHA256SUMS](releases/SHA256SUMS-Match1.3.0.txt)。

第三方组件说明见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
