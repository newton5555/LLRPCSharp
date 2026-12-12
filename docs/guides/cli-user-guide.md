# CLI 命令行工具指南 (`LlrpCli`)

> **V3 Rust TUI scope (feature/v3-tui, 2026-12-12):** 下文 Live Shell 的 `monitor frames`、`monitor live` 和 `inventory start --monitor ...` 示例属于旧 C# CLI，不代表 Rust TUI 的 SDK 模式支持同样命令。Rust TUI 的 `/dashboard` 可查看盘点统计及标签样本，`/diagnostics` 打开独立诊断浏览窗口，但真实 Host 尚未接入报文采集；正常盘点时事件流可能为空。SIM 的 `monitor frames` / `diagnose` 为模拟行为。详见 [Diagnostics 待办](../agents/v3-tui-diagnostics.md)。

`LlrpCli` 是基于 `LlrpSdk` 构建的命令行工具，提供两种使用模式：
1. **交互式 Live Shell 终端**：用于现场设备连接、调试、配置编辑与盘点测试；
2. **单次自动化命令**：用于 Agent 脚本与自动化运维调度，默认输出 JSON 格式标签数据。

---

## 🚀 1. 启动交互式 Live Shell

在命令行执行：

```powershell
dotnet run --project src/LlrpCli
```

### 1.1 设备连接与状态查看

```text
> connect 192.168.1.100     # 连接到目标 RFID 读写器
> status                    # 轻量查看当前连接与托管状态
> status --full             # 刷新配置、ROSpec 和 AccessSpec 并显示参数树
> caps                      # 刷新并显示归一化能力和 RF 索引表
> caps --raw                # 额外显示完整能力响应参数树
> caps --json               # 输出归一化能力 JSON，便于脚本消费
```

`status` 默认不产生额外设备查询，适合连接后快速确认状态；`status --full` 才读取完整
Settings、ROSpec 和 AccessSpec 实况。`caps` 每次都会重新发送
`GET_READER_CAPABILITIES(All)`；默认显示归一化能力表，`--raw` 展开协议响应，`--json`
输出适合脚本消费的归一化数据。

---

## 🔧 2. 配置编辑与下发 (Settings)

Live Shell 不维护持久化草稿；设置文件或 SDK 默认值是应用来源，写入动作必须显式确认：

```text
> settings apply --defaults --yes  # 应用 SDK/厂商默认值（保持 Inventory Disabled）
> settings apply settings.json --yes  # 校验并应用指定文件（默认 PreserveForeign）
> settings apply settings.json --yes --replace-all  # 显式替换全部标准 ROSpec/AccessSpec
> settings validate settings.json # 载入并校验文件（不写入设备）
> settings show                   # 重新读取设备实况
> settings show --json            # 输出可保存并再次 apply 的高层 ReaderSettings JSON
> settings show --raw             # 在摘要后展开 ROSpec/AccessSpec 参数树
```

### 配置来源选项

* `settings apply --defaults --yes`：应用连接设备的推荐配置（SDK/厂商默认值）；
* `settings apply <file.json> --yes`：校验并应用本地 JSON 文件；带 `Inventory` 时默认只替换 SDK 保留资源；
  `--replace-all` 才会执行显式全量接管；
* `settings validate <file.json>`：载入并校验文件（零副作用，承担原 `load` 的"载入+校验"），不写入设备；
  需要交互编辑时使用 `settings edit --from <file.json>`。

`settings edit` 覆盖 Reader 级 HoldEventsAndReports、Keepalive、事件通知和天线 RF 索引，
以及既有 Inventory 的基础盘点、报告常用字段、过滤器新增、启停触发器、AttachedData 和已启用的厂商扩展。
Priority、InventoryParameterSpecId、报告扩展字段、过滤器动作和周期 StartAtUtc 不开放交互编辑。
每根天线的 Rx/Tx/Hop/Channel 只输入一次，CLI 会把相同值同时写入 Reader 级天线默认配置和
托管 Inventory ROSpec；Inventory 的 RF 配置因此不会与 Reader 默认值产生意外差异。
编辑菜单可随时预览或按已连接设备的能力校验当前内容；选择应用后还会显示影响范围并进行
二次确认。`settings validate <file>` 只读取并校验文件，不写入设备；写入统一使用
`settings apply [--defaults|<file>] --yes`。

专家 ROSpec/AccessSpec 或 Raw 写操作可能使 SDK 原有资源管理权失效。
先执行 sync（只观察，不接管），然后根据实际资源选择专家操作或重新部署。
普通盘点默认 PreserveForeign；只有显式 --replace-all 才删除全部标准 ROSpec/AccessSpec。
不再根据固定资源 ID 自动接管重连前的资源。

---

## 📡 3. 标签实时盘点 (Inventory)

```text
> inventory prepare --defaults
> inventory start --monitor none
> inventory status --refresh
> inventory stop
> inventory start --monitor live
> inventory stop
```

inventory prepare --defaults 或 --settings <file> 只验证并部署 Inventory，
不下发 ReaderConfiguration，也不启用或启动盘点。
inventory start 带同样的来源参数时先准备再启动；不带来源参数时只启动本连接已确认的部署。
需要设备配置时显式执行 settings apply <file> --yes。
inventory stop 停止 SDK 所管理的运行，保留已确认的 Settings 图。
inventory status --refresh 只观察标准资源，不查询设备配置。
重连、专家写入或不确定故障后，必须重新确认或部署资源，不把同 ID 当作管理权。
带 --replace-all 的 start 无来源时使用保留的 Inventory 意图重新部署。
监控参数在设备操作前验证。

### 监控模式选项

```text
> inventory start --monitor live                  # 实时汇总标签数据 (默认)
> inventory start --replace-all                   # 用保留意图显式替换全部标准资源
> inventory start --monitor frames                # 实时打印原始 LLRP 协议数据帧
> inventory start --monitor live --monitor-duration 30  # 前台监控 30 秒后退出前台（后台仍运行）
```

Live 盘点监控使用当前 `InventorySession` 的报告流；CLI 不会同时注册
`TagsReported` 或读取 Reader 级报告流，因此不会产生重复消费。其他连接级
观察任务与正在运行的 Session 互斥。

---

## 🔓 4. 标签内存读写与锁定 (Tag)

```text
# 读取 EPC 标签的 User 区
> tag read E28011910000000000000001 --bank user --word 0 --count 2

# 写入 User 区 (需要 --yes 确认下发)
> tag write E28011910000000000000001 --bank user --word 0 --data CAFEBABE --yes

# 锁定指定区域
> tag lock E28011910000000000000001 --target user --privilege lock --yes

# 销毁标签
> tag kill E28011910000000000000001 --yes
```

Tag command options are action-specific. Only `tag write` supports `--dry-run`; other actions reject this flag rather than silently performing a mutation. Duplicate scalar options and unknown lock targets are rejected. Repeat sequence operation options only when multiple operations are intended.

---

## 🤖 5. 脚本与自动化单条命令 (Agent 命令)

无需进入交互式 Shell，用单条命令直接完成自动化任务，默认输出标准 JSON：

```powershell
# 连接 192.168.1.100，执行 10 秒盘点并输出 JSON 数据
dotnet run --project src/LlrpCli -- inventory 192.168.1.100 --duration 10 --yes

# 使用自定义配置文件进行 30 秒自动化盘点
dotnet run --project src/LlrpCli -- inventory 192.168.1.100 --settings config.json --duration 30 --yes

# 显式应用设备配置（V3 默认只部署 Inventory）
dotnet run --project src/LlrpCli -- inventory 192.168.1.100 --settings config.json --apply-configuration --duration 30 --yes
```

---

单次盘点默认只部署 Inventory；若需保持旧版组合下发行为，使用 --apply-configuration。JSON 的 data.readerConfigurationApplied 表示是否请求并完成设备配置应用。资源冲突返回 error=resource_conflict，detail 包含 reason、roSpecIds 和 accessSpecIds。

## 🔍 6. 离线协议诊断工具 (Inspect / Decode / Validate / Encode)

离线工具**不连接真实读写器**,直接分析或构造 LLRP 二进制字节。四个命令在
standalone 与 Live Shell 中**共享同一实现核**(`OfflineProtocolTool`),两个入口只做
参数适配——所以 live shell 里也能直接敲同样的命令,行为一致。

### 6.1 命令总览

| 命令 | 作用 | 输入 | 输出 |
|---|---|---|---|
| `inspect <HEX>` | 只读 LLRP 帧 Header | hex | Header 字段表 |
| `decode <HEX_OR_PCAP>` | 解码帧 / pcapng 抓包 | hex 或 `.pcapng` 路径 | 参数树 / JSON / summary |
| `validate <HEX>` | 校验帧长度与结构完整性 | hex | 校验结果 |
| `encode <MESSAGE>` | 构造标准 LLRP 消息为 hex | 消息名 + 选项 | hex 帧 |

> 四命令都支持 LLRP **1.0.1 / 1.1 / 2.0** 与厂商扩展 **Impinj / Zebra**(注册于
> `Helpers.CreateRegistry()`)。hex 可带空格或连续无空格。hex 与 pcapng **自动判别**:
> 若参数是存在的文件且前 4 字节为 pcapng magic(`0A 0D 0D 0A`)则按抓包处理,否则按 hex 帧。

### 6.2 inspect — 只读帧头

不展开消息体,仅读 LLRP Header(协议版本、消息类型、消息 ID、长度),用于快速辨帧:

```powershell
dotnet run --project src/LlrpCli -- inspect "043E0000000A01020304"
```

### 6.3 decode — 解码单帧或 pcapng 抓包

**输入自动判别**:hex → 解码单帧并渲染参数树;`.pcapng` 路径 → 解析整个抓包中的
所有 LLRP 报文(提取 TCP 段、重组完整报文、判定方向)。

#### 单帧 hex

```powershell
# 默认 JSON 输出
dotnet run --project src/LlrpCli -- decode 043E0000000A --output json
# 渲染完整参数树
dotnet run --project src/LlrpCli -- decode 043E0000000A --output text
```

- `--output json`:一条 JSON,含 `protocolVersion`/`messageType`/`messageId`/
  `messageLength`/`model`/`rawHex`。
- `--output text`:渲染完整参数树。

#### pcapng 抓包

```powershell
dotnet run --project src/LlrpCli -- decode F:\\123.pcapng --output summary
dotnet run --project src/LlrpCli -- decode F:\\123.pcapng --output text
dotnet run --project src/LlrpCli -- decode F:\\123.pcapng --output json
```

- `--output summary`(推荐):每条消息一行——`RX`/`TX` 方向徽标 + 消息名 + ID +
  字节数 + 源 → 目的 `IP:端口`。单条解码失败以单行红色提示,不中断整体。
- `--output text`:先打单行摘要,再渲染完整参数树。
- `--output json`:整体 JSON,含 `capture`/`segmentCount`/`messageCount`/
  `matchingCount`/`filterMessageType`/ `messages[]`(每项 `direction`/`source`/
  `destination`/`hex`)。

方向语义(RX=设备→客户端,源端口 5084;TX=客户端→设备,按源端口判定)。

**按消息类型过滤**: `--message-type <数字>` 只解码命令码(MessageType)等于该数字的报文,
数字可直接查 LLRP 命令码(如 `RO_ACCESS_REPORT=61`、`KEEPALIVE=62`、
`CLOSE_CONNECTION=14`)。适用 `--output` 各形态;JSON 输出还会给出 `matchingCount`
与 `filterMessageType`。

### 6.4 validate — 校验结构完整性

只校验长度与结构,零副作用不写设备:

```powershell
dotnet run --project src/LlrpCli -- validate 043E000000000043
```

### 6.5 encode — 构造标准消息为 hex

```powershell
dotnet run --project src/LlrpCli -- encode get-rospecs --message-id 1 --llrp 1.0.1
dotnet run --project src/LlrpCli -- encode get-reader-capabilities --requested-data All --llrp 2.0
```

| 参数 | 说明 | 默认值 |
|---|---|---|
| `--llrp <VERSION>` | `auto`/`1.0.1`/`1.1`/`2.0` | `auto` |
| `--message-id <UINT32>` | 消息 ID,十进制或 `0x` 十六进制 | `1` |
| `--rospec-id <UINT32>` | ROSpec 消息所需的 ROSpec ID | 无 |
| `--requested-data <DATA>` | GetReaderCapabilities 请求的数据类型(随版本校验) | `All` |
---

## 🌐 7. 协议版本支持 (LLRP 1.0.1 / 1.1 / 2.0)

CLI 的协议版本能力取决于命令的实现层。实时 Reader 命令走 `LlrpReader`，
离线协议工具则直接使用 CLI 自己创建的 Codec 注册表，因此两者的覆盖范围不同。

### 7.1 实时功能 (Live):由 SDK 协商或强制选择版本

`connect` / `inventory` / `tag` / `monitor` / `settings` 等实时命令通过
`LlrpReader`（SDK 门面）与设备交互，协议版本由 SDK 在连接阶段协商：

```text
> connect 192.168.1.100 --llrp auto    # 自动协商（默认）
> connect 192.168.1.100 --llrp 1.0.1   # 强制 1.0.1
> connect 192.168.1.100 --llrp 1.1     # 强制 1.1
```

* `auto`（默认）：先建立 TCP 连接并以 1.0.1 Adapter 作为初始状态，然后发送
  LLRP 1.1 的 `GET_SUPPORTED_VERSION`。如果 Reader 声明支持 1.1，SDK 再发送
  `SET_PROTOCOL_VERSION(1.1)` 并切换到 1.1 Adapter；如果 Reader 明确返回不支持
  （或声明的最高版本低于 1.1），则保留 1.0.1。
* `1.0.1`：跳过版本协商，直接使用 1.0.1。设备可能在后续协议初始化或操作阶段
  报告不兼容，而不一定在 TCP 连接阶段失败。
* `1.1`：必须完成 1.1 版本协商；Reader 不支持、拒绝、超时或返回无效响应时，
  连接初始化失败，不会静默回退到 1.0.1。

成功切换后，SDK 的标准能力（Reader 初始化、Settings、Inventory、TagReport 和
标准 Tag Access）使用 1.1 对应的消息、参数和 Adapter。CLI 通常不需要区分版本，
但 1.1 目前属于可用基线，真实 Reader 型号/固件的互操作仍需单独验证；厂商扩展也
可能存在版本边界（例如当前 Impinj 扩展只在 1.0.1 下激活）。

### 7.2 离线协议工具 (Inspect/Decode/Validate/Encode):标准 Codec 已注册 1.0.1/1.1/2.0 + Impinj/Zebra

`inspect` / `decode` / `validate` / `encode` 直接操作 LLRP 报文（不连接设备），走协议层
（`LlrpNet.Protocol`）。CLI 在 `Helpers.CreateRegistry()` 中注册了标准 **1.0.1 / 1.1 / 2.0**
编解码模块与厂商扩展 **Impinj / Zebra**（Seuic 无 wire 包不注册）。

* `inspect` 只读 Header，任意版本帧都可显示协议版本、消息类型、消息 ID 和长度；
* `decode` / `validate` 按所选版本解码消息主体，未注册类型会得到 `UnknownMessage`；
* `encode` 支持 `--llrp 1.0.1|1.1|2.0`，按所选版本构造对应的消息、参数和枚举类型。

`decode` 额外支持 `.pcapng` 抓包解析（见 §6.3）。官方 ICG 与 `zebra.yml` 的参数级偏差
见 `docs/references/zebra/llrp-1.0.1-definition-drift.md`。

### 7.3 为什么两层能力不同

```
实时命令 → LlrpReader(SDK 版本协商) → LlrpNet(1.0.1 + 1.1 + 2.0 模块)
离线工具 → LlrpNet.Protocol 直连(注册表挂载 1.0.1 + 1.1 + 2.0 及厂商模块)
```

`LlrpNet` 已具备 1.0.1/1.1/2.0 的协议模型和编解码基础，`LlrpSdk` 已具备对应
Adapter 和自动协商能力；CLI 实时与离线命令都按显式版本选择协议模块，离线注册表
同时包含 Impinj 与 Zebra 扩展。2.0 的真实设备互操作仍需单独验收。

### 7.4 SDK 连接真实 1.1 Reader 时会发生什么

以 `LlrpReader` 为入口时，实际流程如下：

1. 建立 TCP 连接，状态进入 `Negotiating`，默认 Adapter 暂时为 1.0.1。
2. `auto` 或 `1.1` 策略发送 1.1 的 `GET_SUPPORTED_VERSION`。
3. Reader 支持 1.1 时，SDK 发送 `SET_PROTOCOL_VERSION(1.1)`，随后选择
   `Llrp11ProtocolAdapter` 并继续能力初始化。
4. 后续标准请求、响应、Reader Event、TagReport、Inventory 和 Tag Access 都按
   1.1 的消息/参数类型处理。

因此，连接一个实现正常的真实 1.1 Reader，预期结果是连接完成后状态为 `Ready`，
并在 1.1 Adapter 下运行。当前仓库的自动化测试主要覆盖 1.0.1 和虚拟 Reader；
1.1 的真实设备兼容性仍需要使用目标 Reader 执行硬件验收，不能仅凭 CLI 构建通过
就视为已验证。


## V3 independent operation commands

Interactive shell (requires an established Reader connection except reconnect):

```text
reconnect
configuration show [--json]
configuration edit
configuration validate <file>
configuration apply <file> --yes
configuration save <file>
inventory show
inventory edit
inventory validate <file>
inventory restart [--monitor live|frames|none]
inventory reports
inventory clear --yes
plan compile <settings-file>
plan show
plan start [--retain]
plan stop
plan release --yes
plan clear --yes
tag read-tid <selector> [--word N] [--count N]
tag write-epc <selector> <new-epc> --yes
gpi list
gpi status
gpo list
gpo set <port> on|off --yes
```

Configuration uses the canonical SDK settings JSON format with Inventory=null; applying it does not deploy inventory. Inventory show reports submitted intent rather than actual device readback; inventory edit prepares the inventory without starting it or writing device configuration. The combined settings commands remain available for full schemes. Scoped editors expose only the corresponding controls; vendor device settings not exposed by the interactive configuration editor can be edited in the canonical file.

Tag selectors accept bare EPC hex, epc:HEX, or tid:HEX. These are bit-pattern matches, not a guarantee of tag uniqueness. read-tid defaults to six words; write-epc uses the SDK PC-length-aware write and requires one to 29 complete words and explicit confirmation. Inspect the tag after an uncertain outcome before retrying. GPIO reads report the values actually returned by the reader; absence of returned ports is not evidence of absent hardware.

Plan compilation is local and the draft is tied to the current connection. plan start defaults to removing resources on stop; --retain preserves them. plan clear removes a stopped retained graph and discards the local draft. plan release only relinquishes local authority; inspect actual resources afterwards with sync. Reconnect establishes a fresh session and never automatically restarts inventory.


### V3 one-shot device operations

```powershell
llrp configuration show 192.168.1.100
llrp configuration save 192.168.1.100 reader.json
llrp configuration validate 192.168.1.100 reader.json
llrp configuration apply 192.168.1.100 reader.json --yes
llrp tag read-tid 192.168.1.100 E20000112233445566778899
llrp tag write 192.168.1.100 1234 --bank user --data ABCD --dry-run
llrp gpi status 192.168.1.100
llrp gpo list 192.168.1.100
llrp gpo set 192.168.1.100 1 on --yes
```

These commands accept --port, --llrp, --vendor and --output json|table after the host, default to JSON, and use the same device handlers as the interactive shell. JSON output is a single document containing success, exitCode and command/data or error/message. Exit codes: 0 success, 1 runtime or unsuccessful device operation, 2 usage, 3 validation. Configuration edit requires the interactive shell. Dry-run connects to the reader but does not write a tag. The previous inventory/status/caps and offline output contracts remain unchanged for now.

### 快捷设备配置与盘点草稿

```text
configuration get keepalive
configuration set keepalive 5000 --yes
configuration set keepalive off --yes
configuration get antenna 1
configuration set antenna 1 --power-index 80 --yes
configuration set antenna 1 --sensitivity-index 2 --yes
configuration set antenna 1 --power-index 80 --hop-table 1 --channel 1 --yes
configuration get events
configuration get event gpi
configuration set event gpi on --yes
configuration set hold-events on --yes
inventory get
inventory set --antennas 1,2 --session 2 --population 128
inventory set --mode 1000 --tari 6250 --report-every 10
inventory save reader.json
inventory prepare
inventory start
```

支持的事件：hopping、gpi、rospec、buffer-warning、reader-exception、rf-survey、aispec、antenna、connection-attempt、connection-close。设备 set 必须以 --yes 确认。其实际语义为读取 SDK 可表示的设备配置、合并、校验、完整配置下发，并不是原子的设备局部更新。功率、灵敏度均为能力表索引，不是 dBm；若读回缺少 RF transmitter 的三个必需字段，需要明确给出 --power-index、--hop-table、--channel。未知或 SDK 无法表示的厂商参数没有完整保留保证。

盘点 get/set/save 针对本地草稿，默认从已提交 intent 或 SDK 默认值初始化；不修改设备配置或 ROSpec。set 对整个合并后的草稿校验；选择部分天线时，删除不再选中的天线的 RF 覆盖配置。prepare 部署草稿但不启动；有未部署草稿时，start/restart 不得隐式启动旧图。显式 prepare/start --defaults 或 --settings <file> 成功后替换草稿。断开、重连及 clear 清理本地草稿。

单次调用示例：llrp configuration set 192.168.1.100 keepalive 5000 --yes；llrp configuration get 192.168.1.100 keepalive。支持共同连接参数及 JSON 输出。inventory set 是交互式会话草稿操作，不是跨进程持久状态。

### 专家资源与前台监控

```text
rospec add --id 100 --antennas 1 --session 2 --yes
rospec list
accessspec add --id 101 --rospec 100 --bank tid --word 0 --count 6 --yes
accessspec list
rospec enable 100 --yes
accessspec enable 101 --yes
rospec start 100 --yes
monitor live
rospec stop 100 --yes
accessspec disable 101 --yes
rospec disable 100 --yes
accessspec delete 101 --yes
rospec delete 100 --yes
sync
```

专家资源写操作必须明确提供非零 ID 和末尾的 --yes。AccessSpec add 目前只支持标准只读内存访问定义，默认匹配所有符合关联 ROSpec 条件的标签；创建时为 Disabled，不会自动启用。专家操作可能使 SDK 管理权失效；sync 读取实际 ROSpec/AccessSpec 定义，不清空 DesiredState。

`monitor live 30` 前台监控 30 秒；`monitor frames --type RO_ACCESS_REPORT` 按消息名称过滤实时帧；`monitor live --type KEEPALIVE` 查看心跳。退出监控不会主动停止盘点；连接断开时监控结束。重定向或非 ANSI 终端输出最终统计表，帧历史保留最近 2048 条、实时表格期间延迟输出最多 256 条，发生淘汰时提示。标签计数采用报告的 SeenCount（缺省时计 1），未提供的 RSSI 或天线号显示为未知。

### V3 单次设备命令 JSON 契约

status、caps、inventory、configuration、tag、gpi、gpo 的单次调用默认输出一个 JSON 文档。统一字段如下：

```json
{
  "success": true,
  "command": "configuration get",
  "exitCode": 0,
  "data": { "trigger": "Periodic", "intervalMs": 5000 },
  "error": null
}
```

设备操作/校验失败使用相应的非零 exitCode；异常返回 error、message 和可选 detail，资源冲突的 reason、roSpecIds、accessSpecIds 位于 detail 中。status/caps/inventory 的原顶层业务字段移入 data（V3 输出迁移）；例如 data.negotiatedVersion、data.maxNumberOfAntennas、data.tags、data.readerConfigurationApplied。单次盘点增加 data.droppedReports（SDK session 丢失报告数）。退出码 0=成功，1=运行或设备操作失败，2=用法错误，3=校验失败。离线协议 decode 保留自身协议文档格式，不使用设备命令信封。

### Settings 编辑器及应用结果

编辑事件通知时保留并预选已有设置；Review 显示 canonical ReaderSettings 中发生变化的字段路径，不显示具体值（避免意外输出访问密码）。设备天线编辑不会为缺失的跳频表或信道猜测默认值。

`settings apply --defaults --yes --json` 在实际部署及读回成功后输出结构化结果；校验失败或部署异常返回失败结果，不再提前输出 accepted。文件/语法错误仍走交互 Shell 错误提示。带 Inventory 的成功 apply 替换本地未部署草稿；仅配置 apply 不改变草稿和盘点资源。

虚拟设备支持 User Bank 写入与读回，但当前 VirtualTagStore 不支持修改 EPC Bank；EPC 写入命令失败时应检查结果和标签状态，不得将失败或丢失确认当作写入成功。

### 单次盘点取消和清理失败

单次设备命令支持 Ctrl+C 取消；与交互 Shell 的 monitor 不同，单次 inventory 取消后会清理已确认归本次操作管理的盘点资源。清理使用独立的 15 秒取消预算。若成功清理后取消，退出码为 1、error 为 cancelled；若断线、管理权丢失或设备拒绝清理，返回 error=cleanup_unconfirmed、detail.managedInventoryCleared=false，并包含可用的原始操作错误与清理错误。此时不能假定设备已停止或删除资源，应重新连接并 sync 检查实际资源，不自动按保留 ID 删除。强制终止进程或网络/设备故障不能保证远端资源已清除。

### Shell 输入与历史记录

双引号用于带空格的参数，未闭合引号或重复连接选项会报错。补全仅在行尾提供，避免覆盖其他参数。标签访问和 raw 命令不进入持久化历史；旧版历史文件中的敏感数据并非已安全擦除。离线 decode 的 text、summary、json 在交互式和单次调用中采用同一实现。断线后可使用 disconnect 释放旧本地会话；如果停止盘点失败，仍释放本地资源并返回错误，不能据此认定设备端已停止。重连不自动恢复草稿或盘点。
