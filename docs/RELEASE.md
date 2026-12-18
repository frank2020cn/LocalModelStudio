# 发布、在线热更新、安装与回滚

## 发布物

运行 `tools\release\package-release.ps1`（默认自动读取 `src\App\AppInfo.cs` 中的版本号）会生成：

- `LocalModelStudio-<version>-win-x64.zip`
- `release-manifest.json`

ZIP 只包含管理器可执行文件、图标、内置中文 Web 界面、模型目录、受控模板和维护脚本（`artifacts\LocalModelStudio.exe`、`assets`、`catalogs`、`templates`、`tools\release`）。模型、llama.cpp 运行时、托管实例、下载缓存及日志不会进入发布包。

## 应用内自动检查与在线热更新

- 软件启动后会自动只读查询已配置 GitHub 仓库的 `/releases/latest`（可在“4. 帮助与更新”中开关启动自动检查）。
- 检测到新版本后，顶部状态栏和“4. 帮助与更新”页面会提示版本号、更新包大小与 SHA-256 摘要。
- 点击 **“立即在线更新”** 后，程序使用 4 分片可恢复下载器拉取 `LocalModelStudio-<version>-win-x64.zip` 并交叉核对 `release-manifest.json` / GitHub 资产 SHA-256，校验通过后在外部进程调用 `apply-update.ps1` 自动备份当前版本、替换文件并重新启动（不影响 `models`、`runtimes`、`managed` 与原始 GGUF）。

## 每用户安装

```powershell
.\tools\release\install.ps1 -PackageZip <zip> -ExpectedSha256 <sha256>
```

默认安装到 `%LOCALAPPDATA%\Programs\LocalModelStudio`，不需要管理员权限，不修改 PATH。也可以显式传入 `-InstallRoot`。

## 命令行更新与回滚

关闭 LocalModel Studio 后运行：

```powershell
.\tools\release\apply-update.ps1 -PackageZip <zip> -ExpectedSha256 <sha256> -InstallRoot <安装目录>
```

更新前会在 `<安装目录>\backups` 建立备份。归档中的绝对路径和 `..` 路径会被拒绝，SHA-256 不匹配时不会解压。

```powershell
.\tools\release\rollback.ps1 -InstallRoot <安装目录> -BackupDirectory <安装目录内的备份目录>
```

回滚工具拒绝安装目录之外的备份。更新和回滚都只处理管理程序文件，不触碰 `models`、`runtimes`、`managed`、下载文件或原始 GGUF。

## 发布到 GitHub

1. **本地一键发布（推荐）**：
   先确保代码已提交且工作区干净，再运行：
   ```powershell
   .\tools\release\publish-github.ps1
   ```
   脚本会自动完成 `build.cmd` 编译、硬件矩阵校验、`run-download-test.ps1`、`run-release-test.ps1`、打包生成清单与说明、创建 annotated tag `v<version>`、推送 `main` 与 Tag 到 `origin`，并通过 `gh release create` 上传 ZIP 与 `release-manifest.json`（支持 `-DryRun` 预检）。

2. **GitHub Actions 自动构建与发布**：
   仓库内置 `.github/workflows/ci-release.yml`：向 `main` 推送或提交 PR 时自动在 `windows-latest` 执行构建与全部回归测试；推送 `v*` 标签时额外自动校验版本一致性并创建 GitHub Release。
