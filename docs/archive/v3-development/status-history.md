> **Historical archive.** Exact prior status snapshot from `master` at `7996f99`, with only relative Markdown links rebased for this directory. The old current-status section is included for provenance. Do not treat any dated entry, pending issue or test count as current. See [current status](../../status.md), [released API guide](../../guides/v3-public-api.md) and [release checklist](../../releases/v3.0.0-checklist.md).

# 当前状态

## V3 release status

`3.0.0` is the released V3 stable version, tagged `v3.0.0` on `a801a60`; `3.0.0-preview.1` from `0aebe05` remains the previous baseline. GitHub Release and four public NuGet `3.0.0` packages are published; Release & Publish workflow run `49739890514` passed all jobs. Local final-candidate gate: Release build 0 warnings/errors; 16 non-hardware test projects 1023/1023; Rust 441×2; 15/15 ConPTY/IPC scripts and packaged win-x64 LanguagePty/PackagePty passed; four-package isolated consumer passed on virtual 1.0.1/1.1/2.0; read-only LiveSmoke passed on R420 (6.4.1.240) and FX9600 (3.32.37.0). Hardware acceptance evidence remains recorded from candidate `96f179c` (R420, FX9600 and the R420 Force101 standard-device disposition) in the [interoperability record](../../acceptance/reader-interoperability.md); resource ordering differences are in the [compatibility guide](../../guides/compatibility.md). The V3 site subtree is published under `docs-site/v3` via the `master` Pages workflow. The [official site](https://yankai0227.me/LLRPCSharp/) and its English root entry now redirect to V3; the historical V2 site is archived under `docs-site/v2`, with compatibility redirects for the previous deep URLs.

The Rust Reader Console and its private Host are integrated into the released V3 mainline (merge b66a648). The WinForms sample now builds each finite inventory from the displayed UI (f0b2a3a), supports manual settings JSON and never automatically restores a displaced definition. Neither change expands the frozen SDK public API.

See the [release notes](../../releases/v3.0.0.md) for the package/platform matrix and [interoperability evidence](../../acceptance/reader-interoperability.md) for the tested hardware boundary. Earlier development notes below are historical snapshots, not current blockers or promises of cross-device support.


## Historical development evidence (pre-release snapshots)

The dated sections below preserve development evidence. They do not override the released status above; open work is maintained in [roadmap.md](../../roadmap.md).

## V3 TUI acceptance candidate (2026-12-13)

Ordinary embedded-access previews share a bilingual AccessSpec, ROSpec, risk and operation table with the review dialog. Strong authorization retains its verbatim transcript. The GPIO output list supplies connection-scoped port candidates to gpo set. Scoped clear previews share the resource/action table between the transcript, details and confirmation review. Startup help and launcher errors use the selected language before Host resolution. SDK and simulation help use bilingual tables. Simulation command IDs localize nine command descriptions and operation feedback. Simulated frame detail renders the supplied data as offset hex and preserves the native transcript. SDK help detail includes a parameter table with original option names, localized meanings, units and literal choices. Completion, F4 draft questions and advanced inventory results share the same resource keys. The SDK Host catalog replay checks 81 operation descriptions and 254 parameter declarations against the actual hello message.

Diagnostics distinguishes invalid headers, undecodable bodies, projection failures and successful decoding without fields. Capture counters follow the current UI language even after capture stops. Diagnostics filters use captured metadata and borrow retained text. The l key temporarily groups observations by session, stream and nonzero message ID. Esc returns to the prior filter. Truncated and length-mismatched frames remain available as hex without requesting parameter decode.

Result details sort by Reads descending, resource ID or EPC ascending, then fall back to the first numeric column when none of these keys exist. Missing numeric values follow measured values. Sorting preserves the active section and leaves the reported order intact in the original. The /tags picker and Dashboard use the same contiguous case-insensitive EPC filter. F5 moves from the sample to all tracked tags with the same query when supported. Dashboard tag detail supports arrow, page, Home/End and wheel navigation while keeping the selected EPC. Command, tag and shortcut search share a display-cell measured query field with a separate result counter.

Chinese operation results distinguish acknowledged writes, matching readback, unavailable or mismatched readback, uncertain tag operations and inspection acknowledgements. The empty tag review omits placeholder target fields.

The private Host result envelope provides optional messageId values for session preconditions, busy requests and empty inventory clears. Connect and reconnect results include the negotiated protocolVersion. The Chinese console retains original errors alongside localized guidance. Older hosts and unknown IDs fall back to the original text.

Chinese structured results now localize protocol headers, configuration groups, radio settings, plan lifecycle and resource session messages. Group ordering uses stable keys. Authorization previews retain the original Host warnings alongside localized guidance. Unknown outcomes fall back to the original text.

[Windows Terminal, clipboard, reader and regression evidence](../../images/tui-q30/tracked-acceptance.md). The current win-x64 self-contained build (llrp.exe SHA-256 prefix 906A40E19908) passed package startup/shutdown and the earlier complete debug run passed all 15 interaction scripts. The Chinese loss warning no longer crashes the status line. Windows Terminal verified live and stopped views at the 10,000 EPC tracking limit, including filtering, language switching and all four clipboard formats. The packaged Host capacity test passed on virtual 1.0.1, 1.1 and 2.0 readers. Windows native clipboard copying now avoids an injected BOM for EPC, CSV, Markdown and plain-text copies. Verified exact clipboard text for a 124-character EPC and all four table formats. Both Rust configurations passed 440 tests each. Packaged ConPTY passed live loopback report capture, decode, clear and continued inventory. R420 read-only link navigation, filter restoration and language switching with retained observations passed. The non-hardware .NET rerun passed 1,005 tests. Catalog replay covered 88 responses in both languages at four widths. R420 read-only backpressure checks passed with 64 retained pairs, 12 capacity evictions and zero other drops. Streaming physical inventory capture and Zebra qualification remain outstanding. No complete localization claim for Host prose or third-party error text.

## V3 TUI structured frame details (2026-12-13)

Selected complete frames support local parameter inspection using the existing version-aware codec, capped at 128 fields. Loopback 1.0.1, 1.1 and 2.0 checks covered reader notifications, tag report parameters and malformed bytes. Additional Chinese UI coverage includes typed status codes, parameter kinds, inventory headings, field changes, and table feedback. Dashboard regression covers 10,000-row export and filtered selection across sizes.

## V3 TUI language switching (2026-12-12)

Use /language to toggle or /language zh-CN and /language en-US to persist a choice. Precedence: --lang, LLRP_TUI_LANG, saved preference, English. LLRP_TUI_CONFIG_DIR isolates the preference file. Canonical SDK commands, options, protocol names, raw details and authorization phrases stay intact. Localized SDK catalog descriptions, control labels, Dashboard, review choices, common results and capture controls are in place. Earlier history retains its original language. Some Host prose, technical details and secondary prompts remain English. ConPTY verifies runtime switch, Chinese search, saved setting and launch override.

## V3 TUI wire diagnostics (2026-12-12)

[Capture controls, bounds, known gaps](../../agents/v3-tui-diagnostics.md). SDK observer and typed IPC available. Default Rust tests 425 passed. Three virtual protocol versions passed wire and tracked-view checks. Hardware load qualification remains separate.

## V3 TUI tracked inventory (2026-12-12)

Rust controller input, focus, command dispatch, Host events and rendering now have separate modules. SDK Dashboard Tags fetches all tracked EPCs (up to 10,000) on demand using atomic revisioned pages, with local sort, filter, copy and draft selection. Stop retains rows until a new inventory or disconnect. Inline telemetry and the /tags picker still use the top 32 sample. Untracked reads are not reconstructable. Test-TuiTagView.py verified 238 tracked, 129 changed, stopped snapshot equality and disconnect reset on loopback. Rust default 423 passed and SDK ConPTY passed.

## V3 TUI local UI verification (2026-12-12)

[Implementation 7fcb402 and 81-path acceptance matrix](../../images/tui-q30/acceptance.md). Both Rust configurations passed 421 tests each. Separate catalog replay covered 83 loopback responses, including 12 preview paths. All 13 PTY scripts passed. Windows table copy supports Unicode text and rich HTML for TSV and HTML. A live R420 check and separate 1,024-tag loopback stress run are recorded with their build identifiers. Hardware qualification and real Diagnostics remain separate.

## V3 TUI resource review and Dashboard (2026-12-12)

Fullscreen scoped takeover reviews show the Host warning and a resource grid, distinguish removal from related resources, and default to Cancel. The approval gate still requires contiguous review after resize. Dashboard Overview scrolls and reports loss counters. Tags supports sortable headers, EPC-based row selection, Enter or double-click for local details, and TSV, CSV, HTML source or Markdown export of the filtered retained sample. The sample is bounded and may exclude tracked tags. Rows beginning with a table border are rejected locally at prompt submission.

[Windows Terminal reader checks](../../images/tui-q30/result-audit.md#resource-review-and-live-tags)

## V3 TUI inline tables and tips (2026-12-12)

Fullscreen command output now draws bounded table grids. Up to five records use row rules when the transcript has at least 18 lines. Taller tables keep a header rule and outer border. At narrow widths the renderer can switch to stacked fields. On supported mouse terminals the action row below each table copies all retained rows as TSV, CSV, HTML source or Markdown. At less than 30 usable cells the action row is hidden. Keyboard access remains available via F4, c on a table and 1–4. The tip row follows reader state without a timeout. A disconnected SDK session shows connection syntax. After connection it suggests commands until the next dispatch. Inventory transitions, pending intent and available trees supply contextual actions. Ordinary connected results leave the row empty. Editing, history, active commands and reviews take precedence. Copy feedback clears on the next keyboard input.

[Windows Terminal captures and checks](../../images/tui-q30/result-audit.md#inline-table-follow-up)

## V3 TUI command audit (2026-12-12)

The [command matrix and visual checks](../../images/tui-q30/result-audit.md) cover the 81 canonical catalog paths by source review and a subset by execution. Rust now groups configuration and inventory data, renders frame headers and Plan properties, and supports section navigation, tree connectors and whole-table clipboard formats. F4 opens the latest retained result and Esc returns to the prompt. Popup footers show contextual actions. An idle GET_REPORT timed out on 192.168.40.87. No SDK, Host or Diagnostics integration changes.

## V3 TUI result presentation (2026-12-12)

In fullscreen mode, F4 at an empty prompt opens the latest retained structured result. Use Tab and Enter for a historical block, r to switch between original and formatted rows, and F3 for fullscreen detail. Table detail uses the same cell layout as the transcript. Generic tables preview 12 records with a count. The former 18-line block cutoff is gone. Capabilities summarize RF groups, inventory get compares basic settings and counts advanced parameters, and inventory status keeps session properties above detailed intents.

The transcript renders configuration changes in columns, validation diagnostics by field, completed tag operations by OpSpec, and tag reads in eight-byte lines with hexadecimal offsets. Confirmation flows, Host and SDK are unchanged. The original output remains subject to existing retention and redaction limits.

Windows Terminal, 1113 × 627 client area, loopback virtual LLRP 1.0.1 reader — [capabilities](../../images/tui-q30/result-caps.png), [F4 detail](../../images/tui-q30/result-detail.png), [inventory get](../../images/tui-q30/result-inventory.png), [advanced parameters](../../images/tui-q30/result-advanced.png), [running status](../../images/tui-q30/result-status.png), [original output](../../images/tui-q30/result-original.png). Both Rust configurations passed 405 tests each and the SDK loopback PTY flow passed. Switch to English input if the IME consumes r. Remaining work includes localized headings, column metadata independent of labels, structured configuration snapshots and field-level inventory grouping. No physical-reader acceptance or new Grok comparison claimed.

## V3 TUI — open real Diagnostics integration issue (2026-12-12)

Source review at `6f63954`: the independent Diagnostics browser exists, but real SDK Host frame capture and controls are not wired. SIM frame/diagnose events and ordinary inventory telemetry are distinct. Empty events during physical inventory are consistent with the current implementation. See [open issue and acceptance gates](../../agents/v3-tui-diagnostics.md). No hardware acceptance or new runtime test claimed.

## V3 TUI explorer launch (2026-12-12)

Direct Explorer launch in Windows Terminal selects Unicode for interactive stdout even when TERM, TERM_PROGRAM and WT_SESSION are absent. LLRP_TUI_ASCII still forces ASCII. The welcome mark uses three concentric wavefronts in Unicode dot characters and a separate ASCII drawing. Publish-InlineTui.ps1 stages and validates the package before replacing artifacts/llrp-tui/win-x64. Both Rust configurations passed 400 tests each. [Current welcome capture](../../images/tui-q30/welcome.png).

## V3 TUI — Q30 local rendering checkpoint (2026-12-12)

Fast-forwarded feature/v3-tui to fa93a40. Verified implementation HEAD 18b0dc483805dcd167b894aa904855a61ad90326 after 33523ac, 3e12059 and b8b6720. This pass supersedes earlier presentation checkpoints. Fullscreen history uses command bands and typed cell tables. Dashboard overlays the console. Diagnostics retains a separate event stream and passive updates preserve focus. SDK and Host business sources unchanged.

Host and both Rust builds passed, 399 tests per feature configuration, all 13 ConPTY scripts including self-contained packaging, 7 IPC checks and 9 loopback checks. [Layout](../../agents/v3-tui-q30.md) · [8 Windows Terminal captures, commands and differences](../../images/tui-q30/README.md) · [Verification output](../../images/tui-q30/verification.txt). Local candidate under artifacts/llrp-tui/q30-18b0dc4. No hardware acceptance, release or visual freeze.

## V3 TUI formal development: Q27 final automated acceptance (2026-12-11)

Production console wording, invisible selection protection, long EPC display and confirmation-length boundary; visible picker text snapshot. CLI 201/201, Rust 324/324 both, nine protocol-version loopbacks, IPC and all eight SDK/SIM/focus/cancel/palette/search/block/theme PTY suites passed. Physical reader, visual screenshot and package acceptance pending. SDK frozen; no commit/release.

## V3 TUI formal development: Q27 responsive console polish (2026-12-11)

Shared viewport/row budget, optional telemetry, compact status with loss priority, theme warning confirmation. Rust 323/323 both, SIM/SDK/modal/cancellation ConPTY passed. Visual/physical acceptance and final regression/package pending. SDK unchanged; no commit/release.

## V3 TUI formal development: Q27 live tag sample picker (2026-12-11)

Bounded 32 EPC telemetry sample, 5-row inline display, /tags read and /tags write snapshot picker prepares draft only. Explicit sample/last sample status and connection reset. Host build clean, Rust 321/321 both, SDK ConPTY and nine loopbacks passed. Visual polish/final verification next. SDK unchanged; no commit/release.

## V3 TUI formal development: Q27 parameter tree browser (2026-12-11)

Typed /tree snapshot, existing block viewer folding/navigation/search/path copy. Rust 320/320 both, SDK ConPTY tree opening and return to command input passed. Loaded nodes only, explicit fresh tree query; live tag monitoring and visual polish next. SDK unchanged; no commit/release.

## V3 TUI formal development: Q27 reusable result layout (2026-12-11)

Typed resource/tag/report tables and configuration differences; width-aware key/value fallback; common field tree renderer. Rust 319/319 both, SDK ConPTY including actual tag table header, diff and scope checks passed. Interactive tree browsing and live monitor improvements remain. SDK unchanged; no commit/release.

## V3 TUI formal development: Q27 inline confirmation first slice (2026-12-11)

Typed inline confirmation helper, /confirm prepares draft only, manual strong phrase, failed typed result detail retained. Rust 317/317 both, SDK ConPTY virtual GPO confirmation/readback passed. Tables, trees, diffs and realtime UI remain. SDK unchanged; no commit/release.

## V3 TUI formal development: Q26 simplified execution (2026-12-10)

User approved superseding queue design with one explicit in-flight command and editable unsent draft. Removed queue panel/commands and auto-dispatch; busy Enter retains draft, cancel preserves it, connection change requests review. Rust 314/314 both, SDK and cancellation ConPTY passed. Modal test adjusted for help focus; final IPC/modal check pending. SDK unchanged; no commit/release.

## V3 TUI formal development: Q26 queue first slice (2026-12-10)

User deferred vendor-specific completion. Queue pause/retain/review/resume and local connection generation; cancel retains waiting commands; command connection/risk hints added. Rust 320 both and ConPTY/Cancel passed first slice, hint regression pending checkpoint. Host-authoritative generation and recovery flows remain. SDK unchanged; no commit/release.

## V3 TUI formal development: Q25 conditional metadata and cursor-aware completion (2026-12-10)

Expanded tag/configuration/draft/Plan/protocol metadata and dynamic RF/vendor/tree candidates; conditional field choices and token-local cursor completion; CLI 201, Rust 318 both, nine loopbacks and actual SDK ConPTY parameter selection passed. Active vendor inventory, availability and remaining completion polish pending. SDK unchanged, no commit/release.

## V3 TUI formal development: Q25 first metadata/completion slice (2026-12-10)

Host structured parameter metadata and Rust metadata-driven static/cached value completion, 81 commands. Nine loopbacks, Rust 317/317 both, existing ConPTY passed; C# baseline 201 from Q24. Further parameter coverage, availability, freshness interaction and terminal-specific completion tests remain. SDK unchanged; no commit/release.

## V3 TUI formal development: Q24 risk policy closure (2026-12-10)

Embedded access and raw risk gates, shared confirmation metadata and dedicated strongly confirmed bulk delete; 81 operations. CLI 201/201, Rust 315/315 both, nine three-version loopbacks including bulk and embedded previews, ConPTY/IPC/cancel passed. Q25 metadata/completion next. Physical acceptance and final cards pending. SDK unchanged; no commit or release.

## V3 TUI formal development: Q24 scoped clearing (2026-12-10)

Plan/inventory clear preview/confirmation for deployed graphs; direct local-only clearing and authority release. 200 CLI, 315 Rust per configuration, nine loopbacks and SDK ConPTY passed. Remaining Q24 embedded access/raw risk and policy metadata. SDK unchanged; no commit or release.

## V3 TUI formal development: Q24 expert deletion and routine control (2026-12-10)

Routine explicit-ID controls direct, individual deletion via shared confirmation bound to fresh observed target/linked resources. CLI 200/200, nine loopbacks passed; Rust/ConPTY regression checkpoint pending. Plan/inventory clear and embedded access/raw risk review remain. SDK unchanged; no commit or release.

## V3 TUI formal development: Q24 confirmation service first slice (2026-12-10)

Shared one-use time-limited confirmation ledger for configuration/GPIO/tag/protocol; strong target-specific authorization for Kill/permanent lock including sequences. CLI 197/197, Rust 314/314 both configurations, nine loopbacks and SDK ConPTY passed. Resource and Plan confirmation migration/raw risk refinement still pending. SDK unchanged; no commit or release.

## V3 TUI formal development: Q23 protocol command-layer closure (2026-12-10)

Four typed standard query shortcuts; strict raw query classification, explicit LLRPStatus, lifecycle/bulk destructive raw restrictions and active inventory preservation. 80 commands, CLI 194/194, nine loopbacks passed; final terminal regression pending checkpoint. PCAPNG deferred by user. Q24 confirmation next; final UI and physical acceptance remain. SDK unchanged, no commit or release.

## V3 TUI formal development: Q23 online protocol first slice (2026-12-10)

User deferred PCAPNG migration; original CLI unchanged, offline hex string tools only. Added typed request and exact raw transact/send, confirmation and resource review. 80 operations, CLI 189/189 and nine loopback suites passed; terminal regression pending checkpoint. Further online risk and response coverage remain. No SDK change, commit, push or package refresh.

## V3 TUI formal development: Q23 offline protocol (2026-12-10)

Q18-Q22 committed cb44c3d locally. Q23 six offline command paths, shared codec and message tree, exact original bytes, explicit typed edit. 77 operations. CLI 189, Rust 312 per configuration, nine loopbacks and SDK ConPTY passed. PCAP and online protocol operations remain. No SDK change, push or package refresh.

## V3 TUI formal development: Q22 Tag Access command-layer closure (2026-12-10)

All planned Tag Access command paths, explicit target, typed preview/result, one-use confirmation, partial/uncertain mutation review, 71 operations. Final regression 185 CLI, 311 Rust per configuration, nine loopback suites, ConPTY, IPC/cancel passed. Q22 shared command layer complete; final UI, general confirmation/queue/history handling and hardware acceptance remain. Q23 next. SDK unchanged; no commit or release.

## V3 TUI formal development: Q22 tag reads (2026-12-10)

Shared tag selector/options/SDK read workflow, observed EPC candidates and typed read/TID result, 64 operations. CLI 181/181, Host build and all three loopbacks passed; Rust/ConPTY regression pending at checkpoint. Next tag mutation preview/confirmation and sequence. No SDK change, commit or package refresh.

## V3 TUI formal development: Q21 expert command-layer closure (2026-12-10)

Expert mutation review gate, synchronized observation and explicit acknowledgment, shared capacity validation. 61 catalog operations; 178 CLI and all three loopback suites passed, full terminal regression pending checkpoint. Principal Q21 business layer complete; Q22 next. No SDK change, physical acceptance, commit or release.

## V3 TUI formal development: Q21 independent resource definitions (2026-12-10)

Shared Plan/standalone parameter tree, observed read-only tree, connection-bound local ROSpec/AccessSpec drafts, compiler/copy/compound edit/import/export/explicit add/clear. 60 operations. CLI 173/173, Host build, three-version loopbacks passed; latest full terminal regression pending at checkpoint. Expert fault/authority verification and helper review next. No SDK change, commit or package refresh.

## V3 TUI formal development: Q21 expert execution sessions (2026-12-10)

Control run, observation attach/detach, targeted stop, single report consumer and explicit session mode/ID. 56 operations. 172 CLI, Host build, three-version loopback passed; detach leaves running resource unchanged even across disconnect. Full terminal regression pending at checkpoint. Next resource tree and file-based local creation. No SDK change, commit or package refresh.

## V3 TUI formal development: Q21 direct expert operations (2026-12-10)

Shared expert resource parser and SDK workflow, 12 direct ROSpec/AccessSpec commands, 53 total. Typed bounded lists, explicit nonzero IDs and --yes; direct start not a managed report session. CLI 171, Rust 306 each configuration, all three loopbacks with expert lifecycle and SDK ConPTY passed. Next run/attach/detach mode and tree/file creation. No SDK change, commit or package refresh.

## V3 TUI formal development: Q20 Plan command layer closure (2026-12-10)

Plan graph capacity/cardinality and antenna checks, bounded expanded edit complexity, explicit review_required after unconfirmed transition, no repeat start or edit until release/disconnect. 41 operations. Full regression 171 CLI, 306 Rust each, all three version loopbacks, SDK ConPTY, IPC/cancellation passed (40352 exit 0). Q20 shared command layer complete; actual hardware, failed stop/clear fault coverage and final UI/confirmation work remain. Next Q21 expert resources. SDK unchanged; no commit or release.

## V3 TUI formal development: Q20 structural Plan edits (2026-12-10)

Atomic local plan edit transactions, typed existing-field replacement, optional unset, collection insert/remove/move, parameter copy or exact registry hex. 41 operations. 169 CLI tests, Host build, all three loopback suites and SDK ConPTY passed; Rust unchanged since full 306-per-configuration regression. Graph semantic limits, intermediate edit complexity and uncertain authority tests remain. No SDK changes, commit or package refresh.

## V3 TUI formal development: Q20 typed Plan tree (2026-12-10)

Bounded version-specific generated parameter tree, scalar integer/boolean/named-enum and existing list-item immutable edits, full candidate validation and codec snapshot. 40 catalog operations. CLI 168/168, Host build passed; full terminal/IPC regression pending at checkpoint. Collection structure, optional/compound edits and uncertain deployment verification remain. SDK unchanged; no commit or release.

## V3 TUI formal development: Q20 Plan file roundtrip (2026-12-10)

Versioned JSON exact parameter-byte file, local structural checks, bounded import, explicit replacement/overwrite, safe failed-import preservation. 38 catalog operations. Latest CLI 167/167, Host build, all three loopback suites and SDK ConPTY passed. Prior complete lifecycle regression incl 305 Rust each configuration and IPC/cancel passed. Plan tree projection/edit and uncertain deployment tests remain. No SDK changes or package refresh.

## V3 TUI formal development: Q20 Plan lifecycle (2026-12-10)

Connection-bound local Plan, explicit replacement, compile/show/start/stop/retain/release/clear, shared legacy lifecycle wrappers and one Host report consumer, 35 catalog ops. Existing SDK retained graph restart without redeployment; no automatic cross-connection restore. Three protocol versions passed independent lifecycle plus foreign resource refusal; wire tests and CLI 166/166 passed. Full terminal regression final result pending at this checkpoint. Versioned import/export, tree edits and local validation next. No SDK changes, commit/push or package refresh.

## V3 TUI formal development: Q18 vendor and metadata closure (2026-12-10)

Typed Impinj/Zebra configuration fields, active-extension scoping, read-only facts, exact preview/confirm, metadata from cached capabilities, unknown choices explicit; numeric HopTable arrays. Shared post-ack readback classifier with mismatch/unavailable unit tests; lost-ack wire tests verify no retries. Vendor slice full regression 163 CLI, 304 Rust each, loopback/ConPTY/IPC/cancellation passed. Latest metadata slice 165 CLI, Host build, all three loopbacks passed. Impinj virtual debounce verified, Zebra preview only. Formal editor and real hardware acceptance pending. Next Q20 Plan. No SDK change, commit/push or package refresh.

## V3 TUI formal development: Q18 configuration and GPIO (2026-12-10)

Shared ConfigurationPatch and ReaderConfigurationWorkflow, six configuration operations (show/get/set/save/validate/apply), temporary preview/confirm with fresh read and drift check, validation and readback verification. GpioWorkflow adds three operations (gpi list alias gpi status, gpo list, gpo set), targeted SDK write, unknown status explicit, same state no-op, confirmation binds target/connection/arguments/readback, no blind retry. Legacy grammar/JSON retained; no inventory redeployment or long-lived configuration draft. 29 operations. CLI 159/159, Rust 303 per feature configuration, all three version loopback, SDK ConPTY, NDJSON, cancellation and diff check passed (37124 exit 0). No physical mutation or independent signoff. Prior 26-operation self-contained candidate packaged/tested, not promoted because old preview running; user wants no intermediate package refreshes. Next vendor configuration metadata and fault tests. No SDK change or commit/push.

## V3 TUI formal development: Q19 simplification decision (2026-12-10)

User rejected the standalone Gen2 tag password UI/IPC as unnecessary for an RFID engineering tool. Reverted the dedicated panel, command/history special cases, separate IPC envelope and credential-only Core method/tests. Retained prior Q19 advanced inventory options and structured diagnostics. Target design: standard Gen2 access word fields should be ordinary eight-hex-digit parameters, consistent with SDK/legacy settings. Ordinary field implementation remains outstanding (remote edit was blocked); current SDK file load/save behavior and previous inventory projections remain unchanged. Do not reintroduce a special credential subsystem. Continue shared business migration (Q18) before investing in final editor UI.

## V3 TUI formal development: UTC, advanced Impinj controls and start diagnostics (2026-12-10)

On feature/v3-tui at 00a6bb4 (ahead 3), continued uncommitted Q19 work. Registry now has 64 advanced options. Periodic UTC start accepts explicit ISO-8601 offset/Z and microsecond precision, normalizes to UTC, supports none; SDK clock capability validation remains authoritative. InventoryImpinjParameters adds typed search/filter verification/endpoint/ramp-up enum controls, fixed/reduced frequency, low-duty cycle, truncated reply, Gen2X inventory/selection and optimized-read flag/rows. The CLI Core adds an explicit private reference to the existing Impinj enum assembly because the frozen SDK public typed options expose those enums. No raw protocol messages, no SDK change. Complex options remain local validated patches, retain unrelated fields and never automatically enable unverified overrides. Existing optimized-read credentials are retained, new rows use zero, snapshots omit secrets; nonzero credential entry and explicit override workflow remain pending. Complex option descriptors use interim structured string syntax rather than final form widgets. StartWithValidationAsync returns the session and exact successful validation; Host start/restart return typed current/applied intent with diagnostics, and Rust keeps the success heading and all warnings. Restart pre-stop validation/ownership and single report consumer remain unchanged.

Verified: red start test failed before typed response; three-version loopback validates successful start/restart data and UTC normalization/clearing. New C# UTC test rejects ambiguous precision/offset and a reader lacking UTC capability; extended Impinj virtual test covers accepted controls, fail-closed Gen2X and optimized reads, synthetic credential retention/redaction and default clearing. Rust warning projection fixture. CLI 157/157, Rust 303/303 per feature configuration, Host/debug TUI build, three-version loopback, SDK ConPTY, direct NDJSON, cancellation ConPTY, diff check passed (24068 exit 0). No physical frequency/UTC/vendor behavior or actual warning-producing SDK scenario asserted; warning rendering tested by fixture. Remaining Q19: masked credential transport/editor, final editor/metadata review, independent review and acceptance. No commit/push.

## V3 TUI formal development: antenna RF and ordered Select filters (2026-12-10)

On feature/v3-tui at 00a6bb4 (ahead 3), continued uncommitted Q19 work. InventoryCollectionParameters adds local antenna RF row set/remove/clear (keep/none/index values), ordered Select filter add/set/remove/move/clear (1-based positions), explicit mask hex/bit length and state-unaware/state-aware actions. InventoryAdvancedParameters adds five options for collections and state-aware singulation. Snapshots now expose structured antenna rows, ordered filter rows, singulation and reader-derived collection metadata (RF index candidates, advertised filter limit, state-aware and UTC capabilities). Rust renders typed rows without interpreting SDK validation. Syntax is an interim CLI grammar, not final interactive editor. Changes validate atomically before local intent replacement; no remote writes occur until prepare/start. Legacy grammar and frozen SDK remain unchanged. RF candidates are bounded hints, not completeness guarantees. UTC editing, complex Impinj controls, password input, start/restart success diagnostics, and formal editor remain pending.

Verified: initial red loopback failed on unknown RF option; green three-version loopback checks row preservation, invalid RF trio rejection, filter ordering, bit length, state-aware dependency and protocol restrictions. Virtual 2.0 does not advertise state-aware support, so expected SET-INV-018 is retained. New C# test confirms keep/none semantics, ordered filter save/load, no wire mutations from local edits, disabled ROSpec preparation without ENABLE/START/SET_READER_CONFIG. Rust typed row fixture. CLI 156/156, Rust 302/302 per configuration, Host build, debug TUI, three-version loopback, SDK ConPTY, direct NDJSON, cancellation ConPTY and diff check passed (47084 exit 0). Physical RF/filter behavior and full solution/package/independent review remain pending. No commit/push.

## V3 TUI formal development: vendor parameters and reader-derived metadata (2026-12-10)

On feature/v3-tui at 00a6bb4 (ahead 3), continued uncommitted Q19 work. InventoryAdvancedParameters now has 46 advanced options (28 standard, 18 vendor). The active SDK extension gates vendor option parsing and snapshot metadata: Impinj 11 scalar report selectors plus nullable tag population estimation (default/off/on), Zebra all six report selectors. Impinj verification flags/reasons come from the existing SDK capability catalog; SDK validation remains authoritative and no unverified-feature override is enabled automatically. Zebra verification remains unknown (not assumed true). Copy-on-write typed extension updates preserve other fields and keys; no raw extension payload/password is serialized in the Host snapshot. Complex Impinj optimized-read and control options, including search mode, remain pending; direct protocol enum dependency was deliberately not added to Core. Static help still describes the whole supported grammar, while current/applied parameter metadata is connection-specific.

InventoryBasicParameters adds typed basic parameter hints for seven existing options, including bounded advertised antenna/mode candidate lists and selected RF mode Tari ranges/step. Missing capability data is marked unknown, rather than guessed. Choices are hints, not exhaustive validation rules, and the SDK's default mode/Tari behavior is unchanged. Rust renders advertised antennas, modes and Tari range and labels unverified Impinj choices. Final dynamic completion/editor still pending.

Verified: initial red loopback tests failed before implementation, then three protocol loopbacks passed for inactive vendor rejection and dynamic metadata. Two new C# virtual vendor identity cases (Impinj R420 profile, Zebra identity) verify active extension isolation, typed field preservation, unverified population rejection, local no-wire edits, save/load round trip. Additional C# test checks unknown capabilities; Rust fixture checks verification and capability rendering. CLI 155/155, Rust 301/301 each feature configuration, Host/debug TUI build, three-version loopback, SDK ConPTY, direct NDJSON, cancellation ConPTY and diff check passed (process 35016 exit 0). No physical vendor validation or vendor wire deployment acceptance in this slice. Existing Rust warnings remain. No commit/push, SDK frozen.

## V3 TUI formal development: standard advanced inventory parameters (2026-12-10)

On feature/v3-tui at 00a6bb4 (ahead 3), continued uncommitted Q19 work. InventoryAdvancedParameters in Core defines 28 advanced interactive options, their parsing, display values, types, choices, units and conditional applicability. Covers standard start/stop trigger kinds and relative periodic/GPI/duration settings, AttachedData enable/bank/pointer/count, report trigger and all 12 standard report selectors. Type discriminators are applied before dependent fields regardless of command argument order. Legacy InventoryPatch remains unchanged for legacy CLI and expert commands; new TUI parser delegates basic options to it. SDK validation remains authoritative. Snapshot does not expose the access password; imported password is preserved by edits. Password entry and UTC start-time editing remain pending; imported UTC values retain existing SDK behavior. Rust displays applicable fields generically; this is metadata foundation, not the final editor or capability-aware completion. Vendor extensions, basic parameter metadata, antenna RF, filters, state-aware singulation, and successful start/restart warning projection remain pending.

Verified red loopback rejected advanced arguments on the prior implementation; green loopbacks for 1.0.1/1.1/2.0 check order independence, metadata, invalid applicability/period rejection and unchanged intent. New C# wire-level test verifies local edits send no messages, credential omission, disabled prepared ROSpec and attached AccessSpec without start/enable/config writes. CLI 152/152, Rust 300/300 in each feature configuration, Host/debug TUI build, three-version loopback, SDK ConPTY, direct NDJSON, cancellation ConPTY and diff check passed (process 6328 exit 0). Rust lifetime warnings remain. No physical trigger timing or vendor device acceptance, independent review or full solution/package acceptance. No commit/push of this slice. SDK unchanged.

## V3 TUI formal development: structured settings diagnostics (2026-12-10)

Ordinary inventory command migration was committed as 00a6bb4 on feature/v3-tui (19 files; maintainer-authorized local commit, not pushed). Subsequent uncommitted Q19 work adds SettingsDiagnosticSnapshot in Core and typed NDJSON diagnostics. Successful inventory set, load, reset, validate and prepare results retain SDK warnings; SettingsValidationException failures preserve every SDK diagnostic (code, severity, path, message) and the original failed result code. Rust renders all errors instead of the first exception message. The old CLI and SDK contracts are unchanged. Successful start/restart warning projection remains to be addressed.

Verified: red loopback test failed on missing diagnostics before implementation. Host build zero warnings/errors, all three protocol loopbacks verify multi-error diagnostics and unchanged local/applied intent on rejection. CLI 151/151, Rust 299/299 for each feature configuration, rebuilt debug TUI, extended SDK ConPTY (both SET-INV-009 and SET-INV-033 displayed), direct NDJSON, cancellation ConPTY and diff check passed (process 22060 exit 0). Existing Rust lifetime warnings and prototype queue semantics remain. Next: advanced inventory parameter metadata, triggers, attached report data and vendor extensions; editor workflow, then Q18 configuration/GPIO. Independent review and physical acceptance remain pending.

## V3 TUI formal development: Q19 restart, status and reports (2026-12-10)

The catalog now exposes 20 operations on feature/v3-tui. Restart checks the confirmed ordinary graph and active session authority, validates local intent before stopping, releases the prior report task before starting again, and uses current intent without silently replacing foreign resources or Plans. Inventory status distinguishes local intent, applied claim, SDK runtime and observation freshness; cached status issues no wire request, while --refresh observes resources. Inventory reports uses a correlated SDK GET_REPORT transaction, not another stream consumer; it reports total and a bounded sample of up to 100 rows, separate from live counters. InventoryReportSnapshot also supplies the legacy CLI table without altering grammar or output columns.

Verified: 151/151 CLI (including five interactive intent tests); Rust 297/297 with default and no-default features; three-version loopback, debug build, extended SDK ConPTY, direct NDJSON and cancellation ConPTY all passed (process 21760 exit 0). Host focused build zero warnings/errors; existing Rust lifetime warnings remain. Wire-level tests check unchanged restart reuse, no cached status requests and retained caller-authored Plan rejection. Foreign restart rejection is covered in all three loopbacks. Nonempty GET_REPORT rendering tested using a Rust fixture; real-reader buffered report behavior remains unverified. No SDK changes, commit or push. Next: richer parameter metadata and editing, structured diagnostics, trigger/attached report/vendor fields; independent review, fault injection and Q26 generation work remain open.

## V3 TUI formal development: Q19 continuation (2026-12-10)

In the existing feature/v3-tui worktree at 7b69cd6, reviewed the uncommitted slices 3?5 and extended ordinary inventory with reset, clear --yes, load and save (17 registered Host operations). ManagedSettingsWorkflow moved unchanged into Core; existing CLI uses the same serializer. Reset/load validate before replacing local intent; save exports inventory-only Settings without deployment. Clear uses the SDK managed-resource API and preserves local intent as pending; failed clear does not release the Host report consumer. No SDK changes or takeover added. Current Rust presentation remains textual.

New wire-level tests verify reuse of the identical prepared ROSpec without ADD/DELETE, changed-intent redeployment without SET_READER_CONFIG, reset/clear retention, and Settings file round-trip/invalid input isolation. Focused tests 3/3, full CLI 149/149, Host build zero warnings/errors, and loopback LLRP 1.0.1/1.1/2.0 passed (including quoted file paths). Current Rust regression: 295/295 default and 295/295 no-default features; debug build, SDK ConPTY, direct NDJSON, cancellation ConPTY and diff check passed (process 45036 exit 0). Existing nucleo-matcher warnings remain; queue cancellation still follows prototype discard behavior. Independent reviewer, fault injection, caller-authored Plan-specific tests, full solution/package/physical acceptance remain outstanding. No commit or push. See handoff continuation for next actions.

## V3 TUI formal development: command registry, capabilities and inventory intent (2026-12-10)

On feature/v3-tui at 7b69cd6, implemented uncommitted slices 3–5: InteractiveCommandCatalog (13 operations), ReaderCapabilitiesSnapshot shared with legacy CLI and typed Host/Rust results, and connection-scoped InventoryIntentSession with shared InventoryPatch and validation. Inventory get/set/validate/prepare/start/stop support local next-run intent, explicit PreserveForeign deployment, confirmed ordinary deployment reuse attempt, and pending-edit reconnect refusal. Explicit disconnect resets the local intent. Legacy grammar/one-shot JSON preserved; no SDK source change. Rust presentation is structured text, not the final editor.

Verified focused regression: CLI 146/146; LLRP 1.0.1/1.1/2.0 loopback; Rust default and no-default features each 295/295; debug build, SDK ConPTY (including new inventory commands), NDJSON protocol, cancellation ConPTY and git diff --check passed (processes 1904/3564 exit 0). Rust lifetime-style warnings remain. Full solution/release/hardware acceptance and independent review not performed for this checkpoint. No commit or push. See [V3 TUI handoff](../../agents/v3-tui-handoff.md) for exact resume instructions and remaining work.


## V3 TUI formal development: shared reader lifecycle (2026-12-10)

On feature/v3-tui after e7d4f5b, extracted ReaderConnectionSession into LlrpCli.Core and wired both C# interactive hosts. The SDK Host supports same-options connect no-op, idle replacement and fresh reconnect, refuses active-inventory replacement, and releases local state on disconnect even if remote cleanup fails. Legacy CLI behavior and one-shot arguments/JSON remain unchanged. SDK untouched.

Red/green: expanded loopback connection suite initially failed repeated connect, then passed for LLRP 1.0.1/1.1/2.0, covering connection identity, fresh reconnect, active inventory refusal, stop then policy replacement and offline reconnect. Host build zero warnings/errors, CLI 146/146, direct NDJSON simulation/SDK and existing Rust debug binary SDK inventory/cancellation ConPTY suites passed. Distinct physical endpoint replacement, Host fault injection, confirmation cards, queue generation invalidation, independent review, full solution and new Rust/package builds remain unverified.

## V3 TUI formal development: phase-one connection and status slice (2026-12-10)

On feature/v3-tui at 33f8aa7 (local next/v3 a76393a merged), recorded accepted ADR 0010 Q16–Q27 and domain-level capability matrix in docs/architecture/cli-command-system.md. Added nonpackable LlrpCli.Core, sharing the existing connection tokenizer/parser, version/vendor policy and reader builder between CLI and Host; Spectre rendering stays in the CLI. ReaderStatusSnapshot now supplies legacy one-shot status JSON, Live Shell status and an additive private NDJSON v2 reader snapshot. No new SDK public API. The Host still uses its prototype lifecycle and the Rust renderer still consumes its old summary fields; Q17 switch/reconnect, canonical command registry, Q26 failure-pause and complete business parity remain open.

Red/green: the new tools/Test-InlineTuiConnection.py initially rejected valid --llrp/--vendor connection arguments on the original Host. Final Host build zero warnings/errors; all 146 CLI tests passed, zero failures/skips; actual loopback connections for 1.0.1/1.1/2.0 verified negotiated version, explicit vendor none, duplicate option rejection, typed status and disconnect; direct NDJSON v2 simulation/SDK suites passed. Existing debug Rust binary passed SDK ConPTY inventory and cancellation suites against the rebuilt Host. Cancellation suite still expects prototype queue discard, not the accepted future pause behavior. No Rust source change, full solution regression, package rebuild, physical reader operation or independent review in this slice. No commit/push; V3 main worktree untouched.

## V3 SDK freeze and CLI integration boundary (2026-12-10)

The SDK implementation baseline is commit 2b9c6245880894b86e54d15a1844fb48b93b3645 on next/v3. Freeze the public API, SDK core, protocol layer, vendor extensions and virtual reader. Only separately reviewed, evidence-backed defect fixes may change this baseline; CLI interaction changes are not a reason to expand the public API. The 874-declaration source comparison, 950 nonhardware tests and the recorded physical read-only results establish the current candidate evidence, not final production certification.

Continue CLI/TUI development independently on feature/v3-tui, using the frozen SDK public contracts. Keep the console and WinForms developer samples as acceptance tools. Architectural independence does not mean independent product releases: integrate the updated CLI into next/v3, verify its behavior and supported platform artifacts together with the SDK and samples, then release V3 as one coordinated delivery. Do not create a release tag or publish NuGet merely because SDK development has frozen. The final release remains subject to the combined acceptance and repository release approvals.

### V3 release candidate remote CI and publication guard

2026-12-10: candidate 2b9c624 pushed to next/v3. GitHub Actions run 48458612252 (.NET CI #88) Linux Build & Test passed: all 16 nonhardware suites (950/950, zero skips/failures), Release build zero warnings/errors, 14/14 version-contract cases. Repeated Roslyn public/protected source declaration check against 95d4f2d: 874 vs 874, zero differences. Final publication review found that workflow_dispatch validated only tag syntax/version/notes, not that an existing tag resolves to the checked-out commit. Added Assert-ReleaseRef.ps1 and Test-ReleaseRef.ps1: missing tag and tag pointing to different HEAD rejected; matching annotated/lightweight tags accepted (4/4). Release gates the native jobs on reference validation and rechecks before publication; CI runs the new tests. This is a local workflow/script hardening change after 2b9c624; it does not change SDK code, API or package IDs, and requires a fresh CI run after commit/push. No separate independent reviewer signoff, no actual publish or release tag. Real-device read-only results remain as recorded below; actual writes/locks and Seuic hardware not verified.

GitHub Actions run 48458612252 completed successfully on 2026-12-10 for commit 2b9c624: Linux Build & Test and both native macOS CLI jobs passed. Verified self-contained archives (including extracted executable architecture/permissions, exact version and help) uploaded: llrp-cli-macos-osx-x64, artifact 16360985435; llrp-cli-macos-osx-arm64, artifact 16360841254. These results are for 2b9c624, before the local release-ref guard changes. Linux CLI self-contained execution and the final four-platform release workflow remain unverified; no publication or tag.

### V3 Windows SDK GUI demo: manual acceptance sample

Added nonpackable samples/LlrpSdk.Demo.WinForms, net10.0-windows, direct SDK and vendor project references, four tabs for connection/inventory, configuration/resources, selected-tag access and diagnostic log. Default antenna 1 and reader RF settings, finite 15 s inventory with device duration and host cancellation, background single report stream with bounded 2000-EPC aggregate and 250 ms UI refresh, no foreign-resource takeover, cleanup readback. Configuration and User/EPC write require explicit confirmation; writes require isolated expendable tag, pre-read TID and readback verification, no auto retry. The sample is part of the solution, not a new public NuGet package or CLI/TUI dependency. Build passed with zero warnings/errors, including full solution Release build. Self-contained win-x64 published to artifacts/preview.1-winforms-demo/win-x64 with .NET and WindowsDesktop 10.0.12. Published executable startup smoke passed; native GUI read-only automated smoke against virtual TCP 1.0.1/1.1/2.0 all exit 0 (each 2 EPCs, 2 TIDs, 112/110/112 delivered reports, zero SDK drops, verified empty resources). Physical Impinj GUI read-only with timed inventory passed (9 EPC/TID/vendor rows, 83 reports, zero SDK drops, empty resources). Zebra GUI attempts delivered no tags; independent previously successful exact-package direct probe immediately afterward also saw only a 10-byte empty report, no tag payload; no evidence GUI caused the empty scan. Previous Zebra actual RF acceptance remains valid; this GUI-specific physical retry remains pending. Config writes/tag writes and manual visual interaction not executed; sample compiled but user must inspect UI and isolate test tag before writing. No public API changes, production source changes, commit, push, tag or publication. Existing full automated baseline 950/950 not rerun in this sample-only round.

### V3 release review slice 13: Impinj R420 antenna 1 real-tag acceptance

2026-12-10, user connected antenna to R420 192.168.40.87 (firmware 6.4.1.240). Exact installed 3.0.0-preview.1 candidate NuGet consumer; reader reports antenna 1 connected and ports 2–4 disconnected. Initial ROSpec/AccessSpec collections empty. Standard inventory with explicit antenna 1, reader-selected RF settings, 10 s: Running confirmed, 9 unique EPCs and 83 delivered observations, including variable-length EPCs. Attached standard TID read (6 words) plus Impinj Serialized TID, RF Phase Angle and high-resolution RSSI, 10 s: Running confirmed, 9 unique EPCs and 78 delivered observations. Five displayed samples have six-word standard TID identical to six serialized TID words, raw phase and high-resolution RSSI present. Example EPC E28011710000020D056E9D0E, TID E28011712000150EADD309A0, antenna 1, standard RSSI -65 dBm, raw phase 3816, Impinj RSSI -6500 (0.01 dBm units). Actual TagReportData captured. Final ROSpec/AccessSpec collections empty, RF configuration readback unchanged, no SET_READER_CONFIG in final scan journal, no tag writes. Exit 0. Impinj EPC, attached TID and three vendor report fields pass physical read-only acceptance for this firmware/antenna; no write/lock or other vendor feature acceptance claimed. Raw final journal retained in local temporary workspace. Zebra prior read-only acceptance remains passed. Seuic physical acceptance, real writes, independent reviewer and remote CI remain pending. No SDK source changes, no full regression rerun (latest 950/950), commit/push/tag/publish or TUI changes.

### V3 release review slice 12: Zebra antenna 1 real-tag acceptance

2026-12-10, user connected antenna 1 to FX9600 192.168.40.88 (firmware 3.32.37.0). Exact installed 3.0.0-preview.1 candidate package consumer, no source references. Explicit antenna 1, standard reader-selected RF settings, no persistent config overrides. Standard 10 s inventory: Running confirmed, 8 unique EPCs, 2041 delivered observations, antenna 1; actual TagReportData TLVs captured. Then 10 s attached TID (6 words) plus Zebra phase inventory: Running confirmed, 9 unique EPCs, 201 delivered observations; at least five displayed reports contained nonempty 6-word TID and zebra.phase. Example EPC 123456781234567800000000, TID E280110C20007303733C08D9, antenna 1, RSSI -68 dBm, raw phase 10945. Final ROSpec/AccessSpec empty, RF configuration readback unchanged, no SET_READER_CONFIG during recorded final scan, no tag writes. Zebra EPC/TID/phase read-only real-tag acceptance passed for this firmware and antenna. Not a write/lock acceptance or verification of other vendor fields. Device reports all eight antennas connected even though user connected only antenna 1; do not infer physical connectivity from this firmware's AntennaProperties. First scan frame journal reached capacity; frame counts are bounded capture counts, not a packet-loss measurement. Final journal in local temporary probe workspace; no capture committed. Impinj and Seuic hardware tag acceptance still pending. No SDK source changes, no new full regression run; latest 950/950 baseline unchanged, no commit/push/tag/publish.

### V3 release review slice 11: physical RF diagnostics and release boundary

2026-12-09, independently restored 3.0.0-preview.1 NuGet consumer (no source references). R420 192.168.40.87 firmware 6.4.1.240: connected, standard AntennaProperties returned all four antenna IDs with AntennaConnected=false; zero ROSpecs/AccessSpecs. Skipped RF because no connected antenna was reported. FX9600 192.168.40.88 firmware 3.32.37.0: eight antenna IDs reported connected; zero initial ROSpecs/AccessSpecs; RadioPowerState=true, AutonomousModeState=true. Ran two eight-second standard inventory attempts (explicit antenna IDs 1..8; no antenna-specific RF overrides, no vendor report options or attached reads; session 0, reader-selected RF mode/Tari). Resource observation confirmed Running, both attempts yielded zero delivered tags and one inbound RO_ACCESS_REPORT each. Second raw frame was exactly 10 bytes (043D0000000A00000064), with no payload/TagReportData. The second attempt therefore establishes that this report did not contain any tag observation for the SDK to project. No claim that the physical environment or firmware is fully diagnosed. After each run both resource collections empty, RF configuration readback unchanged, zero SET_READER_CONFIG requests in captured scan journals; no tag writes. Full second frame journal retained locally outside repository. Prior Seuic endpoint 192.168.41.148: candidate CLI status with explicit 1.0.1 and Seuic registration failed in receive loop, exit 1; current device identity and availability not confirmed, no RF executed.

No SDK source modifications in this slice. Tracked changes under generated protocol/definitions paths: none; git diff --check passed (line-ending warnings only). Current full nonhardware test baseline remains 950/950; not rerun for this diagnostic-only slice. Physical acceptance remains blocked until a known test tag and connected antenna can be confirmed, plus Seuic endpoint availability; no need to repeatedly scan the unchanged environment. macOS delegated to native CI, results pending. Separate independent reviewer signoff and explicit Git commit/push/release approvals remain open. No commit, push, tag, publish or TUI branch changes.

### V3 release review slice 10: 3.0.0-preview.1 local candidate

Prepared the next/v3 worktree as 3.0.0-preview.1 (master remains unchanged). Release version validator accepts stable, preview.N and rc.N tags, requires exact project version and release notes, and emits prerelease status for GitHub Release without making prereleases Latest. CI/release validation uses 14 contract cases (14/14 pass). CLI version display and --version preserve the prerelease label; duplicate Abstractions project reference removed. No public SDK signature changes. Full fresh Release build at candidate version: zero errors/warnings, 950/950 across all 16 non-hardware test projects (SDK 317, CLI 146, Interop 148, remaining 339). Four .nupkg and four .snupkg generated in artifacts/preview.1-local-20261209-210356/nupkgs. Exact-version isolated consumer restored and executed all three protocols, receiving EPC and clearing resources. Local candidate only; no publish.

Physical smoke using the candidate self-contained Windows CLI: 2026-12-09 R420 192.168.40.87 and FX9600 192.168.40.88 both connected Ready with expected 1.0.1 vendor extension, standard inventory 8 seconds each, exit 0, zero tags/dropped reports, managedInventoryCleared=true, readerConfigurationApplied=false. No tag writes. Mandatory physical tag and vendor report acceptance remains unfulfilled. Seuic remains source-only. Independent review signoff and remote CI remain open. No release branch/tag, commit, push, merge, or publish; TUI worktree unchanged.

Cross-platform self-contained CLI publish: win-x64 and linux-x64 succeeded with Microsoft.NETCore.App 10.0.12. Windows executable --version returned 3.0.0-preview.1, --help exited 0, ZIP created and used for physical smoke (executable from published directory). Linux ELF apphost generated; Linux execution not tested. macOS x64 default-runtime restore stalled with zero-byte NuGet temporary runtime/host downloads for nearly three minutes; the local publish process was stopped; osx-arm64 was not attempted. Neither macOS target is accepted, and no older cached runtime was substituted. Complete platform archive gate and remote CI still required.

MacOS publish acceptance was moved to GitHub Actions at the user's direction. The reusable cli-macos.yml workflow runs native macos-15-intel (osx-x64) and macos-15 (osx-arm64), checks the actual architecture, runs the CLI test project, publishes self-contained CLI, creates and extracts ZIPs, checks executable permissions and version/help, and uploads only verified archives. CI calls this workflow after the normal build/test gate. Release depends on both native jobs and downloads their archives instead of cross-publishing macOS from Ubuntu; checks all four ZIPs before NuGet login/publication. Local macOS build is no longer a prerequisite. Remote jobs have not run, and macOS acceptance remains pending actual CI results. No commit, push, tag or publication.

### V3 release review slice 9: public declaration freeze and NuGet consumer gate

Roslyn syntax comparison of the five SDK/extension source projects against frozen commit 95d4f2d: 874 public/protected declarations before and after, zero differences (source declaration check, not a full binary ABI comparator). Packed the existing four release packages under a local-only version 3.0.0-review.20261209204937, checked nuspec and bundled assembly contents, and restored a repository-independent .NET 10 consumer using exact candidate versions and a fresh package cache. Consumer loaded SDK, Impinj, Zebra and Hosting together and successfully connected, inventoried and cleared resources on all three TCP virtual protocol versions. Reproducible tools/Test-NuGetConsumer.ps1 adds an exact-version local candidate source mapping and runs before publishing in release.yml; local replay succeeded using the existing dependency cache. CI and release workflows now cover all 16 nonhardware suites (previously 11), and CI includes next/v3 without changing master coverage. Release triggers, official version and publication package set remain unchanged. Updated obsolete SDK/Impinj package README examples; both compile against the installed candidate packages, not project references; the SDK example avoids persistent configuration writes and the Impinj example compiles only. Final Release solution build clean with normal version; 949/949 full test baseline is from slice 8, not rerun this slice. Package contents checked before README/description changes; final repack pending. No remote CI execution, separate reviewer signoff, physical test, tag, commit, push or publish.

Remaining release gates: explicit prerelease version/policy (Directory.Build.props still 2.0.6; current release workflow accepts stable vMAJOR.MINOR.PATCH only and marks GitHub releases prerelease=false), confirm public package scope (Seuic remains source-only IsPackable=false), final repack and CI, CLI platform archives and physical tag/vendor acceptance. No public signature changes or TUI changes.

### V3 release review slice 8: inactive vendor settings and report isolation

Four TCP red/green cases confirm that registered but inactive vendor configuration and inventory settings were silently ignored. SettingsExtensionActivation now checks registered serialization key ownership against active contributors before compilation; validation rejects inactive known keys and no SET_READER_CONFIG/ADD_ROSPEC is issued. Unrecognized in-memory keys retain existing behavior for third-party contributors; this is not universal unknown-key rejection. A scripted red/green report case confirms that a throwing contributor previously stopped standard report delivery; contributions now stage individually and merge only on success, log failure, preserve base fields and independent contributions. Duplicate key failure discards the failed contributor's entire projection, not other contributors. Three 1.0.1 TCP injected mixed-vendor reports tests verify Impinj serialized TID/peak RSSI/phase and Zebra phase/GPS/XPC projection only for the active vendor, no vendor projection on generic identity, and continued delivery after duplicate fields. Two virtual configuration write/readback cases verify Impinj GPI debounce and Zebra radio power/delay/autonomous settings. Reports are encoded synthetic fixture frames, not RF observations; virtual readback does not prove real firmware acceptance. 22/22 vendor focused cases and the SDK report regression passed. Full single-build Release regression: 949/949 across 16 non-hardware projects (SDK 317, CLI 145, Interop 148, others 339), zero failures/skips/compiler warnings/errors. No physical execution, public signature changes, TUI changes, separate reviewer signoff, commit or push.

### V3 release review slice 7: vendor activation and Impinj initialization

Added VendorExtensionInteropTests: twelve TCP combinations across Impinj R420, Zebra FX9600, Seuic UF40 and unknown manufacturer identities x negotiated 1.0.1/1.1/2.0. Verify exact active extension (only matched 1.0.1), defaults profile, standard Plan compilation, repeated initialization on reconnect, and cleared metadata/extensions on disconnect, without configuration writes or ROSpec adds. One additional typed Impinj ENABLE_EXTENSIONS_RESPONSE rejection regression initially failed because the initializer ignored LLRPStatus and incorrectly published Ready. The initializer now checks non-success status and throws LlrpReaderOperationException with operation, numeric code, description and raw status; the public exception constructor is used, so StatusName is not supplied by this vendor boundary. Failure teardown removes metadata and active extensions. All 13 cases pass.

Release solution build zero errors/warnings. Final affected suites SDK 316, Interop 139, CLI 145, Impinj 34, Zebra 8 = 642/642, zero failures/skips. Other 11 projects not rerun (previous full 926/926); total current non-hardware test count 939. Actual device read-only smoke on 2026-12-09: R420 192.168.40.87 (manufacturer 25882/model 2001002, 4 antennas), FX9600 192.168.40.88 (161/96008, 8 antennas), both negotiated 1.0.1, successful Demo info (capabilities and configuration query) and matching vendor Plan compile, both exit 0, no inventory deployment/configuration write/tag write. Vendor report field wire projection and configuration application acceptance remain open, especially on physical readers; Seuic hardware not available/verified in this slice. Vendor inactive settings behavior and extension callback isolation require additional review. No public signature changes, separate reviewer signoff, commit/push or TUI changes.

### V3 release review slice 6: cross-version trigger, multi-access and deletion lifecycle

Added CrossVersionLifecycleTests: nine automatic trigger cases (Immediate/Periodic/GPI x 1.0.1/1.1/2.0) with actual TCP tag reports and no explicit START_ROSPEC, including GPI pre-trigger silence and event receipt; three two-continuous-AccessSpec retained-plan cases with at least two correct TID reports per access ID on both initial execution and restart, disabled-state readback and final empty graph; twelve deletion faults (DELETE_ACCESSSPEC/DELETE_ROSPEC x three versions x disconnect before dispatch or applied-but-dropped response). Each deletion case verifies local claim revoked, single mutation attempt, actual residual resources after reconnect and no replay/adoption. All 24 focused cases passed on first executable run, no SDK/virtual implementation changes. Periodic tests cover initial trigger, not repeated timing precision; multi-access tests cover continuous reads, not conflicting writes or all finite access semantics. Full single-build Release regression: 926/926 across 16 non-hardware projects (SDK 316, CLI 145, Interop 126, others 339); zero failures, skips, compiler warnings or errors. Hardware and vendor report values remain unverified; separate independent reviewer signoff remains open. No commit/push or TUI worktree changes.

### V3 release review slice 5: TCP cross-version fault matrix and cascading deletion

Added CrossVersionFaultTests: 18 actual response-timeout cases (1.0.1/1.1/2.0 x Settings/Plan x ADD_ROSPEC/ADD_ACCESSSPEC/START_ROSPEC), three ADD_ACCESSSPEC error-response cases, and three disconnect-before-STOP / explicit reconnect cases. Initial 18/24 passed: all six lost ADD_ACCESSSPEC responses exposed cascading deletion in the virtual Reader, which removes associated AccessSpecs when DELETE_ROSPEC is sent. The previous scripted fixture did not simulate this cascade. Shared graph deletion now checks for remaining AccessSpecs targeting the parent ROSpec immediately before deleting it; refuses deletion if any remain and preserves disabled parent and unacknowledged dependent. Updated earlier scripted expectations accordingly, including the multi-access collision case. Other unrelated AccessSpecs are not considered dependencies. No atomic compare-and-delete implied. Final Release solution build zero warnings/errors; SDK 316/316 and Interop 102/102 (including all 24 new TCP cases). Trigger/multi-AccessSpec execution matrix, additional disconnect/delete timing and physical/vendor report validation still open. No SDK public signature changes, TUI changes, physical tests, independent signoff, commit or push.

### V3 release review slice 4: replacement and temporary-access cleanup

Three red/green cases reproduced definition drift during temporary AccessSpec cleanup after DISABLE and during Settings-to-Settings / Settings-to-Plan replacement after preflight. Temporary cleanup re-reads the disabled AccessSpec and checks its definition and authority before DELETE. Settings replacement reuses the definition-aware graph removal and original acknowledged graph; scoped Plan replacement uses the disabled-only deletion path, without starting or stopping the old graph. Removed obsolete fixed-ID replacement helper. An existing STOP-error test previously relied on issuing STOP against a disabled ROSpec; the fixture now models an active matching ROSpec and still asserts exact unrelated field-error propagation. This is deliberately state-aware, not broader error suppression.

Added six scripted LLRP 1.0.1 cases for mutation applied but response absent followed by cancellation (Settings/Plan x ADD_ROSPEC, ADD_ACCESSSPEC, START_ROSPEC). All pass: unacknowledged ADD is not ownership, acknowledged resources are rolled back, and unknown authority remains explicit. No global deletion or automatic write replay. This does not prove lost-response recovery under every transport timeout, disconnect or firmware-specific cascade. Full Release solution build clean and all 16 non-hardware test projects rerun in the same build: 878/878, zero failures/skips, SDK 316, CLI 145, Interop 78, others 339. Remaining cross-version fault injection, automatic reconnect edge races and physical tag / vendor report validation are open. No public signature changes, hardware tests, independent reviewer signoff, commit/push or TUI changes.

### V3 release review slice 3: definition-aware graph cleanup

Red/green tests reproduced three resource replacement races in ClearInventorySettings: ROSpec changed on the cleanup read before STOP, ROSpec changed after STOP, and AccessSpec changed on the read before DELETE. Previously cleanup succeeded and removed a different definition with the same ID. The shared ResourceCoordinator graph cleanup now carries the acknowledged graph and captured authority generation, validates observed definitions and generation on each cleanup read, re-reads ROSpec after STOP, and requires a disabled resource before deletion. Confirmed Settings/Plan stop/clear and temporary inventory graph cleanup use captured confirmed authority; failed deployment rollback uses only its acknowledged, previously matched resources and original generation. Conflicts abort cleanup and existing failure handling invalidates local claims. All three red cases now pass. These checks reduce observable race windows but cannot provide atomic compare-and-delete on an LLRP reader. Separate Settings replacement and temporary AccessSpec deletion paths, lost-response rollback matrix and cross-version fault injection still need focused review. Release build 0 warnings/errors; affected suites SDK 307, Interop 78, CLI 145, Impinj 34, Zebra 8 = 572/572. Other 11 projects not repeated; no physical tests this slice. No public API changes, TUI changes, commit or push; no independent reviewer signoff.

### V3 release review slice 2: lifecycle and event isolation

Two red/green lifecycle defects corrected: a throwing ConnectionChanged/ErrorOccurred subscriber formerly suppressed subsequent subscribers; synchronous lifecycle notifications now invoke each subscriber independently. The old Keepalive monitor formerly survived a receive-pump failure and emitted new timeout events while the Reader was Faulted; pump-failure teardown now stops and awaits the monitor before publishing fault. Already claimed observational callbacks may still finish, as documented. Initial Connect now checks cancellation, disposal and session connectivity before publishing Ready, matching Reconnect (defensive alignment, not a separate reproduced defect). Added two lifecycle failure regressions and two automatic-reconnect cases: reconnect observes resources without replaying ADD_ROSPEC/ADD_ACCESSSPEC, explicit disconnect prevents pending retry. Existing TCP automatic-reconnect test rerun. Release build zero warnings/errors; affected suites SDK 304, Interop 78, CLI 145, Impinj 34, Zebra 8 = 569 passing, no failures/skips. Other 11 suites not rerun this slice; previous complete baseline 862. No hardware execution, API signature change, TUI change, commit or push. Focused review, not independent reviewer signoff. Remaining resource rollback, automatic-retry generation races and cross-version lifecycle matrix are open.

### V3 release review slice 1: tag-result correlation and input boundaries

Red/green review found two SDK report-correlation defects: same AccessSpec ID with an explicitly conflicting nonzero ROSpec ID, and duplicate requested OpSpec results, could prematurely complete a tag-access operation with incorrect data. Both injected reports returned 0x9999 instead of the subsequent valid 0x1234 before correction. The shared version-neutral waiter now ignores conflicting or ambiguous reports and accepts only one result per requested ID, preserving compatibility with absent/zero ROSpec IDs. Public signatures unchanged. Virtual Server PC-based selection now uses observed PC/CRC/TID data instead of zero-filled PC, and the internal memory-access selector matches PC length plus all EPC bits rather than using EPC as its mask. Three-version PC selector regression now passes. CLI rejects durations outside 1..4294967 seconds before connection/deployment; monitor parser uses the same bound.

Final Release build clean. All 16 non-hardware projects have passing final results across the regression and subsequent affected-suite rerun, 862 tests total (SDK 300, CLI 145, Interop 78, virtual 10, remaining 329). The initial all-project run included the two newly introduced red SDK cases and failed those cases; after the fix, SDK, Interop, CLI and both vendor SDK suites were rebuilt/retested and all passed. No physical execution this slice. Review is a focused maintainer-agent review, not independent reviewer signoff. Remaining runtime concurrency/cleanup review, full protocol-specific acceptance and physical tag testing stay open. No API expansion, TUI changes, commit or push.

### V3 virtual continuous access and mutable EPC acceptance

Virtual Server now executes enabled Null-stop AccessSpecs during inventory rounds instead of issuing a single result at enable. Matching ROSpec, antenna and tag selection are respected; the per-observed-tag device request includes PC length bits and EPC to avoid prefix aliasing. Virtual EPC bank now stores PC and mutable EPC words, updates the unique EPC index atomically, preserves tag state and TID/User Bank, rejects collisions/invalid PC/CRC writes, and carries the new observation through sequential operations. The continuous attached-read scenario and EPC write/readback (same length, shrink and grow) pass over TCP on 1.0.1/1.1/2.0. Multi-tag matching-prefix isolation tested on all three versions with deterministic two-tag RF observation. Relevant test results: virtual 10, server 3, hosting 5, Interop 75 plus 3 new focused cases, CLI 144 (240 tests, zero final failures/skips across these runs). Release solution build clean. This is not full virtual AccessSpec stop/report-trigger conformance, tag security or physical CRC fidelity. SDK public API unchanged.

2026-12-09 actual V3 reader checks: R420 192.168.40.87 firmware 6.4.1.240 and FX9600 192.168.40.88 firmware 3.32.37.0 both Ready/Version101 with matching active vendor extension. Attached TID demo (1 second) and independent standard CLI inventory (8 seconds) both completed and acknowledged cleanup on each reader; zero tags observed in all four runs, no dropped reports. No SET_READER_CONFIG requested in CLI scan, no physical tag writes. RF/tag and vendor report-value acceptance remains open; confirm a readable test tag is in the field, then retest. No commits/push.

### V3 SDK developer demo

Added runnable public-SDK-only project samples/LlrpSdk.Demo (first slice: eight scenarios; second slice: sixteen total) covering info, inventory, prepare/start, Plan, TID, configuration and vendor Plan compilation. Eight new Interop cases pass; full Interop 71/71, Demo Release build clean. Three negotiated protocol versions and resource cleanup verified on TCP virtual devices, Impinj R420 virtual compilation verified; Slice 2: 12/12 Demo tests passed; three-version User Bank read/write/readback, sequence, GPO, keepalive observation, expert cleanup and simulated matching Zebra identity Plan compilation. Continuous attached TID and EPC write/readback were subsequently verified on TCP virtual readers in slice 3. GPI transitions, actual vendor report values, additional expert access examples and independent review remain open. CLI remains freeze candidate; manual terminal acceptance and physical reader acceptance pending. SDK public API unchanged.

### V3 CLI acceptance: independent inventory lifecycle

Live inventory prepare/start/stop and resource-only refresh aligned with frozen public API. One-shot inventory defaults to inventory-only, with explicit --apply-configuration for old combined behavior. Three TCP virtual Reader workflow tests added. Tag command action-specific option checks, duplicate rejection and lock target validation added with 13 parser cases; CLI Release 144 passed, zero failures/skips. Shell parsing, completion/history, offline output and connection lifecycle review complete; redirected-input CLI process smoke test passed. One-shot cancellation and bounded cleanup fault cases verified over TCP; unconfirmed cleanup is explicitly reported. Settings editor semantic change detection, event preselection and apply JSON results corrected. TCP virtual tag User Bank read/write, TID selection/read and GPO on/off readback pass on 1.0.1/1.1/2.0; virtual EPC write/readback was subsequently verified on all three versions. All seven one-shot device groups share JSON results and exit codes. Full Release solution build 0 warnings/errors; 842 tests across 16 non-hardware projects passed (SDK 298, Interop 63, CLI 144). Expert resource commands require explicit IDs and confirmation; read-only AccessSpec add/list/delete verified on all three protocol versions; monitor lifetime, bounded frame history and non-interactive output covered. Quick configuration get/set (shell and one-shot) and local inventory get/set/save/prepare draft workflow validated with TCP virtual wire evidence. One-shot Tag/Configuration/GPIO reuse interactive handlers with structured results and JSON/exit codes; TCP virtual command regression added. Added reconnect, EPC/TID convenience access, independent Configuration/GPIO, inventory show/edit/validate/restart/reports/clear, scoped editors, and Plan compile/show/start/stop/release/clear. TCP virtual evidence covers independent configuration writes, restart/clear, Plan lifetimes, reconnect, and invalid tag/GPO command no-wire behavior. SDK unchanged; remaining manual interactive prompt review, independent CLI review and physical tag/EPC acceptance open.

### V3 final public API design freeze review

Zebra typed inventory builder completes the vendor entrypoint alignment. Source declaration index regenerated (165 public types, 2332 lines). Full solution Release build clean; all 16 non-hardware projects 735 passing, no failures/skips. Public-only external consumer examples compiled cleanly. Public design ready as freeze baseline, with explicit maintainer review required for subsequent contract changes. Independent review, CLI/Demo acceptance, dedicated cross-version and physical device/tag testing, packaging and release approval remain open. No physical execution or source commit/push.

### V3 independent buffers and concurrency contract

Independent positive TagReportCapacity and ReaderEventCapacity options and builder methods; all three defaults remain 1024. Reader/session report and observational event capacity wiring verified. Public guide documents overflow policies, ownership, threading, cancellation and reconnect. SDK/Interop/CLI/Impinj/Zebra 298/63/37/34/6 (438 passing); full solution clean. Prior full baseline 726, remaining tests not rerun and hardware not executed.

### V3 structured errors

Added LlrpResourceConflictException with reason and implicated ID lists; protocol operation exceptions expose nullable StatusName. Error/recovery guide distinguishes tag results, task exceptions and background events. All 16 non-hardware test projects passed (726 tests); complete solution builds cleanly. Hardware not executed.

### V3 independent validation and settings observation

Independent configuration and inventory validation APIs share diagnostics with combined settings validation. ReaderSettingsSnapshot uses Settings, Status and Resources; internal reverse projection remains. SDK/Interop/CLI/Impinj/Zebra 289/63/37/34/6 (429 passing), complete solution clean; hardware not run.

### V3 tag report convenience

Tid/TidHex project only known matching successful zero-offset TID reads. Unknown, failed or ambiguous reads retain raw results with empty TID; vendor serialized TID is separate. AccessOperationResults and Extensions normalize null to empty. TagTimestamp adds nullable UTC and uptime conversions. SDK/Interop/CLI 288/63/37 (388 passing); complete solution builds cleanly, hardware not executed.

### V3 inventory entrypoint review

PrepareInventoryAsync deploys disabled Settings resources without applying device configuration. Reader-level StopInventoryAsync and RequestTagReportsAsync replace the less explicit names; session/ROSpec StopAsync remain. SDK/Interop/CLI 282/63/37 (382 passing), full solution build clean; hardware not run.

### V3 tag selection and EPC convenience

TagSelection factories, result projections and WriteEpcAsync are implemented. EPC writing reads PC, preserves non-length bits and uses a conservative 29-word limit, with no atomic write or verification guarantee. All 16 non-hardware suites passed (714 tests, no skips/failures); solution builds cleanly. No hardware execution.

### V3 TID convenience API

ReadTidAsync is the one-shot TID read wrapper over ReadTagMemoryAsync. WithTid replaces the inventory builder ReadTid method and configures continuous attached reads. SDK/Interop/CLI 273/63/37 (373 passing, no skips). Physical tag coverage is not verified.

### V3 ordinary API usability corrections

StartPreparedInventoryAsync replaces the no-argument/CT-only StartInventoryAsync overload. AttachedData/ReadTid uses continuous AccessSpecs and inventory-report timing across all three wire versions; one-shot tag access remains finite. Added eight fluent RF and trigger/duration methods. StartExistingRoSpecAsync rejects confirmed deployments and non-Null start triggers; automatic expert resources can use observation-only attachment when running. API guide and declaration index updated. SDK 271, Interop 63, CLI 37 (371 passed, zero skips); complete solution build zero warnings/errors. Prior 698-test complete software baseline was not fully rerun; hardware not executed.

### V3 public API design review

The three-level public contract (Simple, Advanced, Expert) is enumerated in [V3 public API](../../guides/v3-public-api.md) and the [complete declaration index](../../guides/v3-public-api-reference.md). Plans support multiple AccessSpecs by ID; running exclusive Plans can borrow safe temporary tag access; AttachInventoryAsync observes one existing external execution without device writes on stop. The public identity and observation collections replace singular access members. All 16 non-hardware test projects passed (698 tests, zero failures/skips); complete solution build passed with zero warnings/errors. Hardware not run. The interface inventory is ready for maintainer review, with documented finite-resource, device-race and cross-version limitations. Independent review, CLI/Demo and physical acceptance remain release gates.

### V3 Settings to Plan transition

StartInventoryPlanAsync can replace an exclusive, fully disabled confirmed Settings graph by exact IDs without requiring a second ROSpec slot or deleting foreign resources. Foreign, changed and running graphs reject before mutation. Partial old-graph deletion prevents new deployment, retains old intent and requires explicit release of uncertain Plan authority. SDK/Interop/CLI 254/63/37 (354 passing). Hardware and remaining three-layer compatibility work are pending.

### V3 Simple/Advanced trigger parity

Managed Plans now support the same four standard start trigger kinds as Settings. Lifecycle decisions derive from the accepted protocol graph. Automatic triggers arm associated access before enabling the ROSpec, without explicit START_ROSPEC; repeating executions stay armed. Six new scripted 1.0.1 red/green cases passed; SDK/Interop/CLI 248/63/37 (348). Multiple AccessSpecs, tag access on scoped plans, transitions and hardware acceptance remain open.

### V3 vendor configuration and observations

Impinj reader facts are projected to ReaderPeripheralStatus.Extensions, not ReaderConfiguration.Extensions. Impinj facts are no longer valid settings JSON or writable configuration values. Zebra readback projects its existing configuration fields; Seuic defaults remain unchanged. SDK/Interop/CLI/Impinj/Zebra extension suites passed 242/63/37/34/6 (382 total); solution builds cleanly. The Simple/Advanced/Expert interoperability review remains open before API freeze, including trigger parity, explicit resource transitions and high-level tag access on caller-authored plans.

### V3 resource API consolidation

ObserveResourcesAsync is the sole paired observation API; DeleteAllResourcesAsync(ReplaceAll) is the explicit all-resource deletion API; ClearInventorySettingsAsync replaces ClearManagedSettingsAsync. Removed legacy synchronization flag and exposed InventorySession.IsCompleted. Combined delete rejects scoped Plan authority before mutation and invalidates claims on partial failure. SDK 242, Interop 63, CLI 37 passing (342 total); five duplicate removed-interface cases consolidated and two regressions added. Complete solution builds without warnings/errors. Vendor contract and final API freeze remain pending; no hardware run.

### V3 configuration and peripheral status

QueryConfigurationAsync now returns ReaderConfigurationSnapshot with Configuration and Status from one GET_READER_CONFIG. QuerySettingsAsync also returns Status. The three standard protocol adapters project antenna RF configuration separately from antenna properties and GPI state. Only the writable projection is accepted by ApplyConfigurationAsync; standard antenna properties/GPI configuration writes remain outside that API. Vendor extension facts are still a separate review topic. Current regression: SDK 245, Interop 63, CLI 37, all passing. LiveSmoke and the complete solution compile in Windows Release with zero errors/warnings; hardware tests were not run.


### V3 applied and observed state

On next/v3, AppliedInventory.SourceSettings carries the submitted high-level inventory intent with the confirmed deployment claim. CurrentInventorySettings and its separate store are removed. Claim loss immediately removes the applied source without deleting DesiredSettings. Plan and attached sessions do not fabricate Settings. ResourceObservation.HasForeignResources is nullable and only reports a value for a synchronized observation; stale historical facts remain in Snapshot. CLI status consumes grouped RuntimeState and ResourceObservation records. SDK/Interop/CLI: 344 passing tests (244/63/37), no skips; full solution and physical acceptance remain pending.

### V3 explicit inventory redeployment

On next/v3, StartInventoryAsync() starts only a confirmed retained deployment. RedeployInventoryAsync(policy) explicitly rebuilds retained Settings intent with a required takeover policy. The former policy-only StartInventoryAsync overload is removed; Live Shell uses the new redeploy API for --replace-all without a new Settings source. PreserveForeign rejects unclaimed same-ID definitions, and a missing intent rejects before sending commands. The SDK/Interop/CLI regression total is 340 passing tests (240/63/37), no skips; no full solution or physical acceptance is implied.

### V3 independent configuration API

On the development branch next/v3 (not released), QueryConfigurationAsync reads only device configuration, and ApplyConfigurationAsync validates and writes configuration independently of inventory. The combined Settings workflow remains available. These paths share the existing ConfigurationService. Neither deploys or takes over ROSpec/AccessSpec resources. Standard read-only status fields are not transmitted on apply. Desired configuration is updated only after success, while existing inventory intent is retained. The current scripted SDK/Interop/CLI regression result is 337 passing tests, zero skipped; this is not full solution or physical acceptance.


> 基准日期：2026-08-31

本文档只记录当前实现事实。开发计划见 [roadmap.md](../../roadmap.md)，用户入口见
根目录 [README](../../../README.zh.md)。

## 总结

项目当前提供四个相互协作的能力域：

- `LlrpNet`：LLRP 1.0.1/1.1/2.0 的协议模型、编解码、传输和扩展基础；2.0
  已有独立版本类型、Codec 和 Adapter 基线，真实设备互操作仍单列验收。
- `LlrpSdk`：面向应用的托管 `LlrpReader`，包含连接、Settings、Inventory、
  TagReport 和标准 Tag Access。
- `LlrpDevice.Abstractions`、`LlrpDevice.Server`、`LlrpDevice.Virtual`、
  `LlrpDevice.Virtual.Hosting`：版本中立设备合同、通用 LLRP 设备端服务、确定性 Virtual
  设备实现和公开生命周期门面。
- `LlrpCli`：通用客户端 Live Shell、一次性 `inventory`、标签操作和离线协议工具；
  `LlrpVirtualDevice.Cli`：虚拟设备的独立服务 CLI。

当前已完成 LLRP 1.0.1 与 Impinj 扩展的设备闭环，并提供 1.1/2.0 与 Zebra 的可用基线；
构建和自动化测试通过不等同于所有型号和协议版本的实机验收。

## 支持矩阵

| 能力 | 状态 | 说明 |
|---|---|---|
| LLRP 1.0.1 | 可用 | SDK 客户端与通用设备端 Server/Virtual 已完成对齐闭环；Virtual 标准默认设备暴露 4 根逻辑天线，并内置基于实机采集的 RF capability tables（Tx Index 1..193、2 项 Rx、41 项 RF Mode、16 个跳频点）；客户端未接线的 CLIENT_REQUEST_OP/RF Survey 仍按能力门控处理。详见 [设备端对齐表](../../coverage/llrp101-device-server-coverage.md)。 |
| LLRP 1.1 | 可用基线 | SDK 支持自动协商、强制版本策略和对应 Adapter；真实 Reader 型号/固件覆盖仍需持续验证。 |
| LLRP 2.0 | 协议层+SDK 适配器基线 | `V2_0` 类型/Codec/`Llrp20StandardModule` 已生成(433 文件,可复现);`Llrp20ProtocolAdapter` 六个切片已实现,`Auto`/`Force20` 协商接入,往返/翻译/事件投影/协商测试通过;未实机验收。 |
| Zebra 扩展 | 协议层+SDK 扩展基线(可信度存疑) | `LlrpNet.Protocol.Zebra` 线协议包(159 文件,可复现)+ `LlrpSdk.Extensions.Zebra`(`UseZebra()`、设置/报告选项/相位·GPS·XPC 投影,最小子集)。FX9600(161/96008,固件 3.32.37.0)真机已验证:连接、8 个能力参数强类型解码、配置查询、`zebra.configuration` 往返、`MotoTagPhase`/`BrandIDCheckStatus` 报告投影。官方 ICG 二进制页 `reserved` 位数与固件字节系统性偏移,已按抓包修正部分参数,其余报告/盘点参数(GPS/XPC/zone 等)仍缺实机字节级验证,需逐参数抓包标定。 |
| 托管 Reader SDK | 可用 | `ReaderSettings`、校验、应用、托管盘点和报告流已接入。 |
| 标准 Tag Access | 可用 | 支持读、写、锁、销毁和块擦除。 |
| Impinj 扩展 | 主线可用 | 已有扩展注册、Settings/Inventory/TagReport 管道；消息级 4/4、参数级 47/104 有 SDK 路径，R420 实测通过核心能力。详见 [coverage/impinj-extension-coverage.md](../../coverage/impinj-extension-coverage.md)。 |
| CLI | 可用 | Live Shell、一次性 `inventory`、Settings 应用流程和离线 Codec 已稳定；实时与离线命令均按显式版本支持 1.0.1/1.1/2.0，离线注册表还包含 Impinj 与 Zebra 扩展。 |
| Virtual Device | SDK 门面 + 独立设备端 CLI 已可用 | `LlrpDevice.Virtual.Hosting` 提供稳定的 `IVirtualDeviceHost`、`VirtualDeviceHostOptions` 和 `VirtualLlrpDeviceHost.Create(...)`，组合 `LlrpDevice.Server` 与 `VirtualLlrpDevice`，支持 Start/Stop/Restart、端点、客户端状态、解码报文事件，以及启动前注入标签。旧 `IVirtualLlrpDeviceHost`/底层属性保留为迁移兼容路径。内置 `llrp1.0.1_standard` 与 `impinj.r420.llrp-1.0.1` profile；后者由 `LlrpDevice.Virtual.Impinj` 提供 Impinj 能力/配置扩展。`LlrpVirtualDevice.Cli` 位于 `src` 根下，与客户端 `LlrpCli` 平级，支持默认交互 Shell、`server create/start/stop/restart/status/destroy` 生命周期命令、`run`/`live`/`validate`/`presets`、1.0.1/1.1/2.0、版本化 JSON、确定性 RF 和标准 Tag Access。Hosting/CLI 默认采用宽松 ROSpec 状态检查，`--strict` 可切换严格校验。1.0.1 标准默认设备暴露 4 根逻辑天线，RF capability tables 基于实机采集（Tx Index 1..193、Rx Index 1..2、41 项 RF Mode、16 个跳频点）。`live` 会自动创建/启动设备并进入 Shell，默认输出生命周期、客户端和 `RX/TX` 报文，但不会自己生成 LLRP 客户端指令。旧 `LlrpCli virtual-reader` 命令已移除。真实 RFID 模块/真实 RF 波形模拟、运行态重启自动恢复仍未交付。详见 [设备端对齐表](../../coverage/llrp101-device-server-coverage.md)。 |

默认值补充：已识别的 Impinj R420 6.4.1、Zebra FX9600 3.32.37.0 和 Seuic profile
均可在核心能力基线之上提供强类型厂商默认扩展；未知型号只保留能力可验证的标准值，
不会由 UI 或 CLI 猜测厂商频点、报告字段或设备参数。

Virtual Device 的当前默认组合还包括能力档案 `llrp1.0.1_standard`、Impinj R420
档案 `impinj.r420.llrp-1.0.1` 和独立的 `default` 寻卡数据源；标准档案落在
`src/LlrpDevice.Virtual/config/llrp/caps/`，Impinj 设备端扩展落在
`src/LlrpDevice.Virtual.Impinj/`，数据源落在
`src/LlrpDevice.Virtual/config/llrp/data-sources/`；
`src/LlrpDevice.Virtual/config/virtual-device.example.json` 只组合这些对象和行为参数，监听地址、端口、连接数
仍由 create/run 启动参数提供，不写入配置文件。默认数据源包含 6 张分布在 4 根逻辑天线上的
确定性标签；默认静态寻卡每轮以 85% 概率返回 1 张、其余轮次最多返回 2 张，并按 seed/轮次轮换标签。
`singleTagProbability` 与 `maxTagsPerRound` 可在行为配置或 CLI 启动参数中调整。

标准 `llrp1.0.1_standard` 档案使用通用身份：`ManufacturerId=0`、`ModelId=0`、
`FirmwareVersion=virtual-1.0.1`；其中的 RF 表只表示虚拟设备的能力数据，不代表
虚拟设备属于某个厂商。

虚拟设备的外部 LLRP 互操作已补充验证：Impinj R420 profile 可以接受 Impinj
ItemTest 2.10.0 的 LLRP 客户端连接，并在 LLRP 1.0.1 下进入盘点启动流程。该结论
只覆盖 LLRP 连接与盘点路径，不代表实现 ItemTest 的 mDNS、rshell/SSH 或其他非
LLRP 服务。

## 已实现的应用能力

### 托管 Reader SDK

- `LlrpReader` 负责连接、协议协商、能力初始化和生命周期管理。
- `ReaderCapabilities` 暴露 LLRP 标准能力门控:`SupportsClientRequestOpSpec`
  （客户端请求式访问）与 `CanDoRfSurvey`（RF 调查）。SDK 本身不实现这两种
  访问模式，仅提供门控;R430 固件 6.4.1.240 实测两者均为 false。
- 收到设备主动关闭（`CLOSE_CONNECTION` 消息）时回 `CLOSE_CONNECTION_RESPONSE`
  并在 `ConnectionChanged` 事件携带 `DeviceInitiatedClose` 标记,应用可区分
  “设备主动关闭”与“网络故障”。主动断开仍直接关 TCP。
- `ReaderExceptionOccurred` 事件暴露 Reader 内部异常（ReaderExceptionEvent）:
  Message + ROSpec/SpecIndex/天线/AccessSpec 上下文,用于故障诊断。
- `TagReport.PcBits` 暴露标签 PC 字（C1G2_PC）:EPC 长度/编码类型信息,
  变长 EPC 场景必须依赖它;配合 `InventoryReportSettings.IncludePcBits` 请求。
- `ReaderSettings` 是托管配置模型；支持 Reader Defaults、Generic Defaults、
  查询事实、编辑、校验、应用、序列化和清理。连接后的
  `GetDefaultSettingsAsync()` 使用当前 `Identity`、协商版本和 `Capabilities`
  生成设备相关基线：RF Mode/Tari 取能力表第一项、接收灵敏度取第一项、发射功率取
  最高功率值对应的索引，并将解析出的天线与 RF 参数同时写入 Reader 配置和 Inventory 意图。
  Impinj、Zebra、Seuic 扩展可继续通过默认值 contributor 加入型号/固件相关的强类型
  厂商参数；未知型号只返回保守的标准值，不伪造厂商能力。未连接时的
  `ReaderSettingsDefaults.CreateGeneric()` 仍是离线、非设备特定的便携基线。
- Reader 级 `AntennaConfiguration` 查询和应用会完整保留 `RFTransmitter` 的
  `HopTableID`、`ChannelIndex` 与 `TransmitPower`，避免查询快照回写时把跳频表
  ID 降为零。
- `StartInventoryAsync()` 返回独立的 `InventorySession`。报告出口按一次盘点内的
  首次消费者互斥选择：`InventorySession.ReadReportsAsync()` 只接收托管盘点报告，
  或 `TagsReported` / `ReadTagReportsAsync()` 选择连接级观察；同一生命周期内混用会
  立即抛出 `InvalidOperationException`。托管独占模式下，即使设备按报告选择器省略可选的
  `ROSpecID`，Session 仍会接收没有冲突 `AccessSpecID` 的标签报告。Tag Access 使用 SDK
  内部等待器，不会抢占公开回调。
- SDK 管理保留的 ROSpec/AccessSpec 资源；应用设置后保持停止，显式启动后才
  开始盘点。
- SDK 自有资源清理对已 inactive/disabled 或已不存在资源的设备响应按幂等成功处理，
  仅限带有匹配操作和明确状态/缺失描述的保留资源请求；其他操作和无关错误仍会抛出。
- 部署契约：持久 DesiredState 与设备 Observed 快照分离。带 Inventory 意图的
  `ApplySettingsAsync` 或 `StartInventoryAsync(settings)` 默认使用
  `ResourceTakeoverPolicy.PreserveForeign`，只替换 SDK 自有 ROSpec 14150、
  AccessSpec 14151 和可追踪临时资源；Raw/专家写入只使观测 Stale/Unknown，
  不清空 DesiredState。显式 `ReplaceAll` 才使用 LLRP id=0 删除全部标准资源。
  `ObserveResourcesAsync()` 只刷新设备快照，不是托管 API 的前置条件。
- `DeleteAllResourcesAsync(ResourceTakeoverPolicy.ReplaceAll)` 提供显式的
  全量盘点接管前置步骤：先用 LLRP id=0 清理全部标准 ROSpec/AccessSpec，再交给上层
  查询或部署新的托管盘点；传入 `PreserveForeign` 会直接拒绝，避免误用破坏性接管。
- 高层事务的默认请求超时为 30 秒；超时异常会包含请求消息 ID、请求/期望响应类型和
  未收到匹配响应的诊断信息，便于定位慢设备或丢响应。
- `StartExistingRoSpecAsync(roSpecId)` 可将 Raw/专家创建的 ROSpec 接入独立
  `InventorySession`，复用报告、停止和生命周期逻辑，停止时保留调用者资源。
- 标签访问 API 复用同一资源生命周期，不要求应用手写 AccessSpec。

### CLI

- Live Shell 提供 `connect`、`status`、`caps`、`settings`、`inventory` 和
  `tag` 等操作。
- `inventory start` 在新连接尚未读取托管资源时会先查询 `14150` ROSpec；因此设备上
  已保留的高层盘点资源可以直接启动，实际扫描范围仍以该 ROSpec 的 `AntennaIDs`
  为准。
- `settings show|edit|validate|apply|save` 提供简化的设置查看、编辑、校验和写入；
  `apply --defaults --yes` 吸收原 `settings defaults`，`validate` 承担原 `settings load`
 的"载入+校验"（`defaults`/`load` 子命令已移除，不保留别名）。`settings apply [--defaults|<file>] --yes`
  是唯一显式批量应用入口，不维护 CLI 草稿状态。默认 PreserveForeign；`--replace-all` 才会显式删除
  foreign ROSpec/AccessSpec。`sync` 只是刷新快照，专家资源操作后仍可直接使用 `inventory start` 或
  settings apply。`caps` 同时展示 `ReaderCapabilities.ResourceLimits`（未知容量保持 nullable，设备明确返回 0 则保留为 0）。
- Live Shell 的 `status` 默认只显示连接和托管生命周期状态；`status --full` 会刷新
  Settings、ROSpec 和 AccessSpec 并展示参数树。`caps` 会重新执行
  `GET_READER_CAPABILITIES(All)`，默认展示归一化能力表，`--raw` 展示完整响应参数树，
  `--json` 输出脚本友好的归一化数据。
- `settings edit` 可编辑 Reader 级 HoldEventsAndReports、Keepalive、事件通知、天线
  RF 索引，以及既有 Inventory 的基础盘点、报告常用字段、过滤器新增、触发器、AttachedData
  和厂商扩展；Priority、InventoryParameterSpecId、报告扩展字段、过滤器动作和周期
  StartAtUtc 不开放交互编辑。
  天线 RF 索引采用单组交互，并同步写入 Reader 默认配置与托管 Inventory ROSpec。
  编辑菜单支持预览、连接设备能力校验及应用前影响提示和二次确认；批量写入统一通过
  `settings apply [--defaults|<file>] --yes`（校验后直接下发，无重复校验）。
  `sync` 查询并刷新设备现状但保留 DesiredState；`inventory start` 可在 Stale/Unknown
  观测下直接协调 SDK 资源。需要删除全部标准资源时必须由 SDK API 显式选择 ReplaceAll。
  `inventory start --defaults|--settings <file>` 提供一段式部署+启动。
- 根级一次性 `inventory <host>` 与 Live Shell 共用 SDK 和 Settings 工作流，
  默认输出适合 Agent 使用的 JSON。
- 根级在线一次性 `status <host>` 与 `caps <host>`（均支持 `--llrp`/`--vendor`/`--output json|table`）
  连接→查询身份/协商/扩展或 GET_READER_CAPABILITIES→自动断开，默认 JSON 输出，供 Agent 在线冒烟。
- `inspect`、`decode`、`validate`、`encode` 为离线协议诊断命令，`--llrp` 支持
  auto/1.0.1/1.1/2.0 版本感知；离线 Codec 已注册 1.0.1/1.1/2.0、Impinj 与 Zebra 模块。
- `encode` 支持 `--llrp` 与 `--requested-data`，消息目录单源（`Helpers.CreateEncodeMessage`）。
- 实时命令 `--llrp`/`--vendor` 现支持 2.0 与 zebra（`"2"` 映射修正为 Force20）。
- `tag sequence` 支持结构化 `--read/--write/--erase/--lock/--kill` 旗标。
- 离线工具消重：standalone 与 Live Shell 的 `inspect`/`decode`/`validate` 合并到 `OfflineProtocolTool` 共享核，
  两个入口只做参数适配；`decode` 的 standalone `--output json` 分支保留；`encode` 消息构造已单源。
  删除了未接线的死代码 `LlrpFrameAnalyzer`（语义分析半成品，从未被调用）。

### 通用 LLRP Device Server 与 Virtual Device

- `LlrpDevice.Abstractions` 定义 `ILlrpDevice`、`IInventoryExecution`、设备身份/能力/
  配置、标准 C1G2 Tag Access、观察结果和结构化事件；不引用 `LlrpNet`、`LlrpSdk`、
  生成协议类型或 Virtual 项目。
- `LlrpDevice.Server` 是独立设备端 TCP 服务，复用 `LlrpNet` 的 accepted-TCP transport、
  `LlrpSession`、`LlrpCodecRegistry` 和 Frame Observer；不引用 `LlrpDevice.Virtual`，
  负责 1.0.1/1.1/2.0 dispatch、初始化、Capabilities、GET/SET_READER_CONFIG、完整
  ROSpec/AccessSpec 状态迁移、KEEPALIVE/ACK、CLOSE_CONNECTION、RO_ACCESS_REPORT、
  标准 C1G2 Read/Write/BlockWrite/Lock/Kill/BlockErase 和故障注入。ROSpec 中的
  `ROReportSpec`、`TagReportContentSelector`、ROBoundarySpec 触发器、报告 Hold/Release、
  `GET_REPORT` 和 `ENABLE_EVENTS_AND_REPORTS` 已接入；虚拟 Host 的报告间隔/次数只是
  测试调度参数，不替代 LLRP 报告字段。
- `LlrpDevice.Virtual` 只实现 `ILlrpDevice`，提供确定性标签/内存/锁/销毁状态、
  `static`/`moving-tags`/`noisy` 观察策略、天线过滤、RSSI 抖动和多实例隔离；不拥有
  LLRP 资源状态机或协议版本类型。
- `LlrpDevice.Virtual.Hosting` 提供 `IVirtualDeviceHost`、
  `VirtualDeviceHostOptions` 和 `VirtualLlrpDeviceHost.Create(...)`，是上层应用启动、停止、
  重启虚拟 LLRP 设备并在启动前注入标签的稳定入口；它不维护多设备目录或跨进程恢复。
- `ILlrpDeviceProtocolModule` 和 `ILlrpDeviceMessageHandler` 是设备端扩展边界；模块在
  接受连接前注册 Codec 和 Handler，Handler 先于标准 profile 处理匹配报文。
- `VirtualDeviceConfiguration` 读取版本化本地 JSON，保存能力档案选择、独立寻卡数据源引用
  和设备/寻卡行为预设（报告节奏、TID/User memory、RF 可观察场景和随机种子）。
  监听地址、端口和连接数只接受 create/run 的启动参数，不落入配置文件；配置只在显式
  `--config` 启动或校验时加载，不自动扫描文件，也不保存运行中的 ROSpec/AccessSpec 图。
  当前内置能力档案为 `llrp1.0.1_standard` 与 `impinj.r420.llrp-1.0.1`，默认寻卡数据源为
  `default`。SDK/CLI 详见 [Virtual Device SDK and CLI guide](../../guides/virtual-device-cli.md)。

### LLRP 1.1 Reader 连接边界

- `Auto` 连接先建立 TCP，再用 LLRP 1.1 `GET_SUPPORTED_VERSION` 查询；协商成功后
  发送 `SET_PROTOCOL_VERSION(1.1)` 并切换到 1.1 Adapter，明确不支持时回退 1.0.1。
- `Force101` 跳过版本协商；`Force11` 协商失败、超时或 Reader 不支持时连接初始化失败，
  不会静默回退到 1.0.1。
- 连接成功后，标准 Settings、Inventory、TagReport 和 Tag Access 使用协商版本的
  消息/参数类型；1.1 的真实设备互操作尚未由当前自动化测试完整覆盖。
- 重连成功后，SDK 会自动查询设备当前的 ROSpec/AccessSpec 状态并对齐内部状态：
  若 SDK 托管 ROSpec 仍在则保留会话继续接收报告；若已丢失（如设备重启清空配置）
  则结束旧会话并回到 Idle，由应用显式重建期望状态。只对齐设备现状，不会重放
  应用之前的期望配置。
- 重连后若设备配置了 `HoldEventsAndReportsUponReconnect=true`，SDK 会在状态同步
  完成后发送 `ENABLE_EVENTS_AND_REPORTS` 释放被挂起的事件/报告（内部逻辑，不新增
  公开 API；hold 未配置时不发送）。已由 `LlrpSdk.Hardware.Tests` 真机验证
  （Impinj R430 固件 6.4.1.240）。

### 协议与扩展

- 协议定义通过 XML/YAML 导入、校验和生成器维护，生成的 `.g.cs` 不手工编辑。
- `ILlrpProtocolAdapter` 是 SDK 的唯一版本边界:前向编译/翻译、反向反解析
  (`ParseManagedRoSpec`)、事件投影、标准消息构造/分类与连接前版本协商全部
  收敛在版本边界内;`LlrpReader` 门面零版本类型引用(机器强制)。
- `UseImpinj()` 提供 Impinj 扩展入口，但它只是注册 Codec 和候选 Reader Extension；连接后只有在
  标准身份与协商版本匹配（当前为 Impinj + LLRP 1.0.1）时才激活。普通设备连接仍按标准 SDK 工作，
  不发送 `IMPINJ_ENABLE_EXTENSIONS`，也不会产生 Impinj 默认值、配置查询或 TagReport 投影。
  应用在使用 Impinj Settings 前应检查 `reader.Extensions.Get<ImpinjReaderExtension>()`；当前版本未激活
  时不会发送厂商字段，因此成功应用标准部分不代表 Impinj 选项已被设备接受。
- `ILlrpFrameObserver`、日志和连接事件可用于诊断与监控。

## 当前缺口

独立虚拟设备 CLI 现在默认进入设备交互 Shell：可以显式执行
`server create`、`server start`、`server stop`、`server restart`、
`server status` 和 `server destroy`，并用 `logs on|off|status` 控制生命周期、
客户端连接和解码后的 RX/TX LLRP 报文输出。`live` 会自动创建并启动虚拟
设备后进入同一个 Shell；它观察外部 LLRP 客户端产生的流量，不会自己生成
客户端指令；`run` 仍是安静的前台服务模式。
单客户端默认配置采用“新会话替换旧会话”，因此 WPF/SDK 的 Probe、Activate、
Settings 短连接可以在断开后立即重连，而不会被旧会话的异步清理窗口误拒绝。

- LLRP 1.0.1 完成度审计:协议层 42 消息 / 111 参数全覆盖,SDK 层 42/42 消息
  有业务路径或已定案（`CLIENT_REQUEST_OP` 经实机实测设备不支持,SDK 不接线、
  仅提供 `SupportsClientRequestOpSpec` 门控）;`ReaderExceptionEvent` 已暴露为
  `ReaderExceptionOccurred`,`TagReport.PcBits` 已投影。详见
  [coverage/llrp101-sdk-coverage.md](../../coverage/llrp101-sdk-coverage.md)。
- 1.0.1 虚拟设备端对齐已完成：通用 Server/Virtual 覆盖客户端已使用的能力（包括
  Regulatory/RF Mode 能力表）、配置、
  ROSpec/AccessSpec、触发器、过滤器、报告 selector/缓冲、事件、Hold/Release、标准
  C1G2 Tag Access 和主动关闭；未接线的 CLIENT_REQUEST_OP/RF Survey 保持明确门控。
  报告字段和触发控制来自 LLRP ROSpec/Reader Config；Simulation 只生成每轮可观察标签。
  `AISpecStopTrigger` 的独立时间线、SET_READER_CONFIG 级 ROReportSpec 作为新 ROSpec 默认值、
  以及基于 Tx/Rx/RF Mode/Tari/信道的物理 RF 计算仍未实现。
  详见 [llrp101-device-server-coverage.md](../../coverage/llrp101-device-server-coverage.md)。
- 2.0 适配器已实现(编译/反解析/事件投影/协商),但没有实机互操作闭环。
- Zebra SDK 扩展已实现(最小子集);FX9600(161/96008,固件 3.32.37.0,LLRP 1.0.1)真机已验证:8 个能力参数强类型解码、
  报告能力 `MotoTagPhase`/`BrandIDCheckStatus` 按门控开启并投影(如 `zebra.phase`),设备不支持 1.1(实测
  `GET_SUPPORTED_VERSION` 回 `M_UnsupportedVersion`,与 ICG 1.0.1 基线一致)。
- **Zebra 定义可信度风险(未闭环)**：官方 ICG(72E-131718-13EN)二进制页的 `reserved` 位数与固件实际字节
  **系统性偏移**(PDF 多算 24 位),已按实机抓包修正 8 个能力参数 + `MotoTagPhase`/`BrandIDCheckStatus`;
  但其余报告/盘点参数(如 `MotoTagGPS`、`MotoC1G2ExtendedPC`、`MotoTagReportContentSelector` 的其余标志、
  `MotoZoneInfo` 等)仍**缺乏实机字节级验证**。官方 PDF 与 `zebra.yml` 已出现偏差,不能把任何单一来源
  (PDF/SDK/yml)当权威——需逐参数抓包验证 `reserved`/字段宽度后才能在 `zebra.yml` 标定,并补 round-trip 测试。
- LLRP 2.0 与 Zebra 的 CLI 离线/实时命令已接线，但 2.0 的真实设备互操作仍需实机验收。
- 其他厂商/型号/固件的扩展能力目录仍需按实测证据补充。
- 未激活厂商扩展的高层 Settings 当前不会自动 fail-fast；应用必须先检查 active extension。后续可在
  核心 Settings 校验阶段增加“扩展未激活/无 contributor”诊断，避免调用方遗漏检查。
- Virtual Device 当前不驱动真实 RFID 模块、不模拟真实 RF 波形，也不自动恢复进程重启前的
  ROSpec/AccessSpec/托管盘点状态；这些不是本轮本地 JSON 预设的目标。通用
  `LlrpDevice.Server`、`ILlrpDevice` 合同、确定性 RF/Tag Access、Host 生命周期和
  独立设备端 CLI 已经交付；厂商设备端 profile、完整原始 LLRP 配方编辑和更多故障预设仍属
  后续工作，边界见 [ADR 0007](../../adr/0007-llrp-device-server-device-abstraction.md) 与
  [ADR 0008](../../adr/0008-single-virtual-device-sdk-and-cli.md)。
- 实机验收范围仍小于自动化测试覆盖范围。

## 验证状态

截至基准日期，解决方案构建为零警告、零错误，共 546 项自动化测试全部通过；其中
`LlrpDevice.Abstractions.Tests` 覆盖合同模型和依赖边界，`LlrpDevice.Server.Tests` 覆盖
  非 Virtual Scripted Device、生命周期和配置隔离，`LlrpDevice.Virtual.Tests` 覆盖确定性
  RF、Tag Access 和实例隔离，`LlrpDevice.Virtual.Hosting.Tests` 覆盖 SDK 门面生命周期，
`LlrpVirtualDevice.Cli.Tests` 覆盖独立 CLI 的帮助、默认交互 Shell、设备配置校验、
  server 生命周期和前台启停，
  `LlrpCli.Tests` 覆盖客户端 CLI 的帮助、解析和诊断入口，
`Interop.Tests` 覆盖通用 Server/Virtual Device Host 的 1.0.1/1.1/2.0 SDK 端到端能力（含 Regulatory/RF Mode 表）、盘点与标准 Tag Access、
报告触发/缓冲、状态感知过滤、附加数据、GPI/Reader Event、主动关闭、故障注入和设备端 Handler。
生成管线经 `--verify` 逐字节复现验证:1.0.1 XML(364 文件)、1.1 YAML(395 文件)、
Impinj XML(267 文件)、2.0 delta(433 文件)、Zebra YAML(159 文件)均与已提交产物一致。
2026-08-14 适配器边界重构后真机复验:标准设备 `192.168.40.88` 6/6、
Impinj R420 `192.168.40.87` 12/12 通过(证据见
[acceptance/reader-interoperability.md](../../acceptance/reader-interoperability.md))。
其中 `LlrpSdk.Tests` 含版本边界守护测试(`ArchitectureGuardTests`):`LlrpReader`
源码零版本类型引用,以及 1.0.1/1.1 往返与等价测试(编译→反解析往返、报告翻译
双版本等价、ROSpec 线字节等价、事件投影双版本等价)。
发布前仍需按 [互操作验收标准](../../acceptance/reader-interoperability.md) 验证目标
设备组合。

## V3 architecture reorganization (next/v3)

Development preview, not the v2 release contract. InventoryPlan compilation and scoped caller-authored deployment, internal ResourceCoordinator, independent ObserveResourcesAsync, wire-based Typed/Raw resource-effect classification, and confirmed AppliedInventory identity are implemented. See [runtime evidence](../../agents/v3-runtime-evidence.md). SDK 134, Interop 53 and CLI 37 passed on Windows Release. Full state/lifetime unification, hardware acceptance and release remain open.

### Experimental Rust TUI (feature/v3-tui)

Separate feature branch; not yet integrated into the V3 CLI. Q29 starts in
a Grok-style fullscreen main view with centered dialogs, and retains the
inline fallback. The C# NDJSON Host and frozen SDK contracts remain unchanged
by the Q29 presentation work. The first cloud review slice addresses terminal
fallback, persistent unknown-outcome warnings, shared dialog close clicks and
ordinary fullscreen review visibility. The follow-up fidelity slice aligns the main frame, fullscreen composer,
welcome geometry and modal widths with the stored reference frames and
pinned upstream layout. The next slices add grouped Commands, searchable
collapsible Keyboard Shortcuts with detail view, fullscreen completion count,
a concise idle dock, contextual output modal hints and compact live EPC table.
Source changes and new tests await
compilation and Windows regression; Q28's recorded passing counts do not
validate Q29. See [TUI handoff](../../agents/v3-tui-handoff.md), [ADR 0010](../../adr/0010-v3-tui-product-boundary.md)
and the [retired Q29 captures](../../images/tui-q29/README.md).

Q30 presentation candidate: main transcript reflows retained typed results; Dashboard combines the existing bounded live tag sample with read-only Overview and Diagnostics tabs. F2 opens Dashboard, F5 remains a compatibility alias to Tags, /dashboard is a local command; unsupported alternate screen falls back to compact sample. No Host/SDK changes. Compile, Windows terminal and hardware acceptance remain pending.
Welcome is now brand-only with no F6–F8 actions; global help curates primary shortcuts and leaves internal navigation to the relevant panels. No visual or compiled acceptance yet.
Q30 follow-up: direct PageUp/PageDown history when the fullscreen prompt is empty, End follows newest output, and scrolled viewport shows position. Dashboard allows passive frame observation and /dashboard completion; no automatic device requests. Updated SIM/SDK/monitor PTY expectations for the tabbed layout; tests not executed.
Q30.1 candidate: typed capability/configuration/GPIO/status tables, new LLRP wordmark, separate Diagnostics view and bounded frame stream. Windows compile, screenshots, full interaction and hardware validation remain open.
Q30.1 follow-up: width allocation and multiline cell wrapping keep tables readable before falling back to records; diagnostics can observe an active SIM diagnostic. Source-only regression changes.

Q30.2 visual polish candidate: stronger contrast, spacing, overview metrics, live tag header rules, stable read-only diagnostic line browser, grouped Commands, F1 expanded by default. Based on 74631d3 evidence, not a new verified render. Windows build, full regressions, and fresh captures pending.
