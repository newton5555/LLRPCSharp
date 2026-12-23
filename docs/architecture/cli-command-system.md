# CLI 命令系统架构

> **Historical design and development record.** This file retains the original command-system design and implementation checkpoints. Items marked pending, old command names and test counts are not a current backlog. For current usage see [Reader Console](../guides/reader-console.md) and [C# CLI](../guides/csharp-cli.md); for the product contract see [ADR 0010](../adr/0010-v3-tui-product-boundary.md) and [current status](../status.md).

> 基准日期：2026-08-19

## 已确定的边界

`LlrpCli` 有三个入口，两个在线入口共用同一业务工作流：

```text
llrp inspect | decode | validate | encode ──► 离线 Protocol Codec

llrp inventory <host> ──► InventoryCommand ──┐
                                   ├─► ManagedSettingsWorkflow ──► LlrpReader SDK ──► Reader
llrp ──► Live Shell ──► Handler ───┘

Live Shell ──► LiveSessionContext
                              │
                              ├─ connect / disconnect / status / caps
                              ├─ settings / inventory / tag
                              ├─ rospec / accessspec / raw / sync
                              └─ monitor / frames
```

- 根 Spectre CLI 注册一次性在线 `inventory` 和离线 `inspect`、`decode`、`validate`、`encode`。
- 运行 `llrp` 进入 Live Shell；所有连接、配置、盘点、标签访问、资源管理和帧监控都在当前会话中完成。
- 根级 `inventory` 是面向 Agent 和脚本的有界工作负载：连接、加载 Defaults 或 Settings 文件、校验、Apply、盘点、Stop 和 Clear。它不复制 Settings 业务逻辑；Live Shell 里的 `inventory start|stop|status` 仍管理当前连接。
- `LiveSessionContext` 是在线状态的唯一所有者：Reader、Frame Observer、连接信息和托管资源状态均不跨会话泄漏；CLI 不维护独立的持久化 Settings 草稿。
- 连接后的 Frame Observer 默认立即渲染全部非标签 TX/RX 报文；`RO_ACCESS_REPORT` 由 Live 标签聚合消费（盘点期间通过 `InventorySession.ReadReportsAsync()`），只有显式 `monitor frames` 才按原始帧显示标签报告。SDK 报告出口互斥，CLI 不会同时排空 Session 和 Reader 级报告流。

`ManagedSettingsWorkflow` 统一 Settings 的来源解析、序列化、校验和 Apply。Live Handler 与根级 `inventory` 只负责各自的输入、连接生命周期和输出格式，避免两条实现随版本漂移。

## 分层职责

| 层 | 责任 | 不负责 |
|---|---|---|
| 根 CLI | 离线编解码；编排一次性 `inventory` 的连接、超时、结构化输出与退出码 | 实现 Settings 校验、协议编译或资源业务规则 |
| Live Shell | 交互输入、帮助、补全、会话生命周期、帧展示 | 复制 SDK 的协议业务逻辑 |
| Live Handler | 将命令输入转换为 SDK 请求，渲染结果与确认提示 | 直接编码标准/厂商报文 |
| `LlrpReader` | 连接协商、标准/厂商扩展、托管 ROSpec/AccessSpec、托管 Reader API | 终端会话草稿与 UI 状态 |

## 命令与会话规则

- `connect` 建立一次连接并执行版本/厂商策略；`disconnect` 或 `exit` 负责停止后台任务并关闭会话。
- `settings`、`inventory`、`tag`、`rospec`、`accessspec`、`raw`、`sync` 都要求 Live Shell 已连接。
- `settings edit` 从设备实况或 SDK Defaults 生成一次编辑输入，编辑结果通过 `settings save` 导出或通过 `settings apply <file> --yes` 写入；不维护跨命令的 `SettingsDraft`、`load` 或 `discard` 状态。`inventory` 只启动、停止或显示 Reader 已部署的 Inventory。
- `tag` 操作复用当前 Reader；若没有托管盘点，SDK 负责其临时 ROSpec/AccessSpec 生命周期。任何写入、擦除、锁定、销毁及含此类操作的序列均须 `--yes`。
- `settings show|edit|validate|apply|save` 是稳定的托管设置入口。只有 `apply [file] --yes` 或 `apply --defaults --yes` 写设备；Apply 后 Inventory 保持 Disabled，只有 `inventory start` 启动盘点。专家/Raw 写入后，带 Inventory 的 Apply 可直接重新接管；默认 PreserveForeign，显式 `--replace-all` 才全量替换；`sync` 只用于查询并采用设备现状。
- `rospec`、`accessspec` 与 `raw` 属于同一个专家协议控制面，连接 Ready 后无需 `manual` 命令即可执行。写入会提示 ObservedState stale、DesiredState retained；保留资源容量不足时 CLI 建议 `--replace-all`。
- 根级 `inventory` 默认使用当前 Reader 的 SDK Defaults，也可加载完整 Settings 文件；它强制立即启动并按 duration 结束。因为 Apply 会接管 Inventory 资源，必须使用 `--yes`。结束时清除托管 Inventory 资源，但不回滚 Reader 全局 Configuration。

## 自动化的后续边界

不要为每个 Live 命令增加对应的一次性根入口。自动化的稳定入口保持为有界根级 `inventory`；将来若需要多步骤自动化，再设计独立的 `run <script-or-yaml>` 批处理宿主，并继续复用 SDK 与共享工作流。

## V3 TUI formal integration (2026-12-10)

The earlier architecture description is historical. The accepted interactive product
contract is ADR 0010 rounds 1–4. Baseline: a76393a (SDK frozen at 2b9c624,
release safeguards at 685561a); initial TUI merge 33f8aa7. The one-shot JSON and
argument contracts remain unchanged. This table describes existing C# entrypoints
and intended business operation families, not a claim that the Rust product is complete.

| Operation family | Frozen SDK or existing protocol capability | Current C# entrypoints | Integration gap / test anchors |
| --- | --- | --- | --- |
| Connection | ConnectAsync, DisconnectAsync, ReconnectAsync, builder version/vendor options | connect, disconnect, reconnect; LiveConnectionHandler | Shared parser/builder first; Q17 replacement and generation-bound cleanup pending; ShellReviewTests, V3CommandWorkflowTests |
| Status | Reader connection/runtime/observed/resource state, identity, extensions | status [--full], StatusCommand | Shared ReaderStatusSnapshot; full refresh/presentation pending; DeviceJsonContractTests |
| Capabilities | RefreshCapabilitiesAsync, typed capabilities, vendor extensions | caps; CapsCommand | Structured projection and dynamic cached completion pending |
| Configuration | QueryConfigurationAsync, ValidateConfigurationAsync, ApplyConfigurationAsync, SetGpoAsync | configuration get/set/show/edit/validate/apply/save; gpi/gpo | Q18 temporary editor workflow and confirmation; QuickConfigurationTests, OneShotDeviceCommandTests |
| Settings | GetDefaultSettingsAsync, QuerySettingsAsync, ValidateSettingsAsync, ApplySettingsAsync | settings show/edit/validate/apply/save | Preserve combined configuration/inventory file semantics; FinalCliWorkflowTests |
| Inventory | PrepareInventoryAsync, StartInventoryAsync, StartPreparedInventoryAsync, RedeployInventoryAsync, StopInventoryAsync, ClearInventorySettingsAsync, RequestTagReportsAsync | inventory get/set/show/edit/save/validate/prepare/start/stop/restart/reports/clear/status | Q19 single intent, changed parameters and retained graph; trigger/attached data/vendor parameter coverage incomplete; InventoryWorkflowTests, InventoryFaultTests |
| Plan | CompileInventoryPlanAsync, StartInventoryPlanAsync, StopInventoryAsync, ClearInventoryPlanAsync, ReleaseInventoryPlanAsync | plan compile/show/start/stop/clear/release | Q20 versioned tree, import/export and local validation; no invented public ValidatePlan API; V3CommandWorkflowTests |
| ROSpec | IRoSpecService AddDefault/Add/GetAll/Enable/Disable/Start/Stop/Delete/DeleteAll | rospec add/list/enable/disable/start/stop/delete | Full typed definition editing, single/all distinction, confirmation; ExpertMonitorWorkflowTests |
| AccessSpec | IAccessSpecService Add/GetAll/Enable/Disable/Delete/DeleteAll | accessspec add/list/enable/disable/delete | Existing add is read-only; general typed definitions and delete-all pending; ExpertMonitorWorkflowTests |
| Resource authority | ObserveResourcesAsync, DeleteAllResourcesAsync, StartExistingRoSpecAsync, AttachInventoryAsync | sync; direct expert operations | Explicit run vs direct start, attach/detach, paired clear pending |
| Tag access | ReadTagMemoryAsync, WriteTagMemoryAsync, ReadTidAsync, WriteEpcAsync, LockTagMemoryAsync, KillTagAsync, BlockEraseTagMemoryAsync, ExecuteTagAccessAsync, ExecuteTagAccessSequenceAsync | tag read/write/read-tid/write-epc/lock/kill/erase/sequence | Share operations and parsers, explicit selection and credentials, risk policies; TagAccessCommandValidationTests, FinalCliWorkflowTests |
| Online protocol | IReaderProtocolAccess.SendAsync/TransactAsync/SendRawAsync/TransactRawAsync | raw send/transact | Typed generic message path pending; preserve exact raw bytes |
| Offline protocol | Existing registered codec, OfflineProtocolTool | inspect/decode/encode/validate | Share existing implementation; general tree construction pending; LlrpCliApplicationTests, ShellReviewTests |
| Observation | InventorySession.ReadReportsAsync, reader events, frame observer, report loss counters | monitor, frames | Single report consumer, bounded snapshots, independent view lifetime; ExpertMonitorWorkflowTests |
| Local interaction | No SDK dependency | clear/help/exit | Rust action registry, help, focus and scrollback; do not clear native history implicitly |
| Discovery | Independent CLI concern, no SDK core API | none | Separate optional discovery integration |

### Phase-one slice 1: connection input and status projection

A nonpackable LlrpCli.Core library now owns existing connection option parsing,
tokenization, version/vendor policy parsers and SDK builder configuration. Legacy
CLI rendering stays in LlrpCli; LlrpCli.Host uses the same parser/builder rather than
constructing its own limited reader. Shared ReaderStatusSnapshot projects known
connected-reader fields and preserves the one-shot status JSON shape. The private
NDJSON v2 status payload adds an optional reader snapshot (null when offline or
simulated); the current Rust display still consumes its original summary fields.

The current supported host connection syntax is the legacy connect host [port]
[--llrp VERSION] [--vendor MODE]. Canonical reader paths, aliases, reconnect,
switch confirmation and ownership-safe shared Reader lifecycle are next-slice
work. Do not claim Q17 is implemented by sharing a parser. The current host
inventory, queue and interaction architecture are still prototype behavior.

### Phase-one slice 2: shared reader lifecycle

ReaderConnectionSession in LlrpCli.Core owns the current reader and connection
options. Both legacy LiveConnectionHandler and SDK Host use the shared open and
close paths; presentation, frame observers and inventory cleanup remain host
responsibilities. The caller serializes operations. Failed opens dispose the
candidate; close releases the local reader even if remote cleanup cannot be
confirmed. Host reconnect creates a fresh connection without restarting inventory.
Repeated identical connect is a no-op; idle policy/endpoint replacement is allowed.
Active inventory blocks replacement until explicitly stopped or disconnected.
The legacy interactive CLI retains its existing command behavior. Host disconnect
clears report tasks and telemetry. Q17 confirmation UI and Q26 queued-generation
invalidation are not yet implemented.


### Phase-one slices 3–5: registry, capabilities and ordinary inventory

InteractiveCommandCatalog provides 13 registered Host operations with stable IDs, canonical paths, aliases and availability flags; it does not replace the entire legacy CLI command catalog yet. ReaderCapabilitiesSnapshot shares the typed capability projection across CLI and Host without changing the one-shot JSON shape. Host sends typed capability data and Rust renders a basic textual summary.

InventoryPatch moves to Core, including the shared antenna parser. InventoryIntentSession shares intent resolution and patch validation with the legacy CLI, while the TUI applies Q19's distinct single-intent workflow. Current intent is connection-scoped and may be edited during inventory without deploying; prepare deploys disabled, start explicitly uses current intent or attempts reuse of the unchanged confirmed ordinary graph, stop retains. PreserveForeign and caller-authored Plan boundaries remain enforced. Pending changes block reconnect/replacement; explicit disconnect resets intent. Host returns typed current/applied snapshots and pending/validation flags, rendered by Rust. No global configuration draft or final interactive form added. Remaining inventory commands, detailed diagnostics, dynamic parameter metadata, confirmation cards and queue generation semantics are pending.

See [handoff checkpoint](../archive/v3-development/v3-tui-handoff.md) and [status](../status.md) for verified tests and resume order.


### Phase-one Q19 continuation: reset, clear and Settings files

The current catalog has 17 operations. `inventory reset` validates reader defaults and changes local intent only. `inventory clear --yes` uses ClearInventorySettingsAsync, never a delete-all operation; it retains the current local parameters as pending for a later start and releases the Host report consumer only after successful SDK clear. `inventory load <file>` validates only the file's Inventory intent before updating local state; `inventory save <file>` exports current intent without device writes or changing pending status. Both use the shared ManagedSettingsWorkflow (moved unchanged to Core), preserving legacy CLI serialization and extension contributors. The explicit --yes syntax follows existing CLI clear grammar; final interaction confirmation is still pending. Prepared graph reuse versus redeploy is now covered by wire-level tests. Restart, status/reports, richer parameter metadata and editing remain pending.

### Phase-one Q19 continuation: restart, status and reports

20 registered operations. Restart requires an ordinary deployment confirmed by this intent session and an owned active inventory when the reader is not idle. Validate before stop, then stop/release the existing consumer and start through the normal latest-intent path. A failure after stop does not trigger automatic retry. Status is a typed projection, with nullable unknown observation/ownership facts, and explicit --refresh. Reports requests device-buffered data through the existing SDK transaction, shows total and up to 100 rows, and does not mix polled rows into live counts. Legacy CLI shares the report row projection and keeps its existing behavior. The final editor, validation diagnostics and advanced parameter coverage are still pending.

### Shared settings validation diagnostics

Core SettingsDiagnosticSnapshot preserves SDK code, severity, path and message. The private v2 Host result carries optional diagnostics for successful inventory intent operations that validate (set/load/reset/validate/prepare), and a typed settings_validation result for SettingsValidationException with the existing failed code. Rust renders the entire diagnostic set, including successful warnings; it does not implement SDK validation. Invalid changes do not replace local intent or the deployed graph. Successful start/restart warning projection and editor-specific presentation remain future work. One-shot CLI contracts are unchanged.

### Q19 standard advanced parameter metadata

InventoryAdvancedParameters defines advanced option grammar and metadata from one descriptor registry. Current/applied snapshots expose the value, kind, choices, unit and applicability, without the AttachedData access password. The TUI applies discriminator changes before dependent options and then delegates semantic validation to the SDK; local edits cannot deploy. Existing legacy CLI/expert grammar stays on InventoryPatch. Standard trigger types/relative parameters, AttachedData nonsecret fields, report trigger and all 12 report selectors are supported. The Rust rendering is generic and textual. UTC entry, secure credential input, remaining standard/vendor options, basic/capability-aware metadata and editor presentation are future work.

### Q19 vendor and capability-driven parameter hints

The advanced parameter registry includes typed Impinj scalar report options, nullable tag-population estimation and Zebra report selectors. Parsing rejects a vendor option without its active reader extension; snapshots expose only active vendor parameters, with nullable verified support from the existing Impinj capability catalog. Zebra support is not inferred from identity alone. Copy-on-write updates preserve untouched fields and extension keys. The SDK still compiles and validates all options; no automatic unverified override or raw protocol dependency in Core. Complex Impinj options remain pending. BasicParameters exposes seven existing field descriptors and bounded advertised choices plus selected RF mode Tari ranges; unavailable capability information is unknown. Rust displays metadata without guessing or reimplementing validation; final editor and dynamic completion are future work.

### Q19 local antenna RF and ordered filter edits

InventoryCollectionParameters manages targeted antenna RF rows and ordered Select filters using copy-on-write local patches. RF fields distinguish keep, none and numeric indices. Filter row commands add/set/remove/move/clear use one-based positions; state-aware target/action and partial-byte mask length are preserved. State-aware singulation is edited through the advanced registry, then the combined candidate is validated by the SDK. Current/applied snapshots include typed rows and capability-derived collection hints. Rust renders typed rows, not independent validation. This is interim command grammar and editor data, not the completed interactive editor. No device writes from local edits, no legacy or SDK contract changes.

### Q19 UTC, complex Impinj controls and start validation

Periodic UTC start parses explicit-offset ISO-8601 at microsecond precision and projects UTC, with none to clear. The SDK checks UTC clock capability and compiles wire timestamps. InventoryImpinjParameters isolates the public Impinj enum types in a CLI-only adapter, with an explicit private project reference; all controls remain typed SDK settings. Complex options use local structured patches. Optimized-read rows preserve existing credentials and project only nonsecret fields, new rows use zero; no plaintext credential input or automatic unverified overrides. StartWithValidationAsync returns the session and successful SDK validation, and Host start/restart project the current/applied intent and diagnostics without creating another report consumer. Final secure input and editor remain pending.

### Q19 simplification decision

The user rejected the standalone Gen2 tag password panel and separate IPC; the implementation was reverted. Use the ordinary RFID settings parameter model instead. Ordinary access-word field migration is outstanding; SDK serializer behavior and the previous inventory snapshot are unchanged. Continue shared business migration before final editor work.


### Q18 configuration and targeted GPIO operations

Interactive configuration set/apply previews a validated candidate and field diff. --confirm TOKEN repeats the exact command and recomputes a fingerprint over connection, operation, arguments, current supported configuration and candidate. Fresh read before applying detects drift; no atomic compare-and-set guarantee. A confirmed full supported configuration write is followed by readback, with separate unconfirmed/mismatch/unavailable outcomes and no automatic retry. No persistent draft. GPIO list reads reported ports; missing reports do not prove absent hardware. GPO set previews and confirms only one port; SDK SetGpoAsync sends targeted GPOWriteData rather than replaying configuration, with explicit verification. Existing legacy CLI grammar and JSON remain independent. Formal confirmation UI and vendor field metadata are pending.


Q18 vendor configuration fields are typed SDK extension patches, scoped to active Impinj/Zebra extensions, with read-only facts kept outside writable settings. Configuration metadata reports advertised indexed choices with completeness/unknown markers and observed GPIO ports. The post-ack readback classifier is shared by configuration and GPO; unavailable and mismatch outcomes do not retry. Formal editor and physical acceptance remain deferred.


### Q20 Plan lifecycle slice

InventoryPlanSession owns a local definition distinct from ordinary inventory intent and a connection-bound acknowledged deployment claim. Compile/show do not deploy. Explicit --replace is required for local replacement; a retained claim must be cleared or released first. Start --retain reuses only the matching confirmed retained graph via SDK StartPreparedInventoryAsync. Stop/remove and retain follow SDK lifetime; release sends no deletion, clear does not delete foreign resources. One Host report consumer. Exact encoded definition is projected for inspection; versioned import/export, tree editing and local validation remain pending.


Q20 Plan file schema is private CLI v1 (llrpcsharp.inventory-plan), exact version plus complete ROSpec/AccessSpec hex. Decode/encode roundtrip with the active registry, local disabled/root/ID/reference/advertised capacity checks, size/count limits and explicit overwrite/replacement. No deployed state or connection identity serialized; no device acceptance claim. Tree editor remains separate.


Q20 typed Plan tree uses generated protocol constructor fields, not an independent editable schema. Paths are case-sensitive and zero-based. Bounded projection exposes existing scalar types and enum choices, collections and opaque/absent nodes. Scalar edits rebuild the path immutably; commit to local definition only after structure and exact codec validation. Structural collection edits, compound edits and the formal TUI tree editor remain pending.


Q20 plan edit supports bounded ordered local transactions separated by --then, with typed scalar edits, collection insert/remove/move and parameter replacement/optional unset. Parameter values are copied from an existing path or decoded from exact active-registry hex. The complete candidate is validated and snapshotted before publication. Invalid transactions do not change the previous definition. Formal UI, additional graph semantic checks and intermediate complexity bounds remain separate.


Q20 closure adds advertised graph cardinality and antenna limits plus expanded-tree complexity bounds. A thrown SDK Plan transition marks local authority review_required, conservatively including preflight failures; never infer cleanup from absent claim. Further local mutations are blocked until explicit release or connection discard. No automatic retry. Physical acceptance and final editor/confirmation/queue design remain separate.


### Q21 direct expert resource operations

ExpertResourceWorkflow shares legacy shortcut parsing, list queries, SDK-compiled resource creation and targeted direct control. Lists project bounded typed IDs, state, target and managed/reserved hints. Mutation requires an explicit nonzero ID and provisional --yes, no existing Host report session or unresolved Plan review. SDK remains authority for resource conflicts and stale observation. Direct start does not create a report session. SDK-controlled run, observation attach/detach, parameter tree and file-based creation remain next; Q24 confirmation policy is still pending.


Q21 expert sessions distinguish direct rospec start (no local stream), rospec run (AttachedControl) and rospec attach (ObservationOnly). Both SDK session types reuse the single Host report consumer. Targeted stop requires matching control mode and ID; detach requires matching observation mode and ID and sends no execution mutation. Ordinary inventory stop/restart/clear cannot operate on expert sessions. Observer disconnect preserves device execution. Inventory status reports mode and target separately from applied definition ownership.


Q21 independent resource trees reuse the PlanParameterTree immutable multi-root engine with a single version-specific root. Observed trees are read-only; one local connection-scoped draft per kind can compile, copy Disabled, edit atomically, import/export exact resource bytes, add explicitly or clear locally. No fake Plan, automatic deployment or definition ownership. Standalone AccessSpec targets are not constrained to a local ROSpec. File schema llrpcsharp.expert-resource v1 preserves exact bytes and type/version. SDK handles device resource ownership. Stronger confirmation and fault acceptance are still pending.


Q21 expert mutation review records failed target/action and blocks subsequent graph-changing operations until a fresh synchronized observation and explicit review acknowledgment or disconnect. Review only queries resources; it does not infer the previous mutation outcome or adopt/delete resources. Plan and standalone resources share per-resource capacity checks. Strong confirmation and queue contracts remain separate.


Q22 tag reads share the existing CLI request/options and SDK read workflow. Explicit EPC/TID matching is required; observed tag candidates are assistance only and cannot prove uniqueness. Results distinguish requested selection/range from actual tag report and operation result, with bounded word projection. The SDK owns temporary access resources; expert attached sessions and unresolved resource review are rejected. Mutation confirmation/sequence and final target picker remain separate.


Q22 mutations use explicit selectors, typed request previews, random one-use connection/args/state-bound confirmation, two-minute expiry, no automatic retry, and a local review gate after incomplete or uncertain results. Read-only sequence requires no confirmation. Acknowledgment describes SDK operation results, not independent tag readback or unique tag proof. Review only acknowledges inspection; SDK resource observation must synchronize before acknowledgment. Legacy CLI grammar remains separate. Q24 general confirmation, final UI and history/queue contracts remain pending.


### Q23 offline protocol frame tools

ProtocolCodecTools is shared by legacy Helpers and the interactive OfflineProtocolWorkflow. Offline inspect/decode/validate/encode/tree/edit do not require a reader. The shared message/parameter tree engine accepts an explicit codec registry. Exact frame hex is preserved, opaque unknown/custom frames are read-only, and explicit typed edits produce a new encoded frame only for known exact-roundtrip inputs. Offline structural validation is not device acceptance. PCAP and online transaction paths remain pending.


Q23 scope: offline hex strings only; PCAPNG remains in legacy CLI at user request. Online typed queries use the negotiated version and SDK message ID allocator; response hex is re-encoded. Exact raw transact/send preserve bytes and require negotiated version, nonzero message ID and (for transact) explicit response type. Non-read-only effects require one-use confirmation and subsequent explicit resource review even on successful transmission. No automatic replay or inferred resource authority. Broader typed operation support, stricter read-only classification, response status and strong destructive confirmation remain to review.


Q23 online query coverage includes GET_ROSPECS, GET_ACCESSSPECS, GET_READER_CAPABILITIES and GET_READER_CONFIG. Raw direct read-only admission requires an exact known standard request/response pair with no custom query parameters. Standard direct LLRPStatus is projected explicitly; a nonzero code is a failed response, opaque status remains unverified. Raw connection lifecycle and known bulk destructive operations are not admitted through the provisional confirmation path. Q24 must address general risk classification and strong confirmation, including destructive nested raw effects. Offline hex strings only; PCAPNG deferred.


Q24 first slice: OperationConfirmation is a Host-scoped shared one-pending-challenge ledger. Random tokens expire after two minutes, bind exact connection/action/arguments/risk/state and are consumed once even on mismatch. Configuration/GPO bind fresh before/candidate. Strong tag operations (Kill/permanent lock including sequences) additionally require the exact target-specific authorization phrase. Other dispatched commands invalidate the challenge. Routine resource commands/deletion/Plan clear policy, raw nested destructive effects and general catalog metadata remain pending.


Q24 expert routine control uses explicit nonzero ID directly (legacy --yes compatibility for routine controls only); targeted deletion requires shared confirmation, binds fresh exact target and related AccessSpec definitions plus authority context, and calls only the selected SDK resource deletion. No bulk delete, no --yes bypass, and no atomic compare-and-set claim. SDK ownership and mutation review remain authoritative.


Q24 scoped clear distinguishes local-only clearing/release from device deletion. Deployed clear binds a fresh observed exact managed graph, linked resources and deployment context to one-use confirmation; SDK still verifies authority before deletion. Inventory retains local intent; Plan clear discards definition; release only relinquishes authority. No --yes authorization for deployed clear.


Q24 embedded AccessSpec risk checks at draft deployment and graph activation classify known reads, reversible mutations, irreversible and opaque operations; confirmation binds exact definitions and observed context. Raw opaque effects require strong authorization, and raw resource activation paths with embedded risks must use dedicated resource workflows. resources delete-all is the explicit strongly confirmed SDK ReplaceAll deletion path; no implicit destructive takeover, no --yes bypass, no automatic restart. Graph observation is not an atomic device lock. The Host catalog advertises riskPolicy; full dynamic metadata and terminal presentation remain Q25-Q27.


Q25 first slice: Host hello provides advisory typed parameter metadata and completion source identifiers. Rust derives bounded candidates from typed results and static choices, scoped to current connection and local freshness, never triggers per-keystroke device I/O. Existing Grok suggestion controller remains responsible for presentation and acceptance. Complex parameter coverage, availability and full cursor/quoted-input behavior remain pending.


Q25 generic hints annotate connection requirements and existing riskPolicy; vendor-specific completion postponed by user. Q26 first slice retains and pauses waiting commands on failure, review/preview, cancel or connection change; queued rows carry local context generation. Explicit review/resume rebinds current context, old confirmation commands must be edited or removed. Cancel is not inventory stop. Host-authoritative generation/recovery admission remains to implement.


Q26 revised by user: previous queue-first implementation is superseded. One explicit SDK request at a time; editable unsent draft only, no auto-dispatch or task queue. Busy Enter retains input, completion/cancellation requires fresh manual Enter. Connection-event draft review and existing Host/SDK authority guards remain. Ctrl+C cancels only safe active operation and preserves draft; queue management UI and commands removed.


Q27 first slice: typed confirmation fields drive the inline review helper; /confirm only constructs a draft, strong authorization remains manual, and no request is sent until explicit Enter. Helper invalidates on device dispatch/context change/expiry; Host retains authoritative validation. Structured error results retain typed partial outcomes alongside failure code/text. Native scrollback is preserved.


Q27 reusable result layout: typed result sections render aligned plain-text tables at adequate widths and key/value records when narrow, preserving identifiers and values. Configuration differences retain full state and diagnostics. Plan/expert/protocol field rendering shares canonical paths and field metadata. Native scrollback and existing block viewer remain; interactive tree browsing is a later slice.


Q27 typed tree browser: /tree opens latest successful nonempty typed tree snapshot using the existing block viewer. Stable path identity supports folding loaded descendants and explicit full-path copy; search and native scrollback remain. No automatic I/O or mutation, no standalone editor. Refresh by explicitly running a tree command.


Q27 tag monitoring uses a bounded 32-EPC telemetry sample (5 inline rows), explicit tracked/sample labels and fixed snapshot selection through the existing palette. /tags and /tags write prepare explicit read/write drafts without dispatch. EPC match is not proof of physical uniqueness; Host validation and confirmation remain authoritative. Clear samples and picker on connection change.


Q27 responsive console layout shares one height budget between viewport and renderer. Prioritize editor and operation status, reserve optional telemetry only when interaction overlays do not compete. Width-aware status preserves data-loss warnings, narrow tag table drops optional columns, and confirmation uses theme warning color.


Q27 acceptance polish blocks Enter/Tab acceptance when history or completion selection is not visible. Tag-picker labels may abbreviate the display but retain the complete selected EPC. Confirmation length validation includes authorization text and follows the Host UTF-16 length boundary.
