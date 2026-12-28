# 最终互操作验收标准

3.0.1 维护补丁候选的有限盘点、读回清理与 R420 长时间盘点异常单独记录于 [3.0.1 发布说明](../releases/v3.0.1.md#physical-reader-qualification--2026-12-28)。以下 3.0.0 历史验收事实不扩展为 3.0.1 长压通过或一般真机写入认证。

**V3.0.0 发布口径（2026-12-15）**：LLRP 1.0.1 保留真机验收；1.1 和 2.0 保留 SDK 支持，并以虚拟端点的自动化互操作回归作为发布门槛，不宣称通过真机认证。此次调整只取消 1.1 真机这一项发布门槛，其他真机通过条件不变。

## V3.0.0 候选准备：FX9600 现场协商证据

- 2026-12-15，`next/v3` `8ef396d`：Zebra FX9600，固件 `3.32.37.0`。`GET_SUPPORTED_VERSION` 收到 `M_UnsupportedVersion (110)`；`Auto` 回落到 LLRP 1.0.1，`Force11` 拒绝连接，`Force101` 可正常初始化并读取能力、配置和资源。读回 0 个 ROSpec、0 个 AccessSpec。此轮未启动盘点、未写配置或标签，是协议选择证据，不是完整真机验收。

## V3.0.0 候选真机验证（2026-12-16，next/v3 `96f179c`）

- **AccessSpec 顺序修复（`accb92a`）**：FX9600 固件只执行在 `START_ROSPEC` 之前已 Enable 的 AccessSpec；旧顺序（START 后 Add/Enable，设备回 `M_Success`）在 10 秒 1500+ 个 `RO_ACCESS_REPORT` 中没有 `OpSpecResult` 并超时；顺序 `ENABLE_ROSPEC → ADD_ACCESSSPEC → ENABLE_ACCESSSPEC → START_ROSPEC` 立即返回 `OpSpecResult`。同一命令序列在 R420 上 A/B/C 三种顺序均 `M_Success` 并清理回 0/0。
- **FX9600 `192.168.40.88`**（`161/96008`，`3.32.37.0`，`Version101`，天线 4）：
  - 盘点：5 个唯一 EPC（含 Zebra phase）；60 秒持续盘点 `9896` 报告 / 6 唯一 EPC / `dropped=0`；结束后 `0 ROSpec / 0 AccessSpec`、Idle。
  - 硬件测试子集：`StandardReader_ConnectInitializesAndReportsCapabilities`、`StandardReader_DefaultSettingsAndConfigurationQuery_Succeed`、`StandardReader_QueriedConfigurationCanBeReappliedWithoutLosingRfTransmitterFields`、`QuerySettingsAsync_ReturnsDeviceConfiguration`、`PhysicalReader_ConnectAndCapabilitiesConformance_Succeeds` 通过；`TagAccess_ReadsTagMemory_NonDestructive` 3 次中 1 次通过、2 次因首个发现标签返回 `Nonspecific_Tag_Error`（多标签探针读到可访问标签）。该 TagAccess 用例结束会留下 `ROSpec 14150/Disabled`，需用例间清理。
  - 显式重连通过（Ready → Ready、`Version101`、资源 0/0）；帧诊断 256 帧 / 0 解码失败；Force101 标准连接、标准配置原样重放读回一致、资源 0/0。
  - 标准 TagAccess 写闭环通过：5 秒盘点按读次数选最多标签 `202203020000000000001082000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000`（316 次），User word0 `0000 → 0001` 写成功、回读 `0001`、恢复 `0000` 回读一致，资源清理 0/0。
  - 标签异常 disposition：弱/特殊标签写 `E280…` 返回 `No_Response_From_Tag`、`B000…` 返回 `Insufficient_Power`；`B00000000000000000000000` User word0 变为 `0001` 且恢复失败，按操作者决定跳过，不计入验收。测试期间设备上 Zebra 可选厂商控制（autonomous、save-*、nxp-quiet）为 true 时后来盘点读不到标签；操作者用其他软件重置为默认（仅 radioPower=true）后恢复。SDK 默认不写这些 Zebra 厂商参数（`96f179c`）。
- **R420 `192.168.40.87`**（`25882/2001002`，`6.4.1.240`，`Version101`，天线 1 连接、2–4 disconnected）：
  - 4 根天线一起扫 5 个唯一 EPC（均来自天线 1，RSSI -23/-28/-65）；`LiveSmoke --inventory` 收到 `B00000000000000000000000` antenna 1 RSSI -28，清理 0/0。
  - 硬件测试 7 项通过：StandardReader 连接/默认设置与配置查询/查询配置重放、`TagAccess_ReadsTagMemory_NonDestructive`、`QuerySettingsAsync_ReturnsDeviceConfiguration`、`ImpinjSerializedTid_IsProjectedWhenRequested`、`PhysicalReader_ConnectAndCapabilitiesConformance_Succeeds`（用例间清理后）。
  - 显式重连：单次重连 Ready → Ready、`Version101`、身份不变、资源 0/0；20 次连续显式重连（UseImpinj）20/20 Ready `Version101`，之后有界盘点收到 3 条报告（`B000…`/`E280…` antenna 1），最终资源 0/0、Idle。
  - 60 秒持续盘点 `285` 报告 / 7 唯一 EPC / `dropped=0`，资源 0/0。
  - 标准设备 `192.168.1.148` 行 disposition（维护者口径）：不在该地址重复执行，改由 R420 `.87` 的 Force101 + 无任何厂商扩展（`extensions=[]`）标准协议路径覆盖：`StandardReader_ConnectInitializesAndReportsCapabilities`、`StandardReader_DefaultSettingsAndConfigurationQuery_Succeed`、`StandardReader_QueriedConfigurationCanBeReappliedWithoutLosingRfTransmitterFields` 通过；标准盘点 5 EPC；标准 TagAccess 读 User word0 成功；资源 0/0。`StandardReader_InventoryReportsTagsAndCleansUp` 因硬件测试夹具使用 `defaults.Inventory`（带 4 天线配置）覆盖 `AntennaIds=[1]` 触发校验失败，等价标准盘点由上述探针覆盖。
  - 1.1/2.0 仍以虚拟 CI 为门槛。

## 3.0.0-preview.1 release verification

- 2026-12-14, published source `0aebe05`: Impinj R420 firmware 6.4.1.240, LLRP 1.0.1, passed 20 consecutive explicit reconnects and a bounded LiveSmoke inventory with a real tag on antenna 1. Post-inventory readback showed zero ROSpecs and zero AccessSpecs. No configuration or tag writes. [Linux CI](https://github.com/newton5555/LLRPCSharp/actions/runs/49222203750) passed 1,008 non-hardware tests, including 100 back-to-back explicit reconnects against a single-client virtual LLRP 2.0 reader; that is not LLRP 2.0 hardware acceptance.

- 2026-12-14: SDK source baseline f0b2a3a, Windows, Impinj Speedway R420 firmware 6.4.1.240, negotiated LLRP 1.0.1. The repository LiveSmoke --inventory command returned exit 0 and received a physical tag report on antenna 1. The starting ROSpec list was empty. Stop and cleanup of the locally owned deployment completed. A separate readback confirmed zero ROSpecs and zero AccessSpecs afterward. No clear-managed, configuration writes, or tag writes were requested. This is bounded reader acceptance, not coverage of all vendors and protocols.


对下表的真机项目，构建和单元测试通过不能替代真机验收；每项需保留 SDK 帧日志、设备固件版本和结果。虚拟项目应保留可追溯的 CI 结果。

基础连接/扩展/配置验收应优先使用 SDK 直接调用工具，而不是 CLI：

```powershell
dotnet run --project tools/LlrpSdk.LiveSmoke -- <reader-host>
```

| LLRP 版本 | 验收目标 | 设备 | 必须通过的场景 |
|---|---|---|---|
| 1.0.1 | 标准协议 | `192.168.1.148`（纯标准设备） | `Force101` 连接、标准身份/能力初始化、盘点、配置查询、非破坏性 Tag Access 读取与断开。 |
| 1.0.1 | 标准协议与 Impinj 扩展 | `192.168.1.27`（Impinj R420） | `Force101` 连接、`UseImpinj()` 启用扩展并解析 Custom Capability、盘点、配置查询、非破坏性 Tag Access 读取与断开。 |
| 1.0.1 | 标准协议与 Zebra 扩展 | Zebra FX9600 | `Force101` 连接，`Auto` 正常回落，身份/能力初始化、盘点、读取并恢复配置、标准 Tag Access 读/写闭环、报文诊断与断开重连。 |
| 1.1 | 版本协商与软件互操作 | `LlrpVirtualDevice.Cli` / `VirtualLlrpDeviceHost` | `Auto` 协商到 1.1、`Force11` 连接，覆盖身份/能力初始化、配置流、ROSpec/AccessSpec、TagReport、Tag Access、报文诊断、断开重连和自动化互操作测试。 |
| 2.0 | 版本 Adapter 与回归场景 | `LlrpVirtualDevice.Cli` / `VirtualLlrpDeviceHost` | 2.0 版本协商或强制连接、初始化、ROSpec/AccessSpec、TagReport 翻译、Reader 配置流、故障注入和自动化互操作测试。 |

## 通过条件

1. 每台真实设备都能在对应版本策略下完成连接和初始化，日志中不存在 UnknownMessage、Codec 缺失或未处理接收循环故障。
2. 盘点至少持续 60 秒，能够稳定产生并翻译 TagReport；无非预期断线、重复事务错误或资源泄漏。
3. Tag Access 使用测试标签完成一次成功读和一次可恢复的写入；AccessSpec、OpSpec Result 与清理过程均可在日志中追踪。
4. 配置验收先保存设备快照；如执行 `ApplySettingsAsync()`，只允许修改约定的可恢复测试字段，并在结束时恢复快照。
5. Impinj 验收必须确认 `IMPINJ_ENABLE_EXTENSIONS` 成功响应，且后续完整 Capabilities 中的 Impinj Custom Parameter 被强类型解析。
6. Zebra 1.0.1 真机须保留协议协商与后续初始化证据。1.1 虚拟验收应保留 `GET_SUPPORTED_VERSION` / `SET_PROTOCOL_VERSION` 相关证据，不以报文头版本代替协商结果。
7. 1.1 和 2.0 虚拟设备端点验收必须进入 CI；真实设备验收可以人工执行，记录测试日期、型号、固件、区域和操作者。

## 非破坏性约束

- 真实设备测试前确认区域、天线、功率、标签和业务现场均可用于测试。
- 不执行 Kill、不可逆 Lock、永久化配置或无法恢复的 Tag Memory 写入。
- 任何失败都必须尝试 Disable/Delete 临时 ROSpec 与 AccessSpec，并附上帧日志后才能判定为已知失败。

## 验收执行与证据记录

验收由工程师或编码代理（agent）执行，结果必须由执行者自行记录到下方「已记录证据」表。

- 执行入口：`tools/LlrpSdk.LiveSmoke`（agent 冒烟，快速验证链路）、`src/LlrpCli`（Live Shell / 一次性命令）、`tests/LlrpSdk.Hardware.Tests`（xUnit 用例）。LiveSmoke 与 CLI 的实时输出本身不是验收证据，转成下方表格记录后才算。
- 每行记录必须包含：测试日期、设备型号 / IP / 固件版本、执行内容（使用的命令或用例）、结果（含实测数据，如 EPC、回读一致等）、以及「未写标签或设备配置」等非破坏性确认。
- 任何失败路径必须记录 Disable/Delete 临时 ROSpec / AccessSpec 的清理动作，并附帧日志（`LlrpFrameJournal` 或 CLI 报文输出）后才能判定为已知失败。
- `LlrpSdk.Hardware.Tests` 在设备连不上时静默 Skip，记录时需确认用例确实执行（跳过不算验收证据）。

## 已记录证据

| 日期 | 设备 | 结果 |
| 2026-08-31 | Seuic UF40 `192.168.41.148`，LLRP 1.0.1，Manufacturer `57690`、Model `40`、Firmware `1.0.0.233`，1 天线 | 按发布门槛执行 `dotnet run --project tools/LlrpSdk.LiveSmoke -- 192.168.41.148 --inventory`；TCP 连接建立后设备在 Auto 版本协商阶段关闭连接（收到响应后出现 EOF），命令退出码 1。未创建临时 ROSpec/AccessSpec，无需清理；未写标签或设备配置。随后按设备已知能力执行 `dotnet run --project src/LlrpCli -- inventory 192.168.41.148 --llrp 1.0.1 --vendor seuic --duration 10 --output json --yes`；强制 1.0.1 盘点成功，10 秒收到 16 个唯一标签，全部来自天线 1，峰值 RSSI -35 至 -71，输出确认 `managedInventoryCleared=true`、`readerConfigurationRetained=true`；未写标签或设备配置。 |
| 2026-08-27 | Seuic UF40 `192.168.41.148`，LLRP 1.0.1，Manufacturer `57690`、Model `40`、Firmware `1.0.0.233`，1 天线 | 按发布门槛执行 `dotnet run --project tools/LlrpSdk.LiveSmoke -- 192.168.41.148 --inventory`；TCP 端口可达，但设备在 Auto 版本协商阶段关闭连接（收到 `GET_SUPPORTED_VERSION_RESPONSE` 后连接结束），命令退出码 1。未创建临时 ROSpec/AccessSpec，无需清理；未写标签或设备配置。随后按设备已知能力以 `dotnet run --project src/LlrpCli -- inventory 192.168.41.148 --llrp 1.0.1 --vendor seuic --duration 10 --output json --yes` 完成强制 1.0.1 盘点：10 秒收到 19 个唯一标签，全部来自天线 1，峰值 RSSI -33 至 -76，`managedInventoryCleared=true`、`readerConfigurationRetained=true`；未写标签或设备配置。 |
| 2026-08-22 | 真机环境不可用（预期设备 `192.168.41.148` 未接入） | SDK 2.0.3 发布前硬件验收未执行；曾尝试 `dotnet run --project tools/LlrpSdk.LiveSmoke -- 192.168.41.148 --inventory`，连接在自动版本协商阶段关闭。未写标签或设备配置。 |
| 2026-08-20 | Seuic UF40 `192.168.41.148`，LLRP 1.0.1，Manufacturer `57690`、Model `40`、Firmware `1.0.0.233`，1 天线 | SDK 2.0.1 Release 真机验收：显式执行 `LlrpCli inventory 192.168.41.148 --llrp 1.0.1 --vendor seuic --duration 10 --output json --yes`，强制 `Version101` 连接、Seuic profile 和默认配置成功，10 秒收到 32 个唯一标签（全部来自天线 1，峰值 RSSI -58 至 -77），输出确认 `managedInventoryCleared=true`、`readerConfigurationRetained=true`；未写标签或设备配置。 |
| 2026-12-09 | Impinj R420 `192.168.40.87` (6.4.1.240), Zebra FX9600 `192.168.40.88` (3.32.37.0), both LLRP 1.0.1 | V3 current working tree: CLI status successfully connected, vendor extensions activated. SDK Demo attached TID (1 s) and CLI standard inventory (8 s) each completed on both readers with managed resource cleanup acknowledged, zero tags and zero dropped reports. No device configuration apply or tag writes. Connection/lifecycle smoke evidence only; RF/tag access and vendor report delivery not accepted. |
| 2026-12-13 | Impinj R420 `192.168.40.87:5084` | 发布包 `42338E571723`，ConPTY 中文界面只读查询。GET_ROSPECS 请求与 283 字节响应 ID 均为 5，解码 M_Success，返回时恢复 rx type=36 筛选。停止采集并切换英文后记录仍可查看，丢弃、淘汰、排队均为 0。已清空并断开，未启动盘点。[证据](../images/tui-q30/tracked-acceptance.md#packaged-conpty-observation) |
| 2026-12-13 | Impinj R420 `192.168.40.87:5084`，LLRP 1.0.1 | 发布包 `B3D0415FA30D`，只读 `rospec list`。筛选 `rx type=36` 后按 l 显示 `link=1.1:5` 的 10 字节请求和 283 字节响应，解码得到 M_Success 及停用的 ROSpec 14150。返回后筛选截图一致。已停采、清空并断开，未启动盘点。[证据](../images/tui-q30/tracked-acceptance.md#typed-diagnostic-filtering-and-link-navigation) |
| 2026-12-13 | Impinj R420 `192.168.40.87:5084`，LLRP 1.0.1 | 自包含包 `19A6723AE50D` 的 Host 只读采集测试。70.03 秒执行 70 次 GET_ROSPECS，期间不轮询采集队列。保留 128 帧、64 对，按容量淘汰 12 帧，其他丢弃 0。最后响应 ID 74、283 字节，解码成功。停采后再次查询无新增帧，清空后计数归零，已断开。未启动盘点。[证据](../images/tui-q30/tracked-acceptance.md#usage-reports-and-physical-observer-backpressure) |
| 2026-12-13 | Impinj R420 `192.168.40.87:5084`，LLRP 1.0.1 | Windows Terminal 中文自包含包 SHA-256 前缀 `A7CB249ECB72`。连接结果仅显示一次地址与协商版本，`rospec list` 显示唯一 ROSpec 14150 停用，随后断开。未清理或接管资源，未启动盘点。[只读截图](../images/tui-q30/zh-session-r420.png)。 |
| 2026-12-13 | Impinj R420 `192.168.40.87:5084`，LLRP 1.0.1 | SDK Host 诊断与 Rust TUI 只读验证。Windows Terminal 发布候选程序及应用构建 SHA-256 前缀 `FD6F13B5DB2E`、`EC9B596F1397`、`805779576DBB`。开启采集后连接，`rospec list` 查询的 GET_ROSPECS 及其响应 ID 均为 5。响应 283 字节，参数显示 ROSpec 14150 Disabled，采集丢弃、淘汰均为 0。停止采集、清空事件、刷新状态后断开。未接管资源或启动盘点。详见[证据](../images/tui-q30/tracked-acceptance.md)。 |
| 2026-12-12 | Impinj R420 小范围 UI 验证，192.168.40.87:5084，LLRP 1.0.1 | 经授权接管唯一停用的 ROSpec 14150。盘点约 120 秒，7 个 EPC、731 次读取。已停止，刷新显示 Idle、Synchronized、14150 Disabled，随后断开。未恢复接管前配置，未写标签。仅为界面实测，未采集完整帧日志，不计为发布互操作验收。[记录及截图](../images/tui-q30/acceptance.md) |
| 2026-12-12 | Impinj R420 `192.168.40.87:5084`，协商 LLRP 1.0.1 | Rust TUI 界面只读抽查。能力表返回 87 档发射功率、42 档接收灵敏度、16 个频点、10 个 RF 模式。配置返回 4 个天线端口。空闲状态刷新显示 Synchronized，ROSpec 14150 为 Disabled，AccessSpec 为空。空闲时 `inventory reports` 请求 GET_REPORT 等待 RO_ACCESS_REPORT 约 5 秒后超时。未启动盘点、下发 Plan、改配置、写标签或清理资源。仅为[界面抽查](../images/tui-q30/result-audit.md)，不作为完整设备互操作验收。 |
| 2026-08-19 | Impinj R420 `192.168.40.87`，LLRP 1.0.1，Manufacturer `25882`、Model `2001002`、Firmware `6.4.1.240`，4 天线 | SDK 2.0.0 Release 冒烟：首次 `LiveSmoke --inventory` 正确拒绝替换已有 SDK-managed ROSpec；随后使用显式 `--clear-managed --yes` 清理托管资源，再独立连接执行 `--inventory`，协商 `Version101`、Impinj 扩展和能力/配置读取成功，收到 EPC `E28011710000020D056E9D0E`（天线 2、RSSI -22）。工具完成 Stop/Clear 清理；未写标签或设备配置。 |
| 2026-08-14 | 标准 LLRP 设备 `192.168.40.88`，LLRP 1.0.1，Manufacturer `161`、Model `96008`、Firmware `3.32.37.0`，8 天线 | `LlrpSdk.Hardware.Tests` 真机执行 **6/6 通过**（`StandardReaderHardwareTests` 4 项 + `PhysicalReaderConformanceTests` 2 项，标准路径 Force101）：连接/能力初始化、默认配置与查询、天线配置原值回写不丢失 `RFTransmitter` 字段、盘点收到标签并完成 Stop/Clear 清理。本次运行验证适配器边界重构后的反向路径：`QuerySettingsAsync`/`SynchronizeStateAsync` 经 `ILlrpProtocolAdapter.ParseManagedRoSpec` 反解析真实设备 ROSpec。未写标签；配置仅原值回写。 |
| 2026-08-14 | Impinj R420 `192.168.40.87`，LLRP 1.0.1，Manufacturer `25882`、Model `2001002`、Firmware `6.4.1.240`，4 天线，区域 China 920–925 MHz | `LlrpSdk.Hardware.Tests` 真机全量 **12/12 通过**（串行执行）：托管一段式/两段式盘点并收到标签、Tag Access 非破坏读 User Memory、`HoldEventsAndReportsUponReconnect` 重连后报告恢复、`ImpinjSerializedTid` 投影、`QuerySettingsAsync` 反解析托管 ROSpec、标准路径用例（强制 1.0.1 无扩展）、物理一致性用例（`UseImpinj()` 扩展激活）。未写标签或设备配置。 |
|---|---|---|
| 2026-08-11 | 标准 LLRP 设备 `192.168.40.88`，LLRP 1.0.1，Manufacturer `161`、Model `96008`、Firmware `3.32.37.0` | `tools/LlrpSdk.LiveSmoke --inventory` 真机执行通过：清理残留 SDK ROSpec 14150 后重新部署并启动托管盘点，收到标签 `010203040506070810203040`（天线 2、RSSI -54），工具完成 Stop/Clear 清理。未写标签。 |
| 2026-08-11 | 标准 LLRP 设备 `192.168.40.88`，LLRP 1.0.1，Manufacturer `161`、Model `96008`、Firmware `3.32.37.0` | `StandardReader_QueriedConfigurationCanBeReappliedWithoutLosingRfTransmitterFields` 真机执行通过：强制 1.0.1 连接，读取当前 Reader 级天线配置，以相同值执行 `SET_READER_CONFIG`，再次查询后天线配置逐项一致。验证 SDK 不再丢失 `RFTransmitter.HopTableID` 或将其硬编码为 `0`。首次连接被设备中止，确认端口可达且无本机残留连接后仅重试一次并通过。未创建 ROSpec/AccessSpec、未写标签；设备配置仅原值回写。 |
| 2026-08-04 | Impinj R420 `192.168.41.134`，LLRP 1.0.1，Firmware 6.4.1.240 | `LlrpSdk.Hardware.Tests` 真机全量 **10/10 通过**（串行执行）：标准路径（Force101 连接/能力/defaults/配置查询/盘点，收到 EPC `E28011710000020D056E9BEE`、`E28011710000020D056E9D0E`、`414350110000000E9E3DFCFFFFFFFFFF` 共 3 枚，天线 1）、托管一段式/两段式盘点、Tag Access 非破坏读 User Memory、Impinj SerializedTID 投影（`GetSerializedTidHex()`）。本次暴露并修复：① R420 库存报告带 `AccessSpecID=0`，此前被误拒出 `InventorySession` 流（连接级正常掩盖了问题），已修路由为 `is null or 0`；② 测试须禁用 xUnit 并行并失败清理，否则残留 Running ROSpec 污染后续用例。未写标签或设备配置。 |
| 2026-07-30 | Impinj R420 `192.168.41.134`，LLRP 1.0.1，Firmware 6.4.1.240 | 尝试强类型 `ImpinjInventoryControlOptions.EnableTagPopulationEstimation=true`；Reader 在 `ADD_ROSPEC` 返回 `M_UnsupportedParameter`（Custom unsupported）。失败路径完成清理，后续查询无 ROSpec。该选项不纳入 R420 6.4.1 Capability Profile。 |
| 2026-07-30 | Impinj R420 `192.168.41.134`，LLRP 1.0.1，Firmware 6.4.1.240 | 使用新的持久高层生命周期完成短时盘点，收到 EPC `E28011710000020D056E9BEE`。验证了 `StopAsync()` 后 `14150` 为 Disabled，并发现 R420 对 Disabled ROSpec 的重复 `STOP_ROSPEC` 返回 `M_FieldError`；SDK 已修正为 Clear 在停止态直接 Delete。随后 `ClearManagedSettingsAsync()` 成功，复查 `GET_ROSPECS` 为空。未写标签或设备配置。 |
| 2026-07-30 | Impinj R420 `192.168.41.134`，LLRP 1.0.1，Firmware 6.4.1.240 | 使用 `LlrpSdk.LiveSmoke --apply-current-impinj --yes` 先通过 `QuerySettingsAsync()` 读取当前高层 Settings，再在明确授权下以同值调用 `ApplySettingsAsync()`，最后再次 `QuerySettingsAsync()` 回读。4 路 GPI debounce、Link Monitor（Disabled/0）、Report Buffer（Normal）和 AccessSpec（BlockWrite=1、Retry=0、FIFO）逐字段一致；未创建 ROSpec/AccessSpec、未修改标签或区域/功率。 |
| 2026-07-28 | 纯标准 LLRP 设备 `192.168.1.148`，强制 LLRP 1.0.1 | CLI 只读连接和 `config get --vendor none` 成功：Manufacturer `57690`、Model `40`、Firmware `1.0.0.233`、4 天线；读取 Keepalive、事件、天线、GPI/GPO 当前状态。未创建资源、未写设备配置。 |
| 2026-07-28 | Seuic UF40 `192.168.1.148`，强制 LLRP 1.0.1 | 已为默认 ROSpec 加入旧 SDK 等价的显式 AISpec 兼容基线（4 个物理天线、能力表最大 Tx、默认 Rx、Hop/Channel `1/1`、RF/Singulation 默认值）。尚未在设备上创建 ROSpec 或执行盘点，待实机验收。 |
| 2026-07-28 | Impinj R420 `192.168.1.27`，强制 LLRP 1.0.1 + Impinj | CLI 只读连接和 `config get --vendor impinj` 成功：Manufacturer `25882`、Model `2001002`、Firmware `6.4.1.240`、4 天线；标准配置查询与 Impinj Contributor 请求均完成。未创建资源、未写设备配置。 |
| 2026-07-28 | Impinj R420 `192.168.1.27`，直接 SDK 短时盘点 | `LlrpSdk.LiveSmoke --inventory --read E28011710000020D056E9BEE` 成功完成初始化、Impinj 扩展激活、能力/配置读取；10 秒内未收到标签报告，因此未执行读操作。冒烟工具现在在 Stop 后显式调用 `ClearManagedSettingsAsync()`，以保证不残留临时 ROSpec。未写标签或设备配置。 |
| 2026-07-27 | Impinj R420，LLRP 1.0.1，Firmware 6.4.1.240 | 直接使用 `LlrpReader + UseImpinj()` 完成连接、扩展激活、配置查询和短时盘点；读取 EPC `E28011710000020D056E9BEE` 的 User Memory word 0 成功，返回 `0000`。`GetDefaultConfiguration()` 在配置查询前成功返回无网络副作用的安全基线（Keepalive=None、0 条天线/GPO 覆盖）。Impinj 设置查询返回 China 920–925 MHz、35°C、4 路 GPI 防抖、Normal Report Buffer 与 FIFO AccessSpec 设置。未写标签或设备配置。 |
| 2026-07-27 | Impinj R420，LLRP 1.0.1，Firmware 6.4.1.240 | 同时启用 `InventorySettings.Extensions["impinj.inventoryReport"]` 的 `IncludeSerializedTid`、`IncludeRfPhaseAngle`、`IncludePeakRssi` 后，SDK 成功添加并启动 ROSpec，收到 EPC `E28011710000020D056E9BEE`，且 `TagReport.Extensions` 返回 `impinj.serializedTid = E2801171200003EEADD309A0`、`impinj.rfPhaseAngle = 1276`、`impinj.peakRssi = -6700`。停止后 `GET_ROSPECS` 返回空集合；未写标签或设备配置。 |
| 2026-07-27 | Impinj R420，LLRP 1.0.1，Firmware 6.4.1.240 | 当时的一次性 CLI 曾执行 `llrp tag read 192.168.1.27 E28011710000020D056E9BEE --llrp 1.0.1 --bank user --word 0 --count 1 --timeout 10` 并成功，输出 `Success=True Data=0000`。该入口已在 2026-07-28 移除；等价验收应使用下一行的 Live Shell 命令。命令仅使用临时 SDK 托管盘点与 AccessSpec；未写标签或设备配置。 |
| 2026-07-27 | Impinj R420，LLRP 1.0.1，Firmware 6.4.1.240 | Live Shell 连接后执行 `tag read E28011710000020D056E9BEE --bank user --word 0 --count 1 --timeout 10` 成功，输出 `Success=True Data=0000`。命令复用当前会话，仅使用临时 SDK 托管盘点与 AccessSpec；未写标签或设备配置。 |
| 2026-08-03 | Impinj R420 `192.168.40.87`，LLRP 1.0.1，Manufacturer `25882`、Model `2001002`、Firmware `6.4.1.240`，4 天线 | CLI 新增根级在线一次性命令实测：`llrp status 192.168.40.87 --output json` 成功（`success=true`、`negotiatedVersion=Version101`、`resourceMode=Idle`、`activeExtensions=[impinj-reader-llrp-1.0.1]`）；`llrp caps 192.168.40.87 --output json` 成功（4 天线、`hasUtcClockCapability=true`、TxPower 表 Index1..N 完整、`maximumReceiveSensitivityDbm=null` 因 1.0.1 无该字段）；`llrp inventory 192.168.40.87 --duration 5 --yes` 成功盘到 4 个唯一标签（`300833B2DDD9014000001310` 等，天线 2）。`--llrp 1.1` 协商正确失败并返回 JSON（`M_UnsupportedVersion (110)`，R420 6.4.1.240 不支持 1.1）。均未写标签或设备配置。 |
| 2026-08-03 | Zebra `192.168.40.88`，LLRP 1.0.1，Manufacturer `161`、Model `96008`、Firmware `3.32.37.0` | ① `--vendor zebra` 曾因 `MotoTagPhase`(709)/`BrandIDCheckStatus`(712) 的 `reserved` 位数多算（实机 payload 2/1 字节）导致解码 `truncated at byte 2`；已按实机抓包修正 `definitions/extensions/zebra.yml` 并 regenerate，`--vendor zebra` 现 `Ready`、`zebra-reader-llrp-1.0.1` 激活。② 8 个 Zebra 能力参数全部强类型解码（MotoGeneralCapabilities 等）。③ Zebra 报告能力**单项验证**：开 `MotoTagReportContentSelector.EnablePhase` → 报告带 `MotoTagPhase` → SDK 投影 `zebra.phase=27949`；默认不开则 `(none)`。④ 盘点超时曾由残留 ROSpec 14150 导致，`--clear-managed` 清理后恢复正常。⚠️ 官方 ICG `reserved` 位数与固件字节系统性偏移，仅上述参数经实机字节级验证，其余报告/盘点参数(GPS/XPC/zone 等)仍需逐参数抓包标定。⑤ 报告帧版本字段全程 `ver=1`（1.0.1），设备不支持 1.1（`GET_SUPPORTED_VERSION` 回 `M_UnsupportedVersion(110)`）。未写标签或设备配置。 |

## 已知设备能力差异

- R420 Firmware 6.4.1 的 ItemTest 抓包已接受 `ImpinjTagReportContentSelector`；此前 SDK 的 `M_UnsupportedParameter` 来自将它误放到 `AISpec`，现已修正为 `ROReportSpec` 子项并通过直接 SDK 的 Serialized TID、RF Phase Angle 与 Peak RSSI 端到端验收。该能力仍仅对已验证的 R420 6.4.1.x Profile 启用，不作为其他 R420/R700 固件的默认盘存选项。

### 2026-12-09 — local V3 preview.1 candidate CLI smoke

R420 192.168.40.87 (6.4.1.240) and FX9600 192.168.40.88 (3.32.37.0): self-contained Windows candidate 3.0.0-preview.1 status and 8-second standard inventory both exit 0 on each reader; negotiated 1.0.1, matching active vendor extension, zero tags, zero dropped reports, managedInventoryCleared=true, readerConfigurationApplied=false. No tag writes. Connection and resource lifecycle evidence only; physical tag and vendor data acceptance remains open.

### 2026-12-09 — installed preview.1 RF diagnostic

| Reader | Evidence | Acceptance |
|---|---|---|
| Impinj R420 192.168.40.87, 6.4.1.240 | SDK package-only consumer; all 4 antenna ports reported disconnected, ROSpec/AccessSpec empty; RF skipped. | Tag acceptance blocked by reported antenna state. |
| Zebra FX9600 192.168.40.88, 3.32.37.0 | All 8 antenna ports reported connected; RadioPowerState=true; two 8 s standard scans, no RF overrides, Running confirmed; each one inbound report and zero delivered tags. Second report exactly 10 bytes (043D0000000A00000064), no payload or TagReportData. Cleanup confirmed empty resources, RF config unchanged, no SET_READER_CONFIG in captured scan journals. | Lifecycle passed; no actual tag observation, RF/tag/vendor acceptance blocked. |
| Historical Seuic UF40 192.168.41.148 | Forced 1.0.1 with Seuic registration, CLI status exit 1, receive-loop failure. Identity not confirmed in this attempt. | No current hardware acceptance. |

No device configuration writes or tag writes were requested. Raw Zebra journal retained in local temporary probe workspace; no capture committed. A connected antenna and known test tag are required before further RF acceptance. Do not assume that a zero-tag scan proves a hardware fault or complete SDK correctness.

### 2026-12-10 — Zebra FX9600 antenna 1 real-tag acceptance (preview.1)

FX9600 192.168.40.88 firmware 3.32.37.0; user connected antenna 1. Independent package-only 3.0.0-preview.1 consumer, explicit antenna 1, reader-selected RF settings. Standard 10-second inventory: 8 unique EPCs, 2041 delivered observations. Attached 6-word TID + Zebra phase 10-second inventory: 9 unique EPCs, 201 delivered observations. Example EPC 123456781234567800000000, TID E280110C20007303733C08D9, RSSI -68 dBm, raw phase 10945. Actual TagReportData present, Running state confirmed, final ROSpec/AccessSpec empty, RF readback unchanged, final scan journal shows no SET_READER_CONFIG, no tag writes. EPC, attached TID and phase read-only acceptance passed; other vendor fields and writes unverified. Device reports all eight antennas connected regardless of user-confirmed antenna installation; status is not a physical connectivity guarantee. First journal bounded at 2048 entries; no report-loss conclusion drawn. Final raw frame journal retained locally (not committed).

### 2026-12-10 — Impinj R420 antenna 1 real-tag acceptance (preview.1)

R420 192.168.40.87 firmware 6.4.1.240; antenna 1 reported connected, ports 2–4 disconnected. Independent exact-version 3.0.0-preview.1 NuGet consumer. Standard 10 s inventory on antenna 1: 9 unique EPCs, 83 delivered observations. Attached six-word standard TID + Impinj Serialized TID/RF Phase Angle/Peak RSSI, 10 s: 9 unique EPCs, 78 delivered observations. Five displayed samples show standard TID matching vendor serialized TID words. Example EPC E28011710000020D056E9D0E, TID E28011712000150EADD309A0, standard RSSI -65 dBm, raw phase 3816, vendor RSSI -6500 (0.01 dBm). Actual TagReportData captured, Running confirmed, final ROSpec/AccessSpec empty, RF configuration readback unchanged, zero SET_READER_CONFIG in final scan journal, no tag writes, exit 0. Raw journal at C:/Users/newto/AppData/Local/Temp/llrp-hardware-probe-8c90c38f/impinj-probe-frames.json (not committed). Read-only EPC/TID/three vendor fields accepted; writes/locks and other vendor features not tested.
