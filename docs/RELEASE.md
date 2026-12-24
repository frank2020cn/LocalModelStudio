# 发布、在线热更新、安装与回滚

## 发布物（单文件绿色版）

运行 `tools\release\package-release.ps1`（默认自动读取 `src\App\AppInfo.cs` 中的版本号）会在 `artifacts\release` 生成：

- `LocalModelStudio.exe`（单个独立 Windows x64 应用程序，已内嵌应用图标、内置中文 Web 界面、基础模型目录与受控模板）
- `release-manifest.json`（记录版本号、文件大小与 SHA-256）

发布物不包含任何多级子目录，也不包含 GGUF 模型权重、llama.cpp 运行时、托管实例、下载缓存或日志。

## 应用内自动检查与在线热更新

- 软件启动后会自动只读查询已配置 GitHub 仓库的 `/releases/latest`（可在“4. 帮助与更新”中开关启动自动检查）。
- 点击 **“立即在线更新”** 后，程序使用 4 分片可恢复下载器拉取最新版 `LocalModelStudio.exe` 并交叉核对 `release-manifest.json` 与 GitHub 资产 SHA-256，校验通过后自动备份旧版可执行文件、完成替换并重启（不影响 `models`、`runtimes`、`managed` 与原始 GGUF）。

## 首次使用与手动覆盖

- **直接运行**：从 GitHub Releases 下载单个 `LocalModelStudio.exe`，放到任意文件夹双击即可运行。
- **手动升级**：下载新版 `LocalModelStudio.exe` 直接覆盖原程序即可。

## 维护脚本与自动化发布（开发者）

- `tools\release\install.ps1` / `apply-update.ps1` / `rollback.ps1`：支持面向单文件 `LocalModelStudio.exe` 的哈希校验安装、备份更新与回滚测试（`tests\run-release-test.ps1`）。
- `tools\release\publish-github.ps1`：执行编译、矩阵校验、下载与发布回归测试、打包单文件 `LocalModelStudio.exe` 与 `release-manifest.json` 并发布至 GitHub Release。
- `.github\workflows\ci-release.yml`：在 `main` 推送/PR 时自动构建并运行全部回归测试；推送 `v*` 标签时自动发布单文件 `LocalModelStudio.exe` 与 `release-manifest.json`。
