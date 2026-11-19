# 文件与开发数据约定

禁止批量删除文件或目录。不要使用 `del /s`、`rd /s`、`rmdir /s`、`Remove-Item -Recurse`、`rm -rf`。需要删除文件时，只能一次删除一个明确路径的文件。如果需要批量删除，应停止操作并询问用户，让用户手动删除。

## 固定开发数据

- Match 开发版统一使用仓库根目录下的 `UserData/Match`，保存书库数据库、阅读进度、书签、快捷键、外观设置和私有字体。开发升级必须继续使用这份数据。
- 当前开发 EXE 所在目录的 `Data` 通过目录连接指向该固定目录。使用 `tools/connect-match-development-data.ps1 -ExecutableDirectory <版本目录>` 建立连接；Match 构建脚本会在分发包生成后执行该步骤。
- 不删除、不重置、不覆盖固定数据目录。首次迁移先用 SQLite backup API 生成一致快照，保留 WAL 中已提交的进度；原目录归档至 `UserDataBackups/DevelopmentData`。
- 已有两份不同数据时不自动合并或覆盖。历史版本独立数据保持原状。
- 自动测试使用 `artifacts/test-temp` 中独立的测试数据，不能使用真实 `UserData/Match`。
- 便携 ZIP、安装包及公开产物不得包含个人数据。先生成并核验分发包，再连接本机开发数据。安装包排除 `Data` 与 `UserData`。
- `UserData` 和数据备份不提交版本控制。书库继续引用用户原有书籍文件，不自动搬移或修改原书。
