# Rust command result audit — 2026-12-12

Scope: the 81 canonical paths in [InteractiveCommandCatalog](../../../src/LlrpCli.Core/InteractiveCommandCatalog.cs), the existing [SDK session](../../../src/LlrpCli.Host/SdkSession.cs) and [Rust result types](../../../src/LlrpCli.Tui/src/protocol.rs). The matrix is a source review. The evidence column identifies runtime samples, not execution of every action. Short acknowledgments, usage errors and unstructured messages remain text. Confirmation scope, risk, target, tokens and manual authorization use the existing review flow.

| Commands | Rust presentation | Runtime samples |
|---|---|---|
| help, exit, reader connect / reconnect / disconnect | Text and session state | Connection and exit |
| reader status / capabilities | Properties, RF counts, power, sensitivity, channels and modes | [Reader](audit-reader.png), [capabilities](audit-caps.png), [group navigation](audit-group.png) |
| inventory get / set / validate / prepare / start / restart / reset / clear / load / save | Current and applied intent, grouped options, ordered filters, antenna RF, reader limits, diagnostics or scoped review | [Get](audit-inventory.png), virtual set, prepare preview, start, restart |
| inventory stop / status / reports | Acknowledgment, session properties with intent detail, report rows | [Status](audit-status.png), virtual stop and reports, [physical timeout](audit-reports.png) |
| configuration show / get / save | Overview, domain groups, scalar record tables, individual values or file location | [Settings](audit-settings.png), virtual keepalive query |
| configuration set / validate / apply | Change columns, diagnostic fields, full review and grouped readback when supplied | Virtual set preview and cancel |
| gpi list, gpo list / set | Port state and configuration, requested change and readback | [Inputs](audit-gpi.png), [outputs](audit-gpo.png), virtual output change |
| plan compile / show / start / stop / release / clear / import / export / validate / set / edit | Deployment properties, authority, local definition, byte detail for show | Virtual compile, show, set, edit, validate and clear |
| plan tree, rospec tree / draft, accessspec tree / draft | Definition properties or field paths and a foldable tree when fields exist | Virtual Plan tree and local ROSpec draft |
| rospec list, accessspec list, resources review | Resource rows, observation, pending work | [Resources](audit-access.png) |
| rospec add / enable / disable / start / stop, accessspec add / enable / disable | Target and observation, reserved resource warnings | Virtual ROSpec add |
| rospec run / attach / detach | Session properties | Source only |
| rospec delete, accessspec delete, resources delete-all | Exact scope in review, target and related resource tables on completion | Source only |
| tag targets / read / read-tid | Selectors, identity and read properties with byte offsets | Physical empty targets, virtual read |
| tag write / write-epc / lock / kill / erase / sequence / review | Review text or per-OpSpec outcomes when returned | Virtual write dry run and cancelled preview |
| protocol inspect / decode / validate / encode / tree / edit | Frame header, model, codec result, bytes and available fields | Virtual offline encode |
| protocol request / transact / send | TX/RX headers, exact or reconstructed response, status, bytes and review | Source only |

## Interaction

At an empty prompt F4 opens the latest retained result. Esc returns directly. Tab and Enter open a historical block. In that viewer r switches between source and formatted output. Brackets jump between groups. On a formatted table c opens a format chooser. 1 copies TSV, 2 Markdown, 3 CSV and 4 HTML source. The complete retained table is copied, including headings and offscreen rows. It cannot recover data omitted by the Host. Clear a filter first. Spreadsheet formats guard formula-like text with a leading apostrophe. Import identifiers as text in a spreadsheet to preserve leading zeros. The normal y action still copies a line or visual selection. In a tree, Left collapses or moves to the parent, Right expands or enters a child, Space toggles a branch and p copies the original path. Use English input if the IME intercepts letter keys.
## Verification

Windows Terminal client area 1113 × 627, default dark profile, Unicode. Grok Build 1.0.106 and LLRPCSharp were captured at the same size. The Grok reference pair is local under artifacts/llrp-tui/audit-reference. Both command pickers use a centered grouped list, search and three actions. LLRP keeps its own brand-only [welcome](audit-welcome.png), a catalog counter and a status strip. The [command picker](audit-commands.png) lists 92 instead of 105 rows after folding advertised aliases into canonical entries. [Help](audit-help.png) has three footer actions. The larger result modal deliberately uses 90% width instead of the command picker's 70%.

[Config overview](audit-config.png) · [Grouped settings](audit-settings.png) · [Copy chooser](audit-copy.png) · [Antenna options](audit-rf.png) · [Plan](audit-plan.png) · [Preview](audit-tree-preview.png) · [Tree](audit-tree.png) · [Folded](audit-fold.png) · [Protocol](audit-protocol.png) · [Narrow resize](audit-narrow.png).

The physical reader returned LLRP 1.0.1. The Plan was compiled locally only. No deployment, reader configuration changes, RF inventory, resource changes or tag writes on hardware. Idle GET_REPORT timed out at about 5 seconds. See the [hardware log](../../acceptance/reader-interoperability.md). Screenshots include intermediate checks of GPIO, resources, narrow resize and the timeout before the final shortcut cleanup.

Both Test-InlineTui.ps1 configurations passed 414 tests each. All 12 non-package PTY scripts passed in the working tree, plus Test-InlineTuiPackagePty.py against the self-contained win-x64 folder. The SDK PTY run includes pre-existing local expectations for intent, read data and status rows. Clipboard system writes were disabled for the three interactive copy checks. The formatters and internal copy were tested, not paste into Excel or another external app. Executable SHA-256 079742EE5A750C3C85824A0338E4D458C205ADC2E33369F6A67AB1D47E1AF7B4.

Remaining differences include whole-table rather than rectangular mouse copy, limits on retained data, header-driven sort and numeric alignment, some vendor field names, and text-only Host messages. Width changes preserve the source section where possible. Filtered, visually selected and wrapped content retains its current projection during interaction. Reopen to reflow if needed. Real Diagnostics, localization and full device acceptance are outside this round.

## Inline table follow-up

Historical grid captures before the state-based tip change. Windows Terminal, 1113 × 627, same client size as the Grok comparison. On the Impinj R420 at 192.168.40.87, reader status, inventory get and gpi list were checked without starting inventory or mutating the reader. [Startup](grid-start.png) · [Tip visible](grid-status.png) · [After six seconds](grid-idle.png) · [Inventory](grid-inventory.png) · [Four GPIO rows](grid-ports.png) · [Input replaces tip](grid-input.png).

The transcript uses full cell borders, a compact grid for longer tables and a mouse action row underneath. The four copy targets use the retained section ID and the painted rectangle. They operate on all retained rows even if only a preview is visible. HTML exports escaped table markup as text. The [clipboard unavailable feedback](grid-feedback.png) was captured with system clipboard writes intentionally disabled. Format and hit-target tests ran locally. External paste and rich HTML clipboard interoperability are unverified. Native inline fallback remains text-only.

Both Rust test configurations passed 416 tests each. The 12 non-package PTY scripts passed, including the virtual SDK run with pre-existing local expectations. The packaged PTY test passed against win-x64. Executable SHA-256 DB5D730B1D7F3913C5D3BB3CCFFCE6194B11849C0125C11EDAE370E8BAFDC78F.

## State-based guidance

The six-second timer was removed. Windows Terminal with the self-contained SDK package showed the [connection syntax](tips-connect.png) after eight seconds and [next commands](tips-ready.png) after nine seconds connected to 192.168.40.87. The next [status result](tips-status.png) no longer shows the connection hint. Clicking Copy HTML reached the [clipboard feedback](tips-click.png) with external clipboard writes disabled. The session was disconnected without starting inventory. Both Rust configurations passed 416 tests each and all 13 PTY scripts passed in the working tree. Package SHA-256 B61A3884B2F0CD9590519A29BE565A293FC03DFBF98BDF16E7FCCB606EF9FE2D.

## Resource review and live Tags

Windows Terminal, 1113 × 627 client pixels. The SDK connected to 192.168.40.87 on port 5084 using LLRP 1.0.1. This was a UI smoke test, not a reader interoperability qualification.

- [Connection](ui-connect.png), [preflight](ui-rospec.png), [review](ui-review.png), [cancel and re-list](ui-preserved.png). The reader reported one disabled ROSpec 14150.
- With explicit permission, [selected Remove & start](ui-selected.png). The old ROSpec was replaced. No restoration of its original configuration was attempted.
- [Overview](ui-overview.png), [live sample](ui-tags.png), [RSSI header click](ui-sort.png), [row click and Enter](ui-detail.png), [744 × 502 resize](ui-narrow.png). These are live frames at different times. The selected EPC persisted through resize.
- [Stop](ui-stop.png) showed seven tracked EPCs, 140 reads and zero reads/s. [Post-stop list](ui-after.png) showed ROSpec 14150 disabled with a stale observation indicator. [Disconnect](ui-disconnected.png).
- The live captures precede the final compact numeric column adjustment and takeover heading cleanup. Very long EPCs are still clipped in the list. Use details or copy for the full identifier. Export covers all matching retained rows, including rows outside the viewport.
- Final self-contained win-x64 build reconnected for a [read-only list](ui-final-reader.png) and [idle Tags](ui-idle.png), then disconnected without starting another inventory. [Final SIM resize](ui-final-narrow.png) shows a full 24-character EPC at 744 × 502. [TSV click](ui-copy-test.png) verified the unavailable-clipboard path with system clipboard disabled. Format and filter contents were checked by Rust tests, without replacing the desktop clipboard.
- 418 Rust tests passed. Windows PTY runs passed for Test-InlineTuiPty.py, Test-InlineTuiLiveMonitorPty.py (including explicit fallback) and Test-InlineTuiSdkPty.py (disposable virtual reader). The SDK run included pre-existing local assertion changes in that script.
