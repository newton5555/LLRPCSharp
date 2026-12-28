# LLRPCSharp V3 测试与验收指南

> V3.0.0 已发布基线；当前维护候选为 3.0.1。测试名称与断言以当前源码为准；版本化结果见 [3.0.1 记录](../docs/releases/v3.0.1.md)、[3.0.0 发布清单](../docs/releases/v3.0.0-checklist.md) 和 [互操作记录](../docs/acceptance/reader-interoperability.md)。[历史测试说明](README.v2-development-history.md) 仅保留研发过程，不作为 V3 API 合同。

## 测试分层

| 项目 | 主要职责 |
|---|---|
| LlrpNet.ProtocolModel.Tests | 定义模型、导入及校验 |
| LlrpNet.ProtocolGenerator.Tests | 生成器输出与定义一致性 |
| LlrpNet.Core.Tests | 帧、事务、连接代际、取消与传输 |
| LlrpNet.Protocol.Tests | 1.0.1 / 1.1 / 2.0 编解码与注册 |
| LlrpNet.Protocol.Impinj.Tests | Impinj 线协议扩展 |
| LlrpNet.Protocol.Zebra.Tests | Zebra 线协议扩展 |
| LlrpSdk.Tests | 公共 SDK 生命周期、配置、盘点、报告、资源归属、Tag Access |
| LlrpSdk.Extensions.Impinj.Tests | Impinj SDK 激活与映射 |
| LlrpSdk.Extensions.Zebra.Tests | Zebra SDK 激活与映射 |
| LlrpCli.Tests | C# CLI 和共享命令业务、Host 相关回归 |
| Interop.Tests | TCP 虚拟端点、三个协议版本、SDK/Demo/CLI 互操作与故障 |
| LlrpDevice.Abstractions.Tests | 设备合同和依赖边界 |
| LlrpDevice.Server.Tests | 通用设备端、客户端槽、连接释放与竞争 |
| LlrpDevice.Virtual.Tests | 确定性设备行为、RF 可观察数据、Tag Access |
| LlrpDevice.Virtual.Hosting.Tests | 单台虚拟设备门面及生命周期 |
| LlrpVirtualDevice.Cli.Tests | 虚拟设备 CLI、配置和前台进程 |
| LlrpSdk.Hardware.Tests | 独立配置的实际读写器验收，不属于普通 CI |

Rust 前端测试位于 `src/LlrpCli.Tui`。普通 .NET CI 执行前16项非硬件项目及 macOS C# CLI 任务；Windows Rust TUI 的发布验收有单独的原生打包和 PTY 门禁。

## 运行 .NET 非硬件测试

在仓库根目录使用 `.NET 10`。下例按照 [CI 工作流](../.github/workflows/ci.yml) 的非硬件范围执行（PowerShell 7，支持 Windows/Linux/macOS）：

```powershell
dotnet restore LLRPCSharp.slnx -p:EnableWindowsTargeting=true
dotnet build LLRPCSharp.slnx -c Release --no-restore -p:EnableWindowsTargeting=true
Get-ChildItem tests -Recurse -Filter *.Tests.csproj |
  Where-Object { $_.BaseName -ne 'LlrpSdk.Hardware.Tests' } |
  ForEach-Object {
    dotnet test $_.FullName -c Release --no-build -p:EnableWindowsTargeting=true
    if ($LASTEXITCODE -ne 0) { throw "Test failed: $($_.FullName)" }
  }
```

单模块可直接执行：

```powershell
dotnet test tests/LlrpSdk.Tests/LlrpSdk.Tests.csproj -c Release
dotnet test tests/Interop.Tests/Interop.Tests.csproj -c Release
dotnet test tests/LlrpDevice.Server.Tests/LlrpDevice.Server.Tests.csproj -c Release
```

### 重点回归契约

- 健康连接的重复 Connect 为幂等；故障后的新连接代际不能继承旧事务和报告。
- Force11 / Force20 严格按目标版本协商；Auto 选择支持的最高版本；Force101 不发送高版本探测。
- 自动重连默认关闭；启用后有限尝试，手动断开、释放会取消它；不恢复盘点或重放命令。
- 未准备的盘点不能通过 `StartPreparedInventoryAsync()` 静默启动；部署与执行有独立入口。
- 默认 PreserveForeign 保护未确认的外部资源；只有显式 ReplaceAll 才删除所有标准资源。观察与执行接入必须独立验证。
- 发送、超时、丢响应、取消及失败清理均应检查资源读回和新旧代际隔离。
- 设备端单客户端槽必须保留至共享清理完成，不能驱逐健康客户端；替换与停止应等待正常清理。
- 测试多个标签时不得假定未经合同保证的报告顺序。设备断开后的回调及有界队列应按实际交付合同测试。

优先使用可控 gate、脚本化传输及 TCP 虚拟端点构造确定性并发测试。测试名称、参数和断言从源码读取，不维护可能失真的逐用例抄录。

## Windows Rust TUI 验收

V3.0.x Rust TUI 发布范围为 Windows x64，Linux/macOS 的 C# CLI 通过不代表 Rust TUI 通过。安装 Windows MSVC Rust 目标、.NET 10、Python 3.12 和相应 C++ 工具链；以下与 [Release 工作流](../.github/workflows/release.yml) 一致：

```powershell
python -m pip install pywinpty==3.0.3
rustup target add x86_64-pc-windows-msvc
$env:TERM = 'xterm-256color'
$package = Join-Path $PWD 'artifacts/win-x64-tui-check'
./tools/Publish-InlineTui.ps1 -UseEnvironmentRust -OutputDirectory $package
cargo test --locked --manifest-path src/LlrpCli.Tui/Cargo.toml
cargo test --locked --manifest-path src/LlrpCli.Tui/Cargo.toml --no-default-features
python -X utf8 tools/Test-InlineTuiLanguagePty.py --package $package
python -X utf8 tools/Test-InlineTuiPackagePty.py $package
```

输出目录应为新的目录。发布验收检查解压后的 Host 启动、没有 dotnet PATH 时的运行、模拟模式和退出清理；完整本地交互脚本还覆盖输入、语言、Dashboard、模态、诊断、主题、取消和 IPC。以实际执行结果为准，不把未运行脚本记为通过。

## 独立 NuGet 消费者

打包四个完全同版本的公开 NuGet 后运行 `tools/Test-NuGetConsumer.ps1`，见 [工具说明](../tools/README.md)。隔离消费者需要覆盖虚拟 1.0.1、1.1、2.0，不引用仓库内部实现来替代包验收。

## 实机验收

真机测试只在专用测试设备、明确选定的天线及标签上运行。先保存当前配置并核对 ROSpec/AccessSpec；即使默认 PreserveForeign，也不能保证多个控制者同时改变设备时没有冲突。不要在共享生产设备上运行破坏性接管、写入、锁、灭活或电气输出测试。

在 `tests/LlrpSdk.Hardware.Tests/appsettings.local.json` 配置实际目标（示例地址不能直接运行）：

```json
{
  "HardwareTest": {
    "Enabled": true,
    "TargetReader": {
      "Ip": "192.0.2.10",
      "Port": 5084,
      "Vendor": "Impinj",
      "Antennas": [1],
      "SupportsImpinjExtensions": true
    }
  }
}
```

```powershell
dotnet test tests/LlrpSdk.Hardware.Tests/LlrpSdk.Hardware.Tests.csproj -c Release
```

实机只读访问分别读取 User 和 TID 第一个字。可在 `TargetReader.ReadTagEpc` 指定已知支持这两个存储区的测试标签，或设置 `LLRP_HW_TEST_HardwareTest__TargetReader__ReadTagEpc`。测试必须在现场盘点到该 EPC。未设置时按采样频次选择，标签能力和信号可能影响结果。重连测试临时启用报告保留，重新附加本轮 ROSpec，最后尝试恢复原配置并读回保留标志。失联时必须另外确认实际状态。

配置缺失、禁用或设备不可达时，某些测试会提前返回而不是报告正式 skip。通过数量不代表全部硬件操作已执行。必须记录实际执行的测试、设备身份/固件、协议版本、天线、报告结果、失败细节及清理读回。真实写入需独立授权并记录目标和恢复结果。

V3.0.0 发布范围：R420、FX9600 的已记录 1.0.1 实机证据；1.1 / 2.0 仅虚拟互操作，不宣称真机认证。长时间诊断、拔线恢复、一般写入/锁及 FX9600 Rust TUI 端到端仍在独立验收范围之外。详见 [兼容性矩阵](../docs/guides/compatibility.md)。

## 发布证据

正式版本须以同一候选提交为基线，记录非硬件、原生 CLI/TUI、隔离消费者及真实设备证据。源码、版本、tag 和产物校验规则见 [AGENTS.md](../AGENTS.md)，发布结果见 [3.0.1 记录](../docs/releases/v3.0.1.md) 与历史 [v3.0.0 checklist](../docs/releases/v3.0.0-checklist.md)。
