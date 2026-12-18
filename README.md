# LocalModel Studio

Windows 本地大模型**环境检测、模型下载、零冗余部署、性能调优与在线热更新**一体化桌面工作台（基于官方 [llama.cpp](https://github.com/ggml-org/llama.cpp)）。

```mermaid
flowchart LR
    A["1. 环境与可行性<br/>硬件评估 · 便携工具修复"] --> B["2. 模型与下载<br/>HF 实时检索 · 分片续传 · SHA-256"]
    B --> C["3. 部署与管理<br/>硬链接部署 · WebUI · API · 调优"]
    C --> D["4. 帮助与更新<br/>自动检查 · 一键在线热更新"]
```

---

## 界面预览

| 1. 环境与可行性 | 2. 模型与下载 |
| :---: | :---: |
| ![环境与可行性](docs/images/page-1-env.png) | ![模型与下载](docs/images/page-2-models.png) |
| **3. 部署与管理** | **4. 帮助与更新** |
| ![部署与管理](docs/images/page-3-deploy.png) | ![帮助与更新](docs/images/page-4-update.png) |

---

## 核心功能

- **硬件与环境自动评估**
  - 自动探测 Windows、CPU、RAM、NVIDIA CUDA / AMD Vulkan / Intel Arc 计算生态、驱动、磁盘与全盘已有模型/运行时。
  - 给出可解释的模型规模、量化与后端方案；支持便携安装缺失的 Git / Python，及需明确确认的 UAC 防火墙规则修复。
- **可信模型检索与断点续传**
  - 从 Hugging Face 实时检索公开单文件 GGUF 并按主机硬件匹配度评分排序，支持“指令/对齐、Uncensored、推理、编程、中文优先”分类筛选。
  - 4 分片 HTTP Range 并发断点续传与强制 SHA-256 校验；提供“已安装 / 已下载未安装 / 在线获取”三视图与安全卸载清理。
- **零冗余部署、Web 界面与调优**
  - 通过 NTFS 硬链接复用本地 GGUF（不复制、不修改原始模型文件），自动处理非 ASCII 路径兼容，隔离实例配置、模板与日志。
  - 提供 OpenAI 兼容 API（默认仅监听 `127.0.0.1`，可选局域网与防火墙检测）、中文内置 Web 界面 / 原版英文切换、稳定性压测、MoE `-ncmoe` 自动调优与无模型诊断包导出。
- **自动检查与一键在线热更新**
  - 启动自动查询 GitHub Release；点击 **“立即在线更新”** 即可 4 分片下载、交叉校验 `release-manifest.json` 与资产 SHA-256、自动备份旧版本并重启完成替换（不影响模型、运行时与实例数据）。

---

## 快速开始

### 方式一：下载便携发行版（推荐）

1. 前往 [GitHub Releases](https://github.com/frank2020cn/LocalModelStudio/releases) 下载最新的 `LocalModelStudio-<version>-win-x64.zip`。
2. 解压后直接运行 `artifacts\LocalModelStudio.exe`，或使用每用户安装脚本（无需管理员权限，不修改 PATH）：

```powershell
.\tools\release\install.ps1 -PackageZip .\LocalModelStudio-<version>-win-x64.zip -ExpectedSha256 <sha256>
```

### 方式二：从源码编译

环境要求：Windows x64（内置 .NET Framework 4.8 `csc.exe`，无需额外安装 SDK）。

```cmd
build.cmd
```

编译产物输出至 `artifacts\LocalModelStudio.exe`。

---

## 常用测试与发布命令

| 用途 | 命令 |
|---|---|
| 硬件规则矩阵校验 | `artifacts\LocalModelStudio.exe --validate-matrix artifacts\matrix` |
| 分片断点续传测试 | `powershell -ExecutionPolicy Bypass -File tests\run-download-test.ps1` |
| 部署启停回归测试 | `powershell -ExecutionPolicy Bypass -File tests\run-deployment-test.ps1` |
| 安装/更新/回滚测试 | `powershell -ExecutionPolicy Bypass -File tests\run-release-test.ps1` |
| 一键打包并发布 GitHub | `powershell -ExecutionPolicy Bypass -File tools\release\publish-github.ps1` |

---

## 安全原则

- **默认本地回环**：服务默认仅监听 `127.0.0.1`；局域网开放与防火墙规则修改均需用户确认与 UAC 授权。
- **不破坏原始模型**：同卷通过 NTFS 硬链接挂载，不删除或覆盖用户原始 GGUF 文件。
- **严格校验来源与哈希**：所有模型、运行时、工具及在线更新包均强制校验来源与 SHA-256。
- **隔离运行状态**：停止服务前校验 PID 与完整可执行文件路径；发布包明确排除模型权重、运行时、实例与日志。

---

## 相关文档

- [系统架构与实例布局](docs/ARCHITECTURE.md)
- [模型可信度与下载策略](docs/MODEL-TRUST-POLICY.md)
- [模型类型分类说明](docs/MODEL-TYPES.md)
- [发布、热更新、安装与回滚](docs/RELEASE.md)
- [里程碑路线图](docs/ROADMAP.md)
