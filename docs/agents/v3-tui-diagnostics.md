# V3 TUI — open Diagnostics integration issue

## Implemented on feature/v3-tui (2026-12-12)

SDK Host registers a transport observer on each new reader. Open /diagnostics and press c to start or stop. Esc leaves capture running. x clears retained observations. Capture defaults off and stays local, including across reconnects within this Host. Captured bytes can contain sensitive data. Up/Down pauses selection, End follows, Enter opens header and offset hex, t toggles decoded parameter paths and values for that retained frame, y copies the selected line. Filter with / then e.g. `rx type=61`, `id=5` or `link=1.1:5` (session, stream, ID). Shared IDs indicate candidate associations only. Source UTC comes from the observer, SDK notices use receipt UTC.

Host nonblocking queue limits are 128 events, 256 KiB of payload, 4096 bytes per frame with explicit truncation, 16 events per pull. No background stdout frame stream. Rust retains up to 2000 lines / 1 MiB. Capture drops, queue evictions and UI expiration are separate from report loss. Full frames are decoded for their message class with the existing registry, unknown bodies keep raw hex. No file capture. Test-TuiTagView.py exercised real TCP loopback across 1.0.1, 1.1, 2.0, switching during inventory and reconnect. R420 read-only test observed GET_ROSPECS and response, ID 5. The Windows Terminal loopback load run verified eviction reporting, with 1,336 evicted frames and zero inventory drops in one capture. Decode requests use only the selected hex, validate the exact header and render at most 128 projected fields. Stale replies are ignored. A malformed frame leaves the hex available. On the physical R420 the [stalled consumer test](../images/tui-q30/tracked-acceptance.md#usage-reports-and-physical-observer-backpressure) retained the latest 64 GET_ROSPECS pairs and evicted 12 frames. Remaining acceptance includes streaming inventory load and Zebra. Interactive tree editing and PCAPNG are outside this viewer.

## Historical review and acceptance checklist

Original source review, 2026-12-12. Reviewed baseline: `6f63954a643242cf0fb64bec0c5b9fca6785f980`.
This is a follow-up to [ADR 0010 Q30](../adr/0010-v3-tui-product-boundary.md) and [Q30 layout](v3-tui-q30.md), not an amendment to accepted ADR decisions or a claim of implementation.

## Reproduction and impact

Maintainer observation: while inventory is running on a physical reader, opening Diagnostics shows Host Ready, Frame observation Off, Diagnostic active No, Pending commands 0, Untracked EPCs 0, Dropped reports 0, and an empty event stream. This does not imply inventory failed. No hardware reproduction was performed in this source-review pass.

The recent diagnostic browser polish (ee75834) and typed inventory status regression (6f63954) do not close the real capture integration gap. The [Q30 screenshot evidence](../images/tui-q30/README.md) is SIM evidence, not physical reader frame-capture acceptance.

## Verified current behavior

- [Rust reader console](../../src/LlrpCli.Tui/src/reader_console.rs): `diagnostic_log` receives `HostEvent::Frame` and the special diagnostic started/completed path, not ordinary inventory telemetry or ordinary command results/errors. `/diagnostics` opens a local read-only viewer; Dashboard's d action enters that viewer. It does not enable capture.
- [Telemetry view](../../src/LlrpCli.Tui/src/grok_ui/telemetry.rs) and [diagnostic browser](../../src/LlrpCli.Tui/src/grok_ui/diagnostic_browser.rs): bounded event browsing, text filter, selection, detail and copy exist; current fields report available state, not a complete diagnostic feed. The existing event timestamps identify local receipt, not reader time.
- [SIM Host](../../src/LlrpCli.Host/Program.cs): `monitor frames`, `monitor none` and `diagnose` drive synthetic frame/diagnostic events. They are not real reader commands.
- [SDK Host](../../src/LlrpCli.Host/SdkSession.cs) and [interactive catalog](../../src/LlrpCli.Core/InteractiveCommandCatalog.cs): no real frame observer registration or frame/monitor producer; the status projection sets frames to false. The catalog does not expose the SIM monitoring/diagnose commands. Inventory reports are independently aggregated (200 ms snapshots); they are not raw frame events. The diagnostic-active flag is not an inventory-state flag.
- Existing SDK extension points: [WithFrameObserver](../../src/LlrpSdk/Reader/LlrpReaderBuilder.cs), [ILlrpFrameObserver](../../src/LlrpNet/LlrpNet.Core/Diagnostics/ILlrpFrameObserver.cs), [LlrpFrameObservation](../../src/LlrpNet/LlrpNet.Core/Diagnostics/LlrpFrameObservation.cs), [LlrpFrameJournal](../../src/LlrpNet/LlrpNet.Core/Diagnostics/LlrpFrameJournal.cs). [ReaderConnectionSession.OpenAsync](../../src/LlrpCli.Core/ReaderConnectionSession.cs) accepts a builder configuration callback. Reuse these; no frozen public SDK API expansion is required for the proposed capture seam.

## Proposed work (not implemented; interaction details subject to review)

Dashboard remains the normal operational view (reader state, inventory rate, sampled tags). Diagnostics remains a separate full-screen in-terminal technical view. Opening, closing or filtering a view must not send reader commands or change inventory. Explicit capture controls are separate from navigation.

- [ ] P0 — Register a session-scoped, switchable frame observer before connecting in SDK Host. Capture off by default; explicitly enable/disable without reconnecting or stopping inventory. Expose truthful capture availability/state; do not present SIM-only diagnostic flags as real reader capabilities.
- [ ] P0 — Use bounded nonblocking best-effort capture, with borrowed frame bytes copied before asynchronous retention, concurrent RX/TX safety, explicit event/byte limits and dropped/evicted capture counters distinct from SDK tag report loss. Do not block transport, flood stdout or add a second tag-report consumer. Keep connection generation and shutdown/reconnect boundaries explicit.
- [ ] P0 — Extend private Host IPC with typed frame/monitor state and bounded delivery. Show source observation UTC timestamp, direction, connection generation, message type/ID and length when actually available. Distinguish receipt time from transport observation time; never infer reader timestamps. Preserve exact bytes only within bounded capture policy.
- [ ] P0 — Provide visible explicit start/stop capture affordances, an actionable empty/off state, retained events, pause/follow and safe focus/draft preservation. Keep the existing Q26 one-command/review gates and Q30 navigation. Specific command names/keys are not decided here.
- [ ] P1 — Structured detail using existing protocol codec/workflows and negotiated version, hex, filtering by direction/type/ID, and meaningful connection/SDK error events. Unknown/invalid/vendor messages must remain inspectable without invented fields. Keep sensitive tag/password payloads out of normal transcript and avoid unintended persistence.
- [ ] P2 — Evaluate explicit export and PCAPNG interoperability separately; not part of P0 or an existing capability claim.

## Acceptance gates

- SIM: verify explicit control, real vs synthetic labeling, filter/detail, stable selection, empty/off behavior and focus. SIM is not wire evidence.
- SDK loopback (1.0.1/1.1/2.0): confirm actual TX/RX bytes, directions, correlation and capture state; toggle while inventory runs; verify no additional reader requests due to navigation/capture toggling, no duplicate report outlet, no mutation/review bypass. Exercise reconnect, disconnect, queue overload, retention, malformed/unknown messages, cancellation and shutdown; distinguish capture loss from inventory loss. Run both Rust configurations, Host and relevant IPC/ConPTY regressions.
- Physical readers: repeat on available Impinj and Zebra with model/firmware, negotiated protocol, build commit, timestamps, and actual capture evidence. Include connection/keepalive, inventory start/report/stop and safe read-only queries; compare capture off/on under representative load (rate, latency, report drops, bounded memory). Record failures and unavailable cases separately. Do not claim pass from a SIM screenshot or loopback alone.
- Done only after evidence confirms truthful data and acceptable overhead; UI polish alone is not closure. No hardware tests or runtime tests were executed during this documentation review.
