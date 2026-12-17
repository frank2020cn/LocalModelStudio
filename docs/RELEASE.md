# 发布、安装、更新与回滚

## 发布物

运行 `tools\release\package-release.ps1` 会生成：

- `LocalModelStudio-<version>-win-x64.zip`
- `release-manifest.json`

ZIP 只包含管理器、图标、模型目录、文档和维护脚本。模型、llama.cpp 运行时、托管实例、下载缓存及日志不会进入发布包。

## 每用户安装

```powershell
.\tools\release\install.ps1 -PackageZip <zip> -ExpectedSha256 <sha256>
```

默认安装到 `%LOCALAPPDATA%\Programs\LocalModelStudio`，不需要管理员权限，不修改 PATH。也可以显式传入 `-InstallRoot`。

## 更新

关闭 LocalModel Studio 后运行：

```powershell
.\tools\release\apply-update.ps1 -PackageZip <zip> -ExpectedSha256 <sha256> -InstallRoot <安装目录>
```

更新前会在 `<安装目录>\backups` 建立备份。归档中的绝对路径和 `..` 路径会被拒绝，SHA-256 不匹配时不会解压。

## 回滚

```powershell
.\tools\release\rollback.ps1 -InstallRoot <安装目录> -BackupDirectory <安装目录内的备份目录>
```

回滚工具拒绝安装目录之外的备份。更新和回滚都只处理管理程序文件，不触碰 `models`、`runtimes`、`managed`、下载文件或原始 GGUF。
