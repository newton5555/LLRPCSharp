# LLRPCSharp

[English](README.md)

![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet)
![LLRP](https://img.shields.io/badge/LLRP-1.0.1%20%7C%201.1%20%7C%202.0-2563eb?style=flat-square)
![License](https://img.shields.io/badge/license-MIT-16a34a?style=flat-square)

[V3 文档](docs/README.md) · [V3 文档站](https://yankai0227.me/LLRPCSharp/) · [V3 发布说明](docs/releases/v3.0.0.md) · [V2 文档站](https://yankai0227.me/LLRPCSharp/v2/)

V3 面向 .NET 10，包含不兼容变更。**3.0.0** 是当前 V3 正式版本。

LLRPCSharp 是一套面向现代 .NET 的 LLRP RFID 读写器开发工具。它的主产品是 **LlrpSdk**：一个管理连接生命周期、能力发现、设置、盘存、标签报告和标准 C1G2 Tag Access 的托管 Reader API。

仓库还包含底层协议栈、可选厂商扩展、客户端与设备端命令行工具，以及确定性的 TCP/LLRP 虚拟读写器。这些组件共享同一套协议基础，同时严格分离客户端和设备端职责。

## 应该选择哪个入口

| 你的目标 | 使用 |
|---|---|
| 构建控制真实 LLRP 读写器的应用 | **LlrpSdk** |
| 启用强类型 Impinj 或 Zebra 能力 | **LlrpSdk.Extensions.Impinj** 或 **LlrpSdk.Extensions.Zebra** |
| 发送精确报文、检查帧或直接使用生成协议类型 | **LlrpNet.Core** 和 **LlrpNet.Protocol** |
| 用终端操作读写器、查看盘点结果或诊断报文 | [读写器 CLI（`llrp`，Windows x64）](docs/guides/reader-console.md) |
| 从源码了解 GUI 设置、寻卡流程 | [WinForms Demo](samples/LlrpSdk.Demo.WinForms/README.md) |
| 为测试或 UI 开发托管一个确定性的 Reader 端点 | **LlrpDevice.Virtual.Hosting** |
| 以独立进程运行该虚拟端点 | **LlrpVirtualDevice.Cli** |

## SDK 提供什么

### 托管 Reader API

一个 **LlrpReader** 代表一台读写器连接。它负责协议协商、初始化、底层 Session、Keepalive、未请求消息处理和扩展激活。

普通应用主要使用版本中立模型：

- **ReaderCapabilities** 和 **ReaderIdentity** 表示设备事实；
- **ReaderSettings** 和 **InventorySettings** 表达配置意图；
- **InventorySession** 和 **TagReport** 提供流式标签观测；
- 高层 Read、Write、Lock、Kill 和 Block Erase 请求执行标准 Tag Access；
- 连接、操作、资源、错误、GPI、天线和缓冲区事件。

LLRP 1.0.1、1.1 和 2.0 的差异被收敛在协议适配器之后。普通业务代码不需要接触按版本生成的 Message 或 Parameter 类型。

### 两个控制面

LLRPCSharp 提供两个资源所有权模型：

1. **托管控制面**——使用 SDK 领域模型完成设置、托管盘存、报告和 Tag Access；SDK 使用默认
   ROSpec 14150、AttachedData AccessSpec 14151 及临时 Tag Access 资源。编号相同不代表当前连接拥有这些资源；当前会话必须具有已确认的归属声明。
2. **专家协议控制面**——通过与 **reader.Protocol** 平级的 **reader.RoSpecs** 和 **reader.AccessSpecs**
   直接操作协议资源；这些便利 API 不代替调用方负责生命周期。

两个控制面共用同一操作锁。读写器 Ready 后即可执行专家写入；专家写入会结束当前托管 session、将
ObservedState 标为 stale，但保留 DesiredSettings。`ObserveResourcesAsync()` 用于刷新设备快照供检查，不会恢复已失效的归属声明。托管 API 无需预先执行观察调用，但只能在已确认的归属范围内协调资源。默认 `PreserveForeign` 保留外部资源，只有显式选择 `ReplaceAll` 才会执行
破坏性全量删除。能力模型暴露可空资源上限，便于在专家写入或托管部署前进行容量规划。

## 快速开始

要求：

- .NET 10 SDK；
- 一台 TCP 可达的 LLRP 读写器，默认端口通常为 5084。

安装核心包：

~~~powershell
dotnet add package LlrpSdk --version 3.0.0
~~~

连接、启动盘存、读取一条报告并停止：

~~~csharp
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
await reader.ClearInventorySettingsAsync(); // Only the deployment this session owns.
~~~

如果需要根据设备能力生成默认值，并采用“部署后再启动”的两段式流程：

~~~csharp
ReaderSettingsDefaults defaults = await reader.GetDefaultSettingsAsync();
InventorySettings inventorySettings = defaults.Settings.Inventory
    ?? throw new InvalidOperationException("The reader has no default inventory profile.");
await reader.PrepareInventoryAsync(inventorySettings); // 只部署盘点，不启动

await using InventorySession inventory = await reader.StartPreparedInventoryAsync();
~~~

只读当前设备配置用 **QueryConfigurationAsync**；要同时查询配置和盘点用 **QuerySettingsAsync**。两者都不是 SDK 生成的默认 Profile。

### Impinj 扩展

~~~powershell
dotnet add package LlrpSdk.Extensions.Impinj --version 3.0.0
~~~

~~~csharp
using LlrpSdk;
using LlrpSdk.Extensions.Impinj;

await using LlrpReader reader = LlrpReader
    .CreateBuilder("192.168.1.100")
    .UseImpinj()
    .Build();
~~~

扩展会在连接前注册 Impinj Codec，仅在设备身份匹配时激活，并贡献强类型设置、盘存选项和报告字段，不会把厂商类型加入核心 SDK。

## 协议与设备支持

项目明确区分软件能力和硬件验收。生成类型与虚拟设备测试通过只能证明软件路径存在，不能证明所有 Reader 型号和固件均可互操作。

| 范围 | 当前状态 |
|---|---|
| **LLRP 1.0.1** | 主线客户端与虚拟设备路径；维护中的基线设备已完成真实 Reader 工作流验收。 |
| **LLRP 1.1** | 已有生成协议、SDK Adapter、协商、CLI、虚拟 Server 和自动互操作基线；仅虚拟互操作验收；V3.0.0 不宣称真机认证。 |
| **LLRP 2.0** | 已有生成协议和 Codec、SDK Adapter、Auto/Force20 协商、CLI、虚拟 Server 与自动往返覆盖；尚未完成真实 Reader 互操作验收。 |
| **Impinj** | 主线扩展路径。R420 基线覆盖连接、能力/设置、盘存、扩展报告和非破坏性 Tag Access。 |
| **Zebra** | 已有线协议包和 SDK 扩展基线。部分 FX9600 能力/配置与报告映射有真机证据，其余自定义参数仍需逐字节验证。 |
| **Seuic** | 基于标准协议路径提供设备 Profile/默认值扩展；没有独立自定义线协议包。 |
| **虚拟设备** | 确定性的 LLRP 1.0.1/1.1/2.0 端点，包含资源生命周期、报告、标准 Tag Access、故障钩子以及标准/Impinj Profile。它不模拟真实 RF 物理波形。 |

发布平台、已验证的固件和未验证场景见[兼容性与真机验收](docs/guides/compatibility.md)。

## 架构

![LLRPCSharp 架构](docs/images/architecture.zh.svg)

仓库分为两个产品侧：

~~~text
客户端应用
  -> LlrpSdk + LlrpSdk.Extensions.*
  -> LlrpNet.Core + LlrpNet.Protocol
  -> 真实或虚拟 LLRP 端点

设备端工具
  -> LlrpDevice.Virtual.Hosting
  -> LlrpDevice.Server + LlrpDevice.Virtual
  -> TCP/LLRP 客户端
~~~

关键边界：

- **LlrpNet.Core** 负责 TCP 传输、分帧、事务、超时/取消和帧观察。
- **LlrpNet.Protocol** 负责按版本生成的 Message、Parameter、Enum、Codec、Registry 和 Raw/Unknown 线协议值。
- **LlrpSdk** 负责面向应用的 Reader 生命周期和版本中立工作流。
- **LlrpSdk.Extensions.\*** 通过协议模块与 Reader Extension 增加厂商行为。
- **LlrpDevice.Server** 负责设备端 LLRP Session 和资源行为。
- **LlrpDevice.Virtual** 在版本中立设备合同后实现确定性设备行为。

生成协议文件是提交到仓库的构建资产，但其事实源位于 **definitions/**，并由 Importer 与 Generator 生成。不要手工修改生成的 **.g.cs** 文件。

## 命令行工具

V3 的读写器 CLI 是 Rust 实现的 [`llrp` Reader Console](docs/guides/reader-console.md)。该包支持 Windows x64，已内置 .NET Host。

独立的 [C# 命令行客户端](docs/guides/csharp-cli.md)（`LlrpCli`）提供 Windows x64、Linux x64、macOS x64 与 macOS ARM64 自包含压缩包；Rust TUI 仍仅发布 Windows x64。参见[下载中心](https://yankai0227.me/LLRPCSharp/v3/#downloads)及[V2 到 V3 迁移指南](docs/guides/migrate-v2-to-v3.md)。

以交互 Live 模式运行虚拟 Reader：

~~~powershell
dotnet run --project src/LlrpVirtualDevice.Cli/LlrpVirtualDevice.Cli.csproj -- live --config src/LlrpDevice.Virtual/config/virtual-device.example.json
~~~

虚拟设备 CLI 负责托管 Reader 端点，不会自己生成客户端请求。应使用 Reader Console、LlrpSdk 或其他 LLRP 客户端连接并驱动它。

## 仓库结构

~~~text
src/
  LlrpNet/                         传输、协议模型、生成器和 Codec
  LlrpSdk/                         托管客户端 SDK
  LlrpSdk.Extensions.Abstractions/ 扩展合同
  LlrpSdk.Extensions.Impinj/       Impinj SDK 扩展
  LlrpSdk.Extensions.Zebra/        Zebra SDK 扩展
  LlrpSdk.Extensions.Seuic/        Seuic Profile/默认值扩展
  LlrpCli.Tui/                     Rust 读写器 CLI
  LlrpCli.Host/                    读写器 CLI 的内部 .NET Host

  LlrpDevice.Abstractions/         版本中立设备合同
  LlrpDevice.Server/               通用设备端 LLRP Server
  LlrpDevice.Virtual/              确定性设备实现
  LlrpDevice.Virtual.Hosting/      对外虚拟设备门面
  LlrpDevice.Virtual.Impinj/       Impinj 虚拟设备 Profile
  LlrpVirtualDevice.Cli/           独立虚拟设备 CLI

definitions/                       协议定义与生成输入
docs/                              状态、架构、指南与验收记录
tests/                             单元、架构、互操作、虚拟设备和硬件测试
tools/                             实机 Smoke 与协议探针
~~~

## 构建与测试

~~~powershell
dotnet restore LLRPCSharp.slnx
dotnet build LLRPCSharp.slnx --no-restore
dotnet test LLRPCSharp.slnx --no-build
~~~

真实 Reader 验收独立于自动化测试：

~~~powershell
dotnet test tests/LlrpSdk.Hardware.Tests/LlrpSdk.Hardware.Tests.csproj
~~~

没有可达的已配置 Reader 时，硬件测试可能提前返回而不报告正式 skip。发布验收记录必须确认目标测试确实执行，并写入互操作文档。

## 文档

[官方站点](https://yankai0227.me/LLRPCSharp/) 是当前统一入口；[V2 归档站点](https://yankai0227.me/LLRPCSharp/v2/) 描述历史 API。Reader Console 的隐私说明见[隐私政策](https://yankai0227.me/LLRPCSharp/privacy.html)。

- [文档导航](docs/README.md)
- [SDK API 指南](docs/guides/sdk-api-guide.md)
- [V3 公共 API 指南](docs/guides/v3-public-api.md)及[完整声明索引](docs/guides/v3-public-api-reference.md)

- [Virtual Device SDK 与 CLI](docs/guides/virtual-device-cli.md)
- [架构总览](docs/architecture/overview.zh.md)
- [协议扩展指南](docs/architecture/protocol-extension-guide.zh.md)
- [当前状态](docs/status.md)
- [路线图](docs/roadmap.md)
- [测试架构与硬件验收](tests/README.md)

## 许可证

[MIT](LICENSE)
