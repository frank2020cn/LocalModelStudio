# Architecture

## 模块

- `Domain`：环境快照、部署等级和建议数据。
- `Hardware`：只读的 Windows 软硬件探测。
- `Feasibility`：将硬件转换为可解释的部署结论。
- `Downloads`：HTTP Range、断点续传、分片、重试与哈希校验。
- `Catalog`：带大小、许可证、发布者、基础模型、来源证据和 SHA-256 的可验证模型目录。来源分为 `Official`、`VerifiedCommunity` 和 `LocalAudited`。
- `Repair`：非管理员修复与需 UAC 修复的显式分离。
- `Deployment`：llama.cpp、GGUF、配置、模板和首次测试（M3）。
- `Runtime`：进程、PID、日志、API、Web 和防火墙管理（M3）。
- `App`：桌面向导与后台管理界面。

## 不可破坏的约束

1. 下载、模型、运行时、可变状态相互分离。
2. 任何停止操作必须校验完整可执行文件路径。
3. 启动后状态持久化失败必须回滚新进程。
4. 默认不使用管理员权限。
5. 模型推荐必须可解释，不仅输出一个文件名。

## M3 实例布局

- `runtimes\<runtime-id>`：经审计后导入的 llama.cpp 运行时，只在目标不存在时创建。
- `managed\<instance-id>`：不可变实例配置、聊天模板、模型硬链接及实例日志。
- `%LOCALAPPDATA%\LocalModelStudio\instances`：PID、可执行文件路径等每用户运行状态。
- 原始 GGUF 保留在原位置；同卷部署使用 NTFS 硬链接，避免重复占用几十 GB 空间。

启动和停止均以 `instance.json` 为信任边界。停止前必须确认状态文件中的 PID 仍存在，且该进程的完整可执行文件路径与实例配置一致；否则拒绝终止。

