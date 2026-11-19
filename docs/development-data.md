# 固定开发数据目录

Match 的开发数据固定在项目根目录的 **`UserData/Match`**。以后更新 EXE 或生成新的开发版本，继续使用同一份书库、阅读进度、书签、快捷键、外观设置与私有字体，不必重新配置。

本机开发版继续沿用已有的固定数据。迁移使用 SQLite backup API，包含尚在 WAL 中的已提交进度；原数据目录完整保存在 `UserDataBackups/DevelopmentData`，不自动删除。

开发版目录中的 `Data` 是连接到固定目录的入口，仍可以像普通文件夹一样查看。日常可使用 `artifacts/版本入口/Yreader Match 开发版.lnk`，后续构建会更新该入口到最新开发版。

## 构建与数据保护

- `build-match.ps1` 先构建和测试，生成便携 ZIP、安装包及校验值，最后才把本机开发目录的 `Data` 连接到 `UserData/Match`。
- 分发包不携带个人书库或设置。便携包解压后仍使用自己的 `Data`；安装版仍使用 `%LOCALAPPDATA%/Yreader-Match`。
- 历史版本的独立数据保持原样，不将不同方向的数据自动混合。以后需要切换数据来源时，保留两份数据并显式选择。
- 如果当前版本正在运行，先正常退出再首次迁移，避免设置与进度在迁移中变化。

## 常用位置

| 内容 | 位置 |
| --- | --- |
| 固定开发数据 | `UserData/Match` |
| 书库、进度与书签 | `UserData/Match/yreader.db`，运行时可能同时存在 WAL/SHM |
| 快捷键、字体、行距与其他设置 | `UserData/Match/settings.json` |
| 软件私有字体 | `UserData/Match/Fonts` |
| 原始数据备份 | `UserDataBackups/DevelopmentData` |

书库保存原书文件的位置，书籍 TXT／EPUB 继续留在原来的目录；此次不会搬移原书。请保留原书文件，尤其不要把书籍源文件放进准备移除的版本目录。

自动测试在 `artifacts/test-temp` 使用独立样本，不读取或改写这份个人开发数据。用户数据和备份均已从版本控制中排除。
