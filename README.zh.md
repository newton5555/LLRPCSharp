# LLRPCSharp

[English](README.md)

![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet)
![LLRP](https://img.shields.io/badge/LLRP-1.0.1%20%7C%201.1%20%7C%202.0-2563eb?style=flat-square)
![License](https://img.shields.io/badge/license-MIT-16a34a?style=flat-square)

[V3 文档站](https://yankai0227.me/LLRPCSharp/) · [文档总索引](docs/README.md) · [v3.0.1 发布说明](docs/releases/v3.0.1.md) · [V2 归档站](https://yankai0227.me/LLRPCSharp/v2/)

**面向现代 .NET 10 的 LLRP RFID SDK、底层协议栈、交互式 CLI 与确定性虚拟读写器。**

LLRPCSharp 用全异步、强类型的现代 .NET 10 架构替代传统 LLRP 工具库：业务应用可通过版本中立的 **LlrpSdk** 控制读写器，底层开发可直接经由 **LlrpNet** 收发原始帧，运维与调试可使用内置终端工具，自动化测试与 CI 可直接对接确定性 TCP 虚拟读写器。

> 此源码及安装示例面向 **V3.0.1**，即 V3 维护补丁。待 [3.0.1 发布](https://github.com/newton5555/LLRPCSharp/releases/tag/v3.0.1) 资源可用后使用；此前 [V3.0.0](docs/releases/v3.0.0.md) 仍为已发布基线。3.0.0 用户请参阅 [补丁升级说明](https://github.com/newton5555/LLRPCSharp/blob/v3.0.1/docs/releases/v3.0.1.md#upgrade-from-300)。V2 → V3 包含破坏性变更，请参阅 [V2 → V3 迁移指南](docs/guides/migrate-v2-to-v3.md)。

## 核心特性

- **版本中立的托管 SDK（`LlrpSdk`）**：同一套 `LlrpReader` API 覆盖 LLRP 1.0.1 / 1.1 / 2.0，提供 `IAsyncEnumerable<TagReport>` 实时标签流、设备能力发现与标准 C1G2 标签读写锁毁（`Read` / `Write` / `Lock` / `Kill` / `BlockErase`）。
- **默认安全，按需下潜**：托管操作默认保留读写器上已有外部资源（`PreserveForeign`），不凭固定 ID 盲目认领所有权；需要底层控制时，可在同一连接上直接调用 `reader.RoSpecs`、`reader.AccessSpecs` 或 `reader.Protocol` 原始报文。
- **按需激活的厂商扩展**：通过 `.UseImpinj()` / `.UseZebra()` 引入强类型厂商能力，仅在设备身份与协商协议匹配时激活，不污染核心 `LlrpSdk`。
- **开箱即用的 CLI 与虚拟读写器**：提供 Windows x64 Rust 交互式控制台（`llrp`）、跨平台 C# CLI（`LlrpCli`）以及可用于无硬件测试与 CI 的确定性虚拟读写器（`LlrpDevice.Virtual.Hosting`）。

## 快速开始

**环境要求**：.NET 10 SDK，以及一台 TCP 可达的 LLRP 读写器（默认端口 `5084`）或本地虚拟读写器。

```powershell
dotnet add package LlrpSdk --version 3.0.1
```

```csharp
using LlrpSdk;

await using LlrpReader reader = LlrpReader
    .CreateBuilder("192.168.1.100")
    .Build();

await reader.ConnectAsync();

InventorySettings settings = new InventorySettingsBuilder()
    .Antennas(1)
    .StartExplicitly()
    .StopAfter(5_000)
    .ReportEveryTag()
    .Build();

await using InventorySession inventory =
    await reader.StartInventoryAsync(settings);

await foreach (TagReport report in inventory.ReadReportsAsync())
{
    Console.WriteLine(
        $"EPC={report.EpcHex} Antenna={report.AntennaId} RSSI={report.PeakRssi}");
    break;
}

await reader.StopInventoryAsync();
await reader.ClearInventorySettingsAsync();
```

### 启用厂商扩展（可选）

安装与核心 `LlrpSdk` 版本完全一致的扩展包：

```powershell
dotnet add package LlrpSdk.Extensions.Impinj --version 3.0.1
```

```csharp
using LlrpSdk;
using LlrpSdk.Extensions.Impinj;

await using LlrpReader reader = LlrpReader
    .CreateBuilder("192.168.1.100")
    .UseImpinj()
    .Build();
```

更多场景（设备全局配置读写、两段式部署/启动、C1G2 标签内存读写、专家协议控制面）请参阅 [SDK 开发指南](docs/guides/sdk-api-guide.md) 与 [V3 公共 API 契约](docs/guides/v3-public-api.md)。

## 组件与工具一览

| 组件 | 获取方式 | 适用场景 |
|---|---|---|
| **`LlrpSdk`** | NuGet (`3.0.1`) | .NET 10 应用程序托管读写器 SDK |
| **`LlrpSdk.Extensions.Impinj`** / **`Zebra`** | NuGet (`3.0.1`) | 可选强类型厂商配置、盘点选项与扩展标签字段 |
| **`LlrpNet.Core`** + **`LlrpNet.Protocol`** | 源码 / SDK 底层依赖 | 异步 TCP 传输、分帧、生成协议类型与 Codec（LTK.NET 现代替代） |
| **`LlrpDevice.Virtual.Hosting`** | NuGet (`3.0.1`) | 在自动化测试或 UI 开发中托管确定性 TCP 虚拟读写器 |
| **[读写器控制台 (`llrp`)](docs/guides/reader-console.md)** | Release ZIP（**Windows x64**） | Rust TUI（内置 .NET Host），支持实时盘点看板与协议抓包诊断 |
| **[C# CLI (`LlrpCli`)](docs/guides/csharp-cli.md)** | Release ZIP（Win / Linux / macOS） | 跨平台脚本化读写器操作与离线协议帧编解码/校验 |
| **[虚拟设备 CLI](docs/guides/virtual-device-cli.md)** | 源码（`LlrpVirtualDevice.Cli`） | 以独立进程在本地启动虚拟 LLRP 读写器端点 |
| **[WinForms Demo](samples/LlrpSdk.Demo.WinForms/README.md)** | 源码（`samples/`） | 桌面 GUI 示例，演示配置读取、有限盘点与安全替换 |

在本地以交互式 Live 模式启动虚拟读写器：

```powershell
dotnet run --project src/LlrpVirtualDevice.Cli/LlrpVirtualDevice.Cli.csproj -- live --config src/LlrpDevice.Virtual/config/virtual-device.example.json
```

## 协议与硬件支持边界

项目严格区分**软件路径已实现**、**虚拟设备测试通过**与**真机固件验收**。下表真机结果均为 3.0.0 历史基线；3.0.1 早期候选仅有有界只读真机证据，R420 持续压测未通过（原因未确定），未新增真机标签写入或锁定验证。详见 [3.0.1 验收范围](docs/releases/v3.0.1.md#qualification-scope)。

| 范围 | 软件支持及 3.0.0 真机基线 |
|---|---|
| **LLRP 1.0.1** | 主线客户端与虚拟设备路径；已完成 **Impinj R420（`6.4.1.240`）** 与 **Zebra FX9600（`3.32.37.0`）** 真机工作流验收。 |
| **LLRP 1.1 / 2.0** | 已有生成协议、SDK Adapter、版本协商、CLI 与虚拟 Server；**仅虚拟互操作验收**（3.0.0 与 3.0.1 均不宣称真机认证）。 |
| **Impinj** | 主线扩展（`UseImpinj()`）。R420 已验证能力/配置、盘点、扩展报告与非破坏性 Tag Access。 |
| **Zebra** | 线协议包与 SDK 扩展（`UseZebra()`）。FX9600 已验证选定配置/相位/attached TID 及 User word0 读写恢复闭环；其余自定义参数仍需逐字节验证。 |
| **Seuic** | 基于标准协议的源码级设备 Profile/默认值（`LlrpSdk.Extensions.Seuic`）；无独立 NuGet 或 V3 真机认证。 |
| **虚拟设备** | 确定性 LLRP 1.0.1/1.1/2.0 协议与资源端点（含标准与 Impinj Profile）；不模拟物理 RF 波形。 |

完整平台、固件差异与已知限制见 [兼容性矩阵](docs/guides/compatibility.md) · [真机互操作记录](docs/acceptance/reader-interoperability.md)。

## 架构概览

![LLRPCSharp 架构](docs/images/architecture.zh.svg)

客户端侧与设备端侧共享 `LlrpNet`，职责清晰隔离：

- **协议与传输层（`LlrpNet.*`）**：异步 TCP 分帧、会话管理以及由 `definitions/` 驱动生成的各版本协议类型与 Codec（切勿手改 `*.g.cs`）。
- **客户端 SDK（`LlrpSdk`、`LlrpSdk.Extensions.*`）**：托管生命周期、状态与所有权分离、多版本协议适配器与厂商扩展管道。
- **命令行工具（`LlrpCli.*`）**：共享命令核心（`LlrpCli.Core`）、跨平台 C# CLI（`LlrpCli`）与 Windows Rust 控制台（`LlrpCli.Tui` + 私有 `LlrpCli.Host`）。
- **虚拟设备（`LlrpDevice.*`、`LlrpVirtualDevice.Cli`）**：版本中立 `ILlrpDevice` 服务端、确定性虚拟引擎与对外托管门面。

完整模块边界与目录树请参阅 [架构总览](docs/architecture/overview.zh.md) 和 [源码结构说明](docs/architecture/source-structure.md)。

## 构建与测试

```powershell
dotnet restore LLRPCSharp.slnx
dotnet build LLRPCSharp.slnx --no-restore
dotnet test LLRPCSharp.slnx --no-build
```

真机硬件验收测试需对接真实读写器独立运行（无可达设备时可能提前返回，详见 [`tests/README.md`](tests/README.md)）：

```powershell
dotnet test tests/LlrpSdk.Hardware.Tests/LlrpSdk.Hardware.Tests.csproj
```

## 文档与许可证

- **在线门户**：[V3 文档站](https://yankai0227.me/LLRPCSharp/) · [V2 归档站](https://yankai0227.me/LLRPCSharp/v2/) · [隐私政策](https://yankai0227.me/LLRPCSharp/privacy.html)
- **开发指南**：[文档总索引](docs/README.md) · [SDK 开发指南](docs/guides/sdk-api-guide.md) · [V3 公共 API 契约](docs/guides/v3-public-api.md) · [完整声明索引](docs/guides/v3-public-api-reference.md) · [V2 → V3 迁移指南](docs/guides/migrate-v2-to-v3.md)
- **项目状态**：[当前状态](docs/status.md) · [维护路线图](docs/roadmap.md) · [协议扩展指南](docs/architecture/protocol-extension-guide.zh.md) · [测试架构与硬件验收](tests/README.md)

基于 [MIT License](LICENSE) 开源。
