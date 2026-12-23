# LocalModel Studio

**不用懂命令行，也能在自己的 Windows 电脑上跑本地大模型。**

LocalModel Studio 会先自动检测你的电脑配置，告诉你能跑多大的模型、该选哪个版本，然后帮你完成下载、部署和启动。整个过程不用敲命令，模型和数据都留在你自己的电脑上，不用上传到云端。

> 适合想试本地 AI、又不想折腾环境和参数的个人用户、工作室和小商家。

## 你是不是也遇到过这些问题？

- 想在本地跑大模型，但不知道自己的显卡和内存到底能跑多大的
- 教程里全是命令行、驱动、CUDA、量化版本，看一半就放弃了
- 模型文件好几个 GB，下载到一半断了，又要从头来
- 好不容易装好，速度慢、报错、路径有中文就出问题
- 担心把公司或客户资料发给云端 AI，数据不安全

LocalModel Studio 就是为了解决这些麻烦而做的。

## 它能帮你做什么？

1. **自动检测电脑配置**
   自动识别 CPU、内存、显卡和驱动情况，给出适合你这台电脑的模型规模和部署方案，不用自己猜参数。

2. **帮你挑模型、断点续传下载**
   从 Hugging Face 检索公开的 GGUF 模型，按与你硬件的匹配度排序；下载支持断点续传和 SHA-256 校验，断网也不用从头下载。

3. **一键部署，打开就能用**
   自动完成部署并提供中文 Web 界面和 OpenAI 兼容 API。部署时复用你本地已有的模型文件，不重复占用磁盘空间，也不修改原始模型。

4. **数据留在本机**
   服务默认只监听本机地址 `127.0.0.1`；如需局域网访问或修改防火墙规则，必须由你明确确认。你的对话和资料默认不出这台电脑。

## 快速开始

1. 前往 [GitHub Releases](https://github.com/frank2020cn/LocalModelStudio/releases) 下载最新版 `LocalModelStudio-<version>-win-x64.zip`
2. 解压后运行 `artifacts\LocalModelStudio.exe`
3. 按界面提示完成环境检测，选择推荐模型，下载并启动
4. 在内置中文 Web 界面里开始对话，或通过 OpenAI 兼容 API 接入你自己的应用

系统要求：Windows x64。无需额外安装 SDK。

## 和其他本地模型工具有什么不同？

LocalModel Studio 基于官方 llama.cpp，重点不是“又一个聊天界面”，而是把最容易劝退新手的环节自动化：

- 先判断你的电脑**能跑什么**，再推荐模型，而不是让你下载完才发现跑不动
- 下载可恢复、带校验，大文件下载更稳
- 复用本地已有模型文件，避免同一模型占两份磁盘
- 中文界面、自动调优和在线更新，减少后续维护成本

## 需要有人帮你部署？

如果你是个人、工作室或小商家，希望有人帮你把本地模型部署到电脑或局域网里，并进一步接入客服问答、文档整理、报价等自动化流程，可以这样联系我：

想咨询部署或小商家自动化，可以先开一个 GitHub Issue 说明你的电脑配置和想解决的问题（请不要在 Issue 里公开私人联系方式），我看到后会回复；也可以通过我发布内容的小红书或闲鱼私信联系。

---

## 界面预览

| 1. 环境与可行性 | 2. 模型与下载 |
| :---: | :---: |
| ![环境与可行性](docs/images/page-1-env.png) | ![模型与下载](docs/images/page-2-models.png) |
| **3. 部署与管理** | **4. 帮助与更新** |
| ![部署与管理](docs/images/page-3-deploy.png) | ![帮助与更新](docs/images/page-4-update.png) |

---

---

## 核心功能细节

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

---

## 从源码编译

环境要求：Windows x64（内置 .NET Framework 4.8 `csc.exe`，无需额外安装 SDK）。

```cmd
build.cmd
```

编译产物输出至 `artifacts\LocalModelStudio.exe`。

---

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

---

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。模型权重与第三方运行时遵循各自的许可协议。
