# Reader SDK Programmer’s Guide (`LlrpSdk`)
For the V3 SDK, see [V3 public API](v3-public-api.md) and [declaration index](v3-public-api-reference.md).


Use the [README installation and bounded inventory example](../../README.md#quick-start). Check [compatibility](compatibility.md) before targeting a new reader.

### V3 resource API consolidation

- ObserveResourcesAsync replaces SynchronizeStateAsync. It returns the observed resource graph while reconciling local runtime and definition authority. It does not claim foreign resources or overwrite desired intent.
- DeleteAllResourcesAsync(ResourceTakeoverPolicy.ReplaceAll) replaces PrepareInventoryTakeoverAsync. Stop and clear a scoped Plan or explicitly release it first. The operation sends destructive standard resource deletion commands without a preliminary GET; partial failure invalidates the local claim, retains desired Settings, and marks observation stale.
- ClearInventorySettingsAsync replaces ClearManagedSettingsAsync; it removes the confirmed Settings graph and clears its retained inventory intent, not device configuration.
- IsManagedStateSynchronized is removed. Inspect AppliedInventory, ResourceObservation.State and Snapshot.HasManagedAccessStateMismatch independently; a stale observation cannot be treated as a current mismatch result.
- InventorySession.IsCompleted is public. Completion describes the local handle, not proof of device resource removal; buffered reports can remain.

### V3 state access

Use the four distinct state contracts rather than treating device readback as editable intent:

| Property | Meaning |
|---|---|
| DesiredSettings | Retained requested intent, not proof of deployment |
| AppliedInventory | Confirmed local deployment claim, including SourceSettings for SDK-compiled intent |
| ResourceObservation | Last resource snapshot with its freshness; HasForeignResources is nullable |
| RuntimeState | Coherent local operation and resource mode |

CurrentInventorySettings is removed: use reader.AppliedInventory?.SourceSettings. A lost claim no longer leaves a separate stale source-settings projection. Caller-authored Plans and attached ROSpec sessions have no high-level source intent. Read-only observations are independent of the stored intent, and each record is a separate publication rather than one atomic device-state snapshot.


### V3 independent configuration API

Available in the released V3 SDK; not part of the V2 API. Use the independent configuration APIs when you do not intend to deploy or inspect inventory:

```csharp
ReaderConfigurationSnapshot readback = await reader.QueryConfigurationAsync();
ReaderConfiguration configuration = readback.Configuration;
await reader.ApplyConfigurationAsync(configuration with
{
    Keepalive = new KeepaliveConfiguration
    {
        TriggerType = KeepaliveTriggerType.Periodic,
        IntervalMs = 5000,
    },
});
```

This is a full high-level configuration write, not a sparse patch. Standard peripheral observations are separate: readback.Status.Antennas and readback.Status.Gpis. QuerySettingsAsync also returns Status. Apply only Configuration, never Status. Antenna properties without an RF configuration do not create writable antenna entries. Vendor observations are available in readback.Status.Extensions. ImpinjReaderFacts is no longer a writable configuration extension; remove impinj.facts from older settings exports before importing. Use SetGpoAsync for a targeted single-port write. QuerySettingsAsync/ApplySettingsAsync remain the combined workflow; ObserveResourcesAsync reads the resource graph. Device configuration can affect RF/reporting behavior, and a reader may reject a write during inventory. No ROSpec/AccessSpec redeployment or implicit ownership transfer is performed by these independent APIs.


`LlrpSdk` 是参考 **Impinj Octane SDK** 理念重新实现的托管高层 API。通过 `LlrpReader`，应用程序可直接管理连接、配置天线/功率、启动盘点以及执行标签内存操作，无需手动组装底层的 `ROSpec` 或 `AccessSpec` 消息。

如需使用底层的编解码和原始消息（**LTK.NET** 的现代化替代），请直接查阅 `LlrpNet` 协议层架构说明。

当前真机证据见[兼容性与验收说明](compatibility.md)：R420 和 FX9600 已验证相应的 LLRP 1.0.1 只读流程；LLRP 1.1 和 2.0 的虚拟设备结果不代表真机验收。设备端虚拟读写器不在 `LlrpSdk` 内部实现，见 [Virtual Device SDK and CLI 指南](virtual-device-cli.md)。

---

## 1. 基础建立与盘点

```csharp
using LlrpSdk;

// 1. 创建并连接读写器
await using var reader = LlrpReader.CreateBuilder("192.168.1.100").Build();
await reader.ConnectAsync();

// 2. 查询设备推荐默认配置，打印配置信息并下发到读写器
//    该 API 仅在已连接且能力已初始化的 Reader 上生成设备相关基线；它不是
//    GET_READER_CONFIG 的当前事实快照。需要读取事实时使用 QuerySettingsAsync()。
ReaderSettingsDefaults defaults = await reader.GetDefaultSettingsAsync();
Console.WriteLine($"已加载设备默认配置 Profile: {defaults.ProfileId}");
Console.WriteLine($"默认盘点天线列表: {string.Join(", ", defaults.Settings.Inventory?.AntennaIds ?? Array.Empty<ushort>())}");

await reader.ApplySettingsAsync(defaults.Settings);

// 3. 启动盘点并消费标签数据
await using var session = await reader.StartPreparedInventoryAsync();
await foreach (TagReport tag in session.ReadReportsAsync())
{
    Console.WriteLine($"[天线 {tag.AntennaId}] EPC: {tag.EpcHex} | RSSI: {tag.PeakRssi} dBm");
}
```

---

## 2. 设备能力与参数索引 (`Capabilities`)

在 LLRP 协议中，RF 模式 (`ModeIndex`)、发射功率 (`TransmitPowerIndex`) 等均为数字索引 (Index)。**索引对应的实际速率、调制模式或以 dBm 为单位的功率映射表均存储在 `reader.Capabilities` 中**。

连接建立后，可通过 `reader.Capabilities` 查询设备硬件事实：

```csharp
ReaderCapabilities caps = reader.Capabilities!;

// 查看硬件支持的天线数量
Console.WriteLine($"读写器天线数量: {caps.MaxNumberOfAntennas}");

// 查看支持的 RF 模式表 (ModeIndex -> 速率与调制模式)
foreach (var mode in caps.RfModes)
{
    Console.WriteLine($"RF Mode Index {mode.ModeIdentifier}: {mode.ForwardLinkModulation}");
}

// 查看发射功率表 (TransmitPowerIndex -> 实际 dBm 功率)
foreach (var pwr in caps.TxPowers)
{
    Console.WriteLine($"Power Index {pwr.Index}: {pwr.TransmitPowerDbm:F2} dBm");
}
```

---

## 3. 配置与参数管理 (`ReaderSettings`)

`ReaderSettings` 提供了强类型配置管理，支持配置天线列表、RF 模式索引、Gen2 Session 与标签上报策略。

```csharp
using LlrpSdk;

ReaderSettings defaultSettings = (await reader.GetDefaultSettingsAsync()).Settings;

ReaderSettings customSettings = defaultSettings.Edit(builder => builder
    .Inventory(inv => inv
        .Antennas(1, 2, 3, 4)       // 启用天线 1~4
        .Mode(modeIndex: 1000)      // 设置指定的 RF 模式索引 (根据 caps.RfModes 查询)
        .Session(2)                 // Gen2 Session = 2
        .Population(128)            // 预计标签数量
        .ReportEveryTag()));        // 实时上报每一条标签

// 校验并应用到读写器
await reader.ApplySettingsAsync(customSettings);
```

---

## 4. 标签实时盘点 (Inventory Stream)

通过 `StartPreparedInventoryAsync()` 获取独立的 `InventorySession`，该会话支持通过 `await foreach` 异步迭代器实时消费 `TagReport`：

```csharp
await using InventorySession session = await reader.StartPreparedInventoryAsync();

await foreach (TagReport tag in session.ReadReportsAsync())
{
    Console.WriteLine($"EPC Hex: {tag.EpcHex}");
    Console.WriteLine($"天线: {tag.AntennaId}, 频点: {tag.ChannelIndex}, RSSI: {tag.PeakRssi} dBm");
}
```

全局事件监听：

`TagsReported` 与 `session.ReadReportsAsync()` 是互斥的报告出口。一次盘点中，首次
开始消费的出口取得所有权；随后尝试使用另一出口会抛出
`InvalidOperationException`。需要连接级异步观察时可使用
`reader.ReadTagReportsAsync()`，它同样不能与 Session 流或 `TagsReported` 混用。

LLRP 允许设备在报告选择器中关闭 `ROSpecID` 字段。SDK 托管独占盘点时会在报告缺少
`ROSpecID` 的情况下，结合当前托管资源和 `AccessSpecID` 继续将标签报告路由到 Session；
若报告带有其他 ROSpec ID，仍会被隔离。

```csharp
reader.TagsReported += (_, args) =>
{
    Console.WriteLine($"收到标签: {args.Report.EpcHex}");
};
```

### 4.1 盘点配置的恢复模式（应用层）

`InventorySettings` 是应用持有的盘点意图（类似 Impinj 模型中由应用持久化的部分），SDK 不隐式恢复。
恢复策略由应用层实现，下面按配置来源和恢复场景区分：

**① 从 SDK default 基线恢复**（无本地文件时的推荐起点）：

```csharp
ReaderSettingsDefaults defaults = await reader.GetDefaultSettingsAsync();
InventorySettings settings = defaults.Settings.Inventory
    ?? throw new InvalidOperationException("The reader has no default inventory profile.");
await using var session = await reader.StartInventoryAsync(settings);
```

**② 从本地持久化文件恢复**：

```csharp
// 保存：InventorySettingsSerializer.SaveToFile("inventory.json", session.Settings);
InventorySettings saved = InventorySettingsSerializer.LoadFromFile("inventory.json");
await using var session = await reader.StartInventoryAsync(saved);
```

**③ 从设备当前快照恢复**（设备上恰好存在 SDK 托管盘点时）：

```csharp
ReaderSettingsSnapshot snapshot = await reader.QuerySettingsAsync();
if (snapshot.Settings.Inventory is { } inventory)
{
    await using var session = await reader.StartInventoryAsync(inventory);
}
```

两段式流程保持不变（先部署、后启动）：

```csharp
await reader.ApplySettingsAsync(settings);          // 部署（含 Inventory 意图），不启动
await using var session = await reader.StartPreparedInventoryAsync();  // 启动已部署资源
```

**④ 设备断电重启后的恢复**：

设备上的 ROSpec/AccessSpec 是易失资源（LLRP 不强制设备持久化，Impinj 实测断电重启后不保留）。如果仍使用同一个
`LlrpReader` 实例，SDK 会保留 `DesiredSettings`，但重连后不会自动认领残留资源。V3 的`StartPreparedInventoryAsync()`
仅启动已经确认的部署；需要重建时，显式调用 `RedeployInventoryAsync(ResourceTakeoverPolicy.PreserveForeign)`。
若需要删除全部标准资源，必须显式选择 `ReplaceAll`。若是新建 SDK 实例或 DesiredSettings 已被清除，则从本地配置重新部署：

```csharp
// 设备重启后：从本地文件重新部署并启动
InventorySettings saved = InventorySettingsSerializer.LoadFromFile("inventory.json");
await using var session = await reader.StartInventoryAsync(saved);
```

> 注意：带 Inventory 意图的部署默认使用 `ResourceTakeoverPolicy.PreserveForeign`，只替换具有已确认管理权的资源，保留其他应用资源。固定 ID 本身不代表管理权。`StartPreparedInventoryAsync()` 不重建资源；原有 `StartInventoryAsync(ResourceTakeoverPolicy)` 重载在 V3 中已删除。需要从保留意图重建时使用 `RedeployInventoryAsync(policy)`。

**⑤ 非托管操作后的观测与恢复**：如果应用通过 `reader.Protocol`、`reader.RoSpecs` 或
`reader.AccessSpecs` 使用了修改类资源接口，SDK 会把设备观测标为 Stale/Unknown，但保留 DesiredState。
标准只读 `GET_*` Raw 报文不使观测失效。此时可以：

专家接口允许直接操作 `LlrpReader.ManagedInventoryRoSpecId`（14150）和
`ManagedInventoryAttachedDataAccessSpecId`（14151）；它们不是专家控制面的禁用 ID，但写入会立即结束当前
托管 session 并使观测失效。只有显式重新部署才会根据保留的 DesiredSettings 重建资源；查询不会重新获得管理权。

- 需要查看设备现状：调用 `ObserveResourcesAsync()`，它只刷新 ROSpec/AccessSpec 快照和
  资源运行状态，不清空 DesiredSettings，也不会把 foreign/专家资源静默变成 SDK 所有；
- 需要继续托管盘点：直接调用 `StartInventoryAsync(desiredInventory)` 或带 `Inventory` 的 `ApplySettingsAsync(desiredSettings)`，不需要先同步，默认保留 foreign 资源；
- 需要验证专家/Raw 创建的 ROSpec：调用 `StartExistingRoSpecAsync(roSpecId)`，会检查、Enable、Start 指定 ID，并返回正常 `InventorySession`，停止时保留该 ROSpec。

只有显式传入 `ResourceTakeoverPolicy.ReplaceAll` 的 `StartInventoryAsync` / `ApplySettingsAsync`，或调用
`DeleteAllResourcesAsync(ReplaceAll)` / 资源服务的 `DeleteAllAsync(ReplaceAll)`，才会使用 LLRP ID=0 删除全部标准
ROSpec/AccessSpec。仅修改 Reader 全局配置而不提供 `Inventory` 不会删除资源，也不要求先同步。

如果设备上已有正在运行的盘点，而应用必须在查询或重新部署前先静音并全量接管，可以显式调用：

```csharp
await reader.DeleteAllResourcesAsync(ResourceTakeoverPolicy.ReplaceAll);
ReaderSettingsSnapshot snapshot = await reader.QuerySettingsAsync();
```

该入口只接受 `ReplaceAll`，会删除设备上的全部标准 ROSpec/AccessSpec；它不是默认流程，
也不会保留 foreign 资源。普通应用仍应使用默认的 `PreserveForeign` 托管入口。

高层请求默认等待 30 秒；发生超时时，`TimeoutException` 会带上请求消息 ID、请求类型和
期望响应类型，便于区分设备慢响应与响应丢失。

### 4.2 入口选择：一段式 vs 两段式

公开盘点入口只有两个重载，按场景选择：

| 场景 | 入口 | 说明 |
|---|---|---|
| **快速/临时盘点** | `StartInventoryAsync(InventorySettings)` | 部署并启动 SDK ROSpec；默认只替换 SDK 自有资源并保留 foreign ROSpec/AccessSpec |
| **显式全量接管** | `StartInventoryAsync(settings, ReplaceAll)` 或 `ApplySettingsAsync(settings, ReplaceAll)` | 明确确认后删除全部标准资源，再部署 SDK 资源；适合设备资源确实由当前应用独占的场景 |
| **接管正在运行的盘点** | `DeleteAllResourcesAsync(ReplaceAll)` → 查询/部署 | 先静音并清理全部标准资源，再查询或部署；仅适合当前应用明确独占设备的场景 |
| **受控部署 + 显式启动** | `ApplySettingsAsync(ReaderSettings)` → `StartPreparedInventoryAsync()` | 写入 Reader 配置并部署 SDK 资源（默认 PreserveForeign，保持停止），随后显式启动 |
| **恢复（断电重启/新会话）** | 见 4.1 三种来源 + 显式传入 | 设备重启后 ROSpec 丢失，`StartPreparedInventoryAsync()` 会报错，需应用从本地/default 重新部署 |

两段式对应 Octane 官方用法：`Connect` → `QueryDefaultSettings` → `ApplySettings(settings)`（部署，保持停止）→ `Start()`（显式启动）→ `Stop()`。`Stop` 默认只停用 SDK 会话/ROSpec，不删除 foreign 资源。专家资源 API 在连接 Ready 后直接可用，不需要额外的模式切换。

---

## 5. 标签内存读写与锁定 (Tag Memory Access)

提供高层 EPC C1G2 标签内存操作 API，自动管理底层 AccessSpec 声明与资源清理。

### 5.1 读取标签内存 (User / TID)

```csharp
// 先构造标签选择条件:按 EPC 全匹配(96 位,12 字节)
TagSelection selection = TagSelection.ByEpc("E28011910000000000000001");

TagAccessResult result = await reader.ReadTagMemoryAsync(new ReadTagRequest
{
    Selection = selection,
    MemoryBank = TagMemoryBank.Tid,
    WordPointer = 0,
    WordCount = 4,
}, timeout: TimeSpan.FromSeconds(10));

Console.WriteLine(
    $"Success: {result.Operation.Success}, " +
    $"Words: [{string.Join(", ", result.Operation.ReadData.Select(word => word.ToString("X4")))}], " +
    $"Error: {result.Operation.Error}");
```

### 5.2 写入标签内存

```csharp
TagAccessResult result = await reader.WriteTagMemoryAsync(new WriteTagRequest
{
    Selection = selection,          // 同上:按 EPC 选择标签
    MemoryBank = TagMemoryBank.User,
    WordPointer = 0,
    WriteData = [0xA1B2, 0xC3D4],   // 16 位字列表
}, timeout: TimeSpan.FromSeconds(10));

Console.WriteLine($"Success: {result.Operation.Success}, WordsWritten: {result.Operation.WordsWritten}");
```

### 5.3 标签锁定与销毁(均为不可逆/危险操作,请谨慎)

```csharp
// 将 User 内存设为 SecuredWrite；这不是永久禁止写入（AlwaysNotWritable）。
TagAccessResult lockResult = await reader.LockTagMemoryAsync(new LockTagRequest
{
    Selection = selection,
    UserMemoryLockMode = TagLockMode.SecuredWrite,
}, timeout: TimeSpan.FromSeconds(10));

// Kill 标签(永久销毁,不可逆;生产环境默认禁止)
TagAccessResult killResult = await reader.KillTagAsync(new KillTagRequest
{
    Selection = selection,
    KillPassword = "12345678",
}, timeout: TimeSpan.FromSeconds(10));
```

---

## 6. 厂商扩展使用 (以 Impinj 为例)

`.UseImpinj()` 注册 Impinj 的协议 Codec 和候选 Reader Extension。连接后 SDK 会先读取标准
Reader Identity，再按厂商 ID 和协商版本决定是否激活扩展；它不会把任意读写器强制当作 Impinj。
高层 Impinj Settings 只应在扩展实际激活后使用：

```csharp
using LlrpSdk;
using LlrpSdk.Extensions.Impinj;

await using LlrpReader reader = LlrpReader.CreateBuilder("192.168.1.100")
    .UseImpinj()
    .Build();

await reader.ConnectAsync();

if (reader.Extensions.Get<ImpinjReaderExtension>() is null)
{
    throw new NotSupportedException(
        "The connected reader is not an active Impinj LLRP 1.0.1 reader.");
}

ReaderSettings settings = ReaderSettings.Create(builder => builder
    .Inventory(inv => inv
        .Antennas(1)
        .Impinj(imp => imp
            .IncludeSerializedTid()
            .IncludeRfPhaseAngle()
            .IncludePeakRssi())));

await reader.ApplySettingsAsync(settings);

await using var session = await reader.StartPreparedInventoryAsync();
await foreach (TagReport tag in session.ReadReportsAsync())
{
    Console.WriteLine($"EPC: {tag.EpcHex}, TID: {tag.GetSerializedTidHex()}");
}
```

如果连接的是普通设备，`ConnectAsync()` 仍会成功，但不会发送
`IMPINJ_ENABLE_EXTENSIONS`，也不会查询或投影 Impinj 配置和报告字段；标准 SDK API 继续正常工作。
`InventorySettingsBuilder.Impinj(...)` 本身只是构造本地 Settings，不代表设备已经支持 Impinj。
当前版本在未激活时不会自动发送这些厂商字段，因此应用必须先检查
`reader.Extensions.Get<ImpinjReaderExtension>()`，再调用 `ApplySettingsAsync` 或
`StartInventoryAsync`。需要绕过高层检查时，应明确使用 `reader.Protocol` 专家接口，并承担设备拒绝和
托管状态失效的责任。
