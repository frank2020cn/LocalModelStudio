# LocalModel Studio

Windows 本地大模型检测、下载、部署与运行管理工具。

## 当前里程碑

M1 环境检测与可行性评估：

- Windows、CPU、RAM、GPU、NVIDIA 驱动与显存检测
- 磁盘空间、PowerShell、Git、Python、nvidia-smi 检测
- 部署可行性分级
- 模型规模、量化和推理方案建议
- 可读的环境报告
- 首页环境表显示每项实时状态，并在对应行提供处理入口
- 环境检测与修复已合并到首页；每一行直接显示状态和“处理”按钮，缺失 Git、Python、PowerShell 等工具不再与修复入口分离
- 安全批量修复仅创建项目隔离目录；防火墙继续使用明确确认和 UAC，驱动、运行库及磁盘操作不会静默执行
- LAN 状态同时检查实例配置、实际监听及中英文 Windows 防火墙输出；可区分未配置、已配置但服务停止和监听正常

M2 环境修复计划、模型目录与可恢复下载：

- 修复项按安全自动、用户确认、管理员/UAC 和仅手动分级
- 基于 RAM、VRAM、磁盘和 MoE 特性的模型目录推荐
- 支持官方发布、已验证社区发布和本地审计三级来源
- 仅对已验证发布者、基础模型、文件大小、许可证、下载地址和 SHA-256 的条目启用下载
- HTTP Range 四分片并发、暂停/继续、指数退避重试、合并和 SHA-256 校验
- 模型列表使用复选框多选，支持全选可下载项和清除选择
- 模型表格取消整行选择色块；目标目录中大小与 SHA-256 均匹配的文件显示“已下载”并禁止重复勾选
- 下载目录可浏览或手动指定；批量开始前校验目标磁盘总空间
- 多模型按顺序下载并分别校验 SHA-256，单个失败不会覆盖原文件或阻断其他已勾选项
- “联网刷新推荐”按 RAM、VRAM、磁盘与推理模式读取可信 Hugging Face 仓库元数据，覆盖 Qwen、Mistral、Phi、DeepSeek Distill 与 Gemma 等家族
- 仅在公开仓库提供单文件 GGUF、文件大小和 LFS SHA-256 且无需登录许可时启用直接下载；门控模型只展示说明
- 已收录 Qwen 官方 `Qwen3-8B-Q4_K_M.gguf`

M3 自动部署与运行管理：

- 导入已审计的 llama.cpp CUDA 运行时，不覆盖已有运行时
- 使用 NTFS 硬链接复用本地 GGUF，不复制、不移动原始模型
- 生成相互隔离的实例配置、模板、日志和运行状态
- 启动、停止、健康检查、日志查看及 CPU/GPU/RAM/VRAM 状态监控
- OpenAI-compatible API、本地 Web 入口与 API 地址复制
- 默认仅监听 `127.0.0.1`；局域网模式提供防火墙检测及需 UAC 确认的修复
- 停止服务前同时校验 PID 与完整可执行文件路径，状态写入失败自动回滚进程
- 部署页从已下载且 SHA-256 通过的模型生成下拉列表，可自动选择现有 CUDA/CPU 运行时、GGUF 内置模板或受控外部模板
- “一键部署”自动完成 GGUF 文件头检查、运行时匹配、模板匹配、MoE、Context 和实例 ID 配置；原路径输入保留为高级覆盖

M4 自动调优、稳定性测试与诊断：

- 管理器内置“性能/稳定性测试”“自动调优”“导出诊断包”三个入口
- 测量加载时间、RAM/VRAM/GPU 峰值、首 token、prompt 和 generation tokens/s
- 验证中文多轮、代码生成、普通长上下文、接近 context 上限及超限受控拒绝
- 扫描服务日志中的 CUDA error、out of memory 和 fatal
- 自动比较 MoE expert CPU offload 候选，只生成推荐报告，不静默改写已有实例
- ZIP 诊断包仅包含环境、配置、报告和最近日志，明确排除模型及可执行文件
- 针对已实测的 Qwen3.6-35B、64GB RAM、8GB VRAM 组合，新部署默认采用 `-ncmoe 34`

M5 发布、更新、回滚与多机型验证：

- 生成带版本、大小和 SHA-256 清单的 Windows x64 便携 ZIP
- 提供不需要管理员权限、不修改 PATH 的每用户安装脚本
- 更新前备份管理程序文件，失败时自动尝试恢复
- 回滚仅接受安装根目录内部且标记完整的备份
- 发布包明确排除 GGUF、llama.cpp 运行时、实例、日志及下载缓存
- 支持启动自动检查 GitHub Release 并在应用内一键在线热更新（4 分片下载 + SHA-256 校验 + 备份替换重启）
- 提供 `tools\release\publish-github.ps1` 与 `.github\workflows\ci-release.yml` 完成自动测试、打标与 GitHub Release 发布
- 使用 7 组合成硬件快照验证 8GB–64GB RAM、CPU-only、6GB–24GB VRAM 和磁盘不足分支

## 构建

双击 `build.cmd`，输出位于 `artifacts\LocalModelStudio.exe`。

下载回归测试：`tests\run-download-test.ps1`。它仅监听 `127.0.0.1:18081`，生成 8 MiB 本地数据，验证分片断点续传与哈希。

部署回归测试：`tests\run-deployment-test.ps1`。它只启动指定的托管实例，等待健康检查、执行一次中文 OpenAI API 生成、记录资源状态，并在 `finally` 中停止该实例。默认冷启动超时为 240 秒。

发布链路回归：`tests\run-release-test.ps1`。它在 `artifacts` 下创建隔离安装目录，验证打包、SHA-256、安装、更新、回滚和发布包排除规则，不修改正式安装或模型资源。

M5 发布包位于 `artifacts\release`。完整操作说明见 `docs\RELEASE.md`。

M3 基线配置为 Qwen3.6-35B-A3B IQ4_NL、8192 context、8 CPU threads、38 层 MoE CPU offload、Flash Attention、Q8_0 KV cache；RTX 2060 SUPER 参与 CUDA 推理。首次冷加载约 129 秒，系统文件缓存后约 7 秒，服务工作集约 18.7–19.5 GiB。

M4 实测比较：`-ncmoe 38` 平均生成 26.65 tok/s、VRAM 3792 MiB；`-ncmoe 34` 平均生成 28.27 tok/s、VRAM 5568 MiB，速度提高约 6.1%，并保留约 2.6 GiB 显存余量。最终 8K 稳定性测试全部通过：近上限 prompt 约 287.28 tok/s，流式首 token 约 0.28 秒，超限请求返回受控 4xx，未发现 CUDA OOM 或崩溃。

当前使用 Windows 自带 .NET Framework 4.8 编译器保证立即可构建。`.tools\dotnet-install.ps1` 保留用于后续迁移到项目私有 .NET 8 SDK，不修改系统 PATH。

## 安全原则

- 默认仅监听 127.0.0.1。
- 管理员操作、驱动、防火墙和系统设置必须明确确认。
- 不删除或覆盖用户原始模型。
- 下载组件必须校验来源和 SHA-256。
- 不以“官方/社区”单一标签决定可信性；社区量化必须可追溯到基础模型、量化者、发布页和文件哈希。

