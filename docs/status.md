# 当前状态 / Current status

> V3 维护阶段；3.0.0 是 2026-12-16 已发布基线，本源码面向 3.0.1 维护补丁。本文只描述当前能力、验收范围和明确限制；未来工作见 [roadmap](roadmap.md)，开发过程见 [历史状态归档](archive/v3-development/status-history.md)。精确 API 签名以 [公共声明索引](guides/v3-public-api-reference.md) 为准。

## V3 release status

- 已发布基线（3.0.1 准备时）：`3.0.0`，Tag `v3.0.0` 指向 `a801a60`；`master` 为 V3 维护主线。预览版 `3.0.0-preview.1`（`0aebe05`）和 V2 为历史发布。
- 四个公开 NuGet：`LlrpSdk`、`LlrpSdk.Extensions.Impinj`、`LlrpSdk.Extensions.Zebra`、`LlrpDevice.Virtual.Hosting`；应用目标为 .NET 10，配套包使用相同版本。
- [3.0.1 发布与升级说明](releases/v3.0.1.md)：以 P1 修复为范围，1.1/2.0 仍仅虚拟验收；R420 长压异常未解决，不宣称长压通过。最终洁净提交、远端 CI 与公开资源以实际发布结果为准。
- [3.0.0 正式发布说明](releases/v3.0.0.md) · [发布清单](releases/v3.0.0-checklist.md) · [全部历史版本](releases/README.md) · [GitHub Release](https://github.com/newton5555/LLRPCSharp/releases/tag/v3.0.0)。

## 产品与平台

| 产品 | 当前交付范围 |
|---|---|
| LlrpNet | LLRP 1.0.1 / 1.1 / 2.0 的定义、生成类型、Codec、Registry、异步传输与事务；Impinj/Zebra 扩展协议资产。 |
| LlrpSdk | 版本中立的 Reader API、配置、盘点、标签访问、资源及观测管理；公共 API 已冻结。 |
| Rust Reader Console | Windows x64 自包含包（`llrp.exe` + 私有 .NET Host），中英文交互、Dashboard、资源查看、确认式操作及有界 Wire Diagnostics。SIM 不连接设备。 |
| C# CLI | 独立 Windows x64、Linux x64、macOS Intel/ARM64 发行包；不等同于 Rust TUI 跨平台验收。 |
| Virtual Device | `LlrpDevice.Virtual.Hosting` SDK 门面、通用 Server、确定性 Virtual 实现及独立设备端 CLI 源码；支持标准与 Impinj profile、资源和报告、三版本互操作及故障测试，不模拟真实 RF。 |
| SDK Demo | Console 与 Windows WinForms 源码示例；WinForms 从当前 UI 生成有限盘点，明确确认可替换的停止任务，手动 JSON 仅保存 UI 参数，停止后不自动恢复被替换定义。 |
| MSIX | 主线已有 Windows x64 [打包工具和说明](../packaging/msix/README.md)；属于正式 ZIP 之外的后续打包工作，不据此宣称 Store 已上架。 |

## SDK 当前合同

- **连接与协议：** Auto 优先选择最高支持版本；Force101 不探测，Force11/Force20 严格要求目标版本。连接代际隔离旧事务、资源声明和报告积压。
- **自动重连：** 默认关闭，显式启用后有限次指数退避（默认三次）；不自动恢复盘点、不认领旧资源、不重放命令。显式 Disconnect/Dispose 取消后台重连；成功恢复连接后应检查设备现状。
- **配置：** `QueryConfigurationAsync`、`ValidateConfigurationAsync`、`ApplyConfigurationAsync` 与独立盘点意图、组合 Settings 区分；校验不是设备写入或容量预留。
- **资源：** `DesiredSettings`、`AppliedInventory`、`ResourceObservation`、`RuntimeState` 分离；14150/14151 仅默认 ID，不证明所有权。默认 PreserveForeign；ReplaceAll 为显式破坏性全量删除。只读观察不能重新取得资源归属。
- **盘点：** `StartInventoryAsync(settings)` 部署并启动；`PrepareInventoryAsync(settings)` 后使用 `StartPreparedInventoryAsync()`；`StopInventoryAsync` 保留已确认定义，`ClearInventorySettingsAsync` 清除已确认盘点定义及意图。支持版本明确的 Plan 与专家资源服务。
- **专家接入：** `StartExistingRoSpecAsync` 控制符合条件的已有定义的执行；`AttachInventoryAsync` 只观察已运行资源，释放观察句柄不会停止外部任务。未知效果的 Raw/专家写入可能使已确认声明失效。
- **Tag Access：** 标准 Read、Write、Lock、Kill、BlockErase、序列操作、`ReadTidAsync` 与 `WriteEpcAsync`。EPC 写入先读 PC，必要时调整长度，非原子；调用方确认目标唯一性和结果，不盲目重试。
- **报告：** 活动盘点的会话流、连接流、事件三选一；`RequestTagReportsAsync` 是主动 GET_REPORT。独立有界队列、可观察丢弃计数与事件分发，不保证无损、全局顺序或 UI 线程亲和性。
- **扩展：** `UseImpinj()`、`UseZebra()` 与 Seuic 源码 profile；按身份/协议激活。生成线协议覆盖不等于每项厂商功能均获真机验证；不手改生成代码。

详细说明见 [SDK API 指南](guides/sdk-api-guide.md)、[V3 公共合同](guides/v3-public-api.md)、[SDK 架构](architecture/llrpsdk-architecture.md)。

## 互操作与验收边界

| 范围 | V3.0.0 证据 |
|---|---|
| LLRP 1.0.1 | Impinj R420 固件 6.4.1.240、Zebra FX9600 固件 3.32.37.0；连接、盘点、选定能力/报告及显式重连。R420 Force101 禁用扩展作为标准设备替代验收。 |
| LLRP 1.1 / 2.0 | 虚拟 TCP 端点协商与互操作测试；暂无 V3 真机认证。 |
| Impinj | R420 已记录 EPC、标准及选定厂商 TID/相位/峰值 RSSI 等证据；其他型号不作泛化保证。 |
| Zebra | FX9600 已记录 EPC、attached TID、相位、60秒盘点与 User word0 写入/恢复闭环。该固件运行中的 ROSpec 不执行后添加的 AccessSpec；Tag Access 应从 idle 或停止状态开始。 |
| Seuic | 标准协议 profile/defaults 源码路径；无独立发布 NuGet 或 V3 真机验收声明。 |

正式证据见 [兼容性矩阵](guides/compatibility.md) 和 [真机互操作记录](acceptance/reader-interoperability.md)。具体型号、固件、天线、操作和清理读回以记录为准。

## 正式发布验证基线

以下为 `v3.0.0` 发布时的已记录结果，不是每次 master 更新的即时测试计数：

| 门禁 | 已记录结果 |
|---|---|
| Release & Publish | [run 49739890514](https://github.com/newton5555/LLRPCSharp/actions/runs/49739890514) 全部通过；四个公开 NuGet 与 Release 资产已验证可下载。 |
| 本地候选 | Release build 0 警告/错误；16 个非硬件测试项目 1023/1023。 |
| Windows Rust | 默认及 no-default-features 各 441；15/15 ConPTY/IPC；发布包 LanguagePty 与 PackagePty 通过。 |
| 包消费者 | 四个同版本包的隔离消费者通过虚拟 1.0.1 / 1.1 / 2.0。 |
| 真机 | 最终候选 R420/FX9600 只读 LiveSmoke；正式硬件范围引用候选 `96f179c` 的实机证据。 |

当前主线 CI 结果以 [Actions](https://github.com/newton5555/LLRPCSharp/actions) 对应提交为准。如何重跑见 [测试指南](../tests/README.md)。不以未执行或提前返回的硬件测试计数替代实际验收。

## 已知限制和后续维护

- Rust TUI 尚未发布 Linux/macOS 原生版本；不能用 C# CLI 构建结果替代。
- FX9600 Rust TUI 端到端、长时间诊断、拔线恢复、一般真机写入/锁等不在 V3.0.0 已验证的支持声明内。
- RF Survey、CLIENT_REQUEST_OP 仍按能力门控，不宣称已实现完整业务路径；动态 YAML 运行时加载属于候选规划。
- 设备命令、RF 写入与资源变更不是事务；失败、超时、断开可能留下变化，恢复前检查读回，不能仅凭 ID 认领。
- 后续缺陷以可复现测试和真实设备证据为准，保持公共 API 冻结。详见 [roadmap](roadmap.md)。

## 文档与维护入口

- [官方站点](https://yankai0227.me/LLRPCSharp/) 和英文根入口跳转到 V3；旧 V2 归档于 [v2/](https://yankai0227.me/LLRPCSharp/v2/)，旧深层 URL 保留兼容跳转。GitHub Pages 原生域名为同一站点的历史入口。
- [用户/开发文档索引](README.md) · [Reader Console](guides/reader-console.md) · [C# CLI](guides/csharp-cli.md) · [Virtual Device](guides/virtual-device-cli.md) · [本地产物规范](agents/local-artifact-policy.md)。
- 历史记录：[状态归档](archive/v3-development/status-history.md) · [SDK runtime evidence](archive/v3-development/v3-runtime-evidence.md) · [TUI handoff](archive/v3-development/v3-tui-handoff.md) · [开发期路线图](archive/v3-development/roadmap-v3-development.md)。历史快照不可作为当前 API、测试数量或待办的依据。
