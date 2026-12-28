# 路线图

> 基线：2026-12-16，V3.0.0 已正式发布，master 为 V3 主线。已交付事实见 [status.md](status.md)，历史规划见 [V3 开发期路线图](archive/v3-development/roadmap-v3-development.md)。以下是候选后续工作，不构成版本承诺。

## 优先：稳定维护

- 维护 V3 公共 API 冻结边界，优先修复可复现的问题及有证据的固件兼容性缺陷；不为未证实场景扩大架构。
- 保持用户指南、迁移说明、文档站版本导航和示例一致性。
- 已验收的 R420 / FX9600 与虚拟 1.0.1 / 1.1 / 2.0 作为回归基线；新增真机范围应独立记录固件、配置、操作和资源读回证据。
- 自动重连仍默认关闭，启用后有限次尝试；不自动恢复盘点或重放命令。

## Rust Reader Console 跨平台专项

- V3.0.x Rust TUI 发布范围仍为 Windows x64，不影响 C# CLI 已有的 Linux/macOS 发行包。
- 优先评估 Linux x64、macOS ARM64、macOS x64：原生编译、剪贴板、Host 生命周期、Unix PTY、终端交互及自包含发布包。
- 保持 C# SDK、共享业务层及 Host IPC 合同稳定；Windows ARM64、Linux ARM64 和更多终端环境随后评估。
- Zebra FX9600 有 3.0.1 候选的短流程 TUI 停止/断开/退出证据；完整端到端、长时间采集、断线和终端恢复仍需独立验收。R420 长压异常仍未解决，见 [3.0.1 记录](releases/v3.0.1.md)。

## SDK 与设备端后续研究

- 有实际设备及证据时扩展 1.1 / 2.0 真机互操作和厂商能力验证；目前只宣称虚拟互操作。
- 继续完善设备端确定性故障预设、报告行为、真实固件定义对齐和测试工具；不将虚拟设备宣称为 RF 模拟器。
- RF Survey、CLIENT_REQUEST_OP、更多厂商 profile、独立多设备编排等保留为有需求和证据后再设计的候选工作。
- 不把真实写入、锁、长时间诊断、拔线恢复等未完整验收场景宣传为已认证。

历史决策保留在 [ADR](adr/README.md)，具体硬件范围见 [验收记录](acceptance/reader-interoperability.md) 和 [兼容性矩阵](guides/compatibility.md)。
