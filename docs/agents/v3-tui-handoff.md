# V3 TUI development handoff — 2026-12-10

## Latest Q19 checkpoint (same day; supersedes preceding checkpoints)

On feature/v3-tui HEAD 7b69cd6 (ahead 2, no commit/push), implemented inventory restart, status [--refresh], reports (20 registered operations). New InventoryObservationSnapshot.cs shares typed status/report projections; Rust renders unknown observation as unknown, rather than false. Restart validates ordinary deployment ownership and current intent before stopping, and uses the existing start/report-consumer path; unchanged restart wire reuse and retained Plan guards covered. Reports returns total and at most 100 sampled GET_REPORT rows; no additional async report outlet or double-counting. Existing CLI report columns remain unchanged. Verified 151 CLI tests, five focused tests, 297 Rust tests per feature configuration, three-version loopback, rebuilt debug TUI, extended SDK ConPTY, direct IPC and cancellation ConPTY (process 21760 exit 0). Existing Rust warnings remain; no real-device report acceptance. No frozen SDK changes.

Next: Q19 richer parameter metadata, triggers, attached report/vendor fields, structured diagnostics and editor workflow. Then Q18 configuration/GPIO. Independent reviewer, cancellation/generation, partial-failure evidence and full solution/package/physical acceptance remain pending. Do not replan or commit automatically.

## Continuation checkpoint (same day; supersedes operation count and test counts below)

DC confirmed branch feature/v3-tui, HEAD 7b69cd6, ahead 2; original changes retained, no frozen SDK changes. Added uncommitted Q19 reset, clear --yes, load/save commands (17 operations), moving ManagedSettingsWorkflow unchanged to Core, updating Host registry, Rust result text and loopback tests. New tests/LlrpCli.Tests/InteractiveInventoryIntentTests.cs verifies prepared graph wire reuse, changed-intent redeploy, reset/clear preserving local intent, file round-trip and no config/graph write from local edits. Three focused tests, 149 CLI tests, Host build and all three protocol loopbacks passed. Current Rust regression: 295/295 default and 295/295 no-default features; debug build, SDK ConPTY, direct NDJSON, cancellation ConPTY and diff check passed (process 45036 exit 0). Existing nucleo-matcher warnings remain; queue cancellation still follows prototype discard behavior. No commit/push.

Continue Q19 with restart, status/reports and edit workflow, detailed diagnostics and triggers/attached report data/vendor parameters. Before approval to commit, finish independent review, cancellation/generation/stale-state and partial-failure evidence (including caller-authored Plan guards); previous checkpoint and ADR continue to govern. Explicit clear retains local intent as pending; file paths use existing quoted tokenizer; save uses existing SDK serializer overwrite behavior. No new SDK API.

## 1. Resume here

This is a continuation checkpoint, not a new product proposal. Resume phase one of the formal TUI development in the existing independent worktree.

| Item | Last verified local state |
| --- | --- |
| Windows host | seuic_yanki |
| TUI worktree | F:\Projects\LLRP\LLRPCSharp-v3-tui |
| TUI branch | feature/v3-tui |
| HEAD | 7b69cd6 (refactor(tui): share reader connection lifecycle) |
| Previous commit | e7d4f5b (refactor(tui): establish shared connection and status core) |
| Local tracking ref origin/feature/v3-tui | 33f8aa7; branch ahead 2 |
| Local next/v3 integrated baseline | a76393a (merged at 33f8aa7) |
| Cached origin/next/v3 | 685561a (not freshly fetched) |
| V3 main worktree (do not modify here) | F:\Projects\LLRP\LLRPCSharp-v3 |
| Grok reference source | F:\Projects\LLRP\References\grok-build |
| Rust toolchain | F:\Tools\RustToolchain |
| Frozen SDK baseline | 2b9c624; see docs/status.md |

The working tree contains uncommitted changes from slices 3–5 below. They are intentional and must be preserved. Do not reset, clean, overwrite or assume that a fresh clone contains these changes. Recheck actual branch, status and refs before acting. This handoff did not fetch, commit, push, merge or publish.

## 2. Required reading and non-negotiable boundaries

- [AGENTS.md](../../AGENTS.md), [GLOSSARY.md](../../GLOSSARY.md), [workflow.md](workflow.md), [v3-decision-map.md](v3-decision-map.md).
- [status.md](../status.md), [roadmap.md](../roadmap.md), [ADR 0009](../adr/0009-v3-reader-control-boundaries.md), [ADR 0010](../adr/0010-v3-tui-product-boundary.md).
- [CLI command system and capability matrix](../architecture/cli-command-system.md), [inline TUI spike](../architecture/v3-inline-tui-spike.md), [public API guide](../guides/v3-public-api.md), [CLI user guide](../guides/cli-user-guide.md).

ADR 0010 contains the accepted Grill with Docs Q1–Q27 decisions. Do not restart the design process or treat an old prototype as the final product. Keep the SDK public API, core, protocol, vendor extensions and virtual reader frozen. CLI/Host must use existing SDK contracts. Keep legacy one-shot grammar, JSON and behavior compatible. The SDK and updated CLI are a coordinated V3 release, not separate releases. Discovery is a separate optional concern. Do not automatically commit or push; obtain the maintainer's explicit approval. Follow TDD and independent review.

Architecture: Rust/Ratatui owns inline interactive UI, focus and interaction state; C# LlrpCli.Core owns reusable business parsing and operations; LlrpCli.Host adapts these to private NDJSON v2; legacy C# CLI keeps its own presentation. One reader connection and one report consumer per TUI. Use actual Grok app-level architecture as reference, not merely its visual widgets. No implicit foreign-resource takeover or mutation on reconnect.

## 3. Implemented slices

| Slice | State | Evidence |
| --- | --- | --- |
| 1. Shared connection parser, builder and status projection | committed e7d4f5b | Core library, one-shot/Host shared parsing; additive typed status |
| 2. Reader connection lifecycle | committed 7b69cd6 | shared reader ownership; same-options no-op; idle replacement; fresh reconnect; explicit disconnect |
| 3. Interactive command registry | implemented, uncommitted | InteractiveCommandCatalog; stable operation IDs, canonical paths, aliases, connected/cancellable/argument flags; legacy catalog remains separate |
| 4. Reader capabilities | implemented, uncommitted | ReaderCapabilitiesSnapshot; caps / reader capabilities; typed NDJSON and Rust rendering; existing one-shot JSON shape retained |
| 5. Ordinary inventory intent | implemented, uncommitted | InventoryIntentSession; shared InventoryPatch and legacy validation; typed intent/applied payload and Rust renderer; loopback and ConPTY verification |

Host registry currently exposes 13 operations, including help, connect, disconnect, reconnect, status, capabilities, inventory get/set/validate/prepare/start/stop, exit. The ordinary workflow uses SDK defaults or confirmed settings for the initial local intent. Set validates before replacing local state and may edit next-run parameters while inventory is running. Prepare deploys disabled; start uses the latest intent, attempts confirmed ordinary graph reuse when unchanged, and otherwise explicitly deploys with PreserveForeign. Stop retains ordinary resources/parameters. Pending edits block replacement/reconnect; explicit disconnect/exit discards local intent. No automatic restart on reconnect and no automatic Plan/foreign-resource takeover. Exact wire-level reuse versus redeployment has not been independently asserted.

Current editable fields: antenna IDs, Session, Population, RF Mode index, Tari, report frequency and priority. Rust renders a basic structured textual result, not the final parameter editor or full RF capabilities table.

### Uncommitted source and test files (before this documentation update)

- src/LlrpCli.Core/InteractiveCommandCatalog.cs (new)
- src/LlrpCli.Core/ReaderCapabilitiesSnapshot.cs (new)
- src/LlrpCli.Core/InventoryIntentSession.cs (new)
- src/LlrpCli.Core/InventoryPatch.cs (moved from src/LlrpCli/Commands/InventoryPatch.cs, old path deleted)
- src/LlrpCli.Host/HostProtocol.cs, SdkSession.cs
- src/LlrpCli.Tui/src/protocol.rs
- src/LlrpCli/Commands/CapsCommand.cs, LiveCommand.cs, LiveInventoryHandler.cs, SettingsEditor.cs
- tools/Test-InlineTuiConnection.py, tools/Test-InlineTuiSdkPty.py

No tracked SDK changes were reported by git diff --name-only -- src/LlrpSdk. Inspect the complete diff including untracked files and verify the other frozen projects before committing.

## 4. Verified tests at the checkpoint

Recovered actual remote process outputs, not earlier estimates:

| Test | Result |
| --- | --- |
| Host build | Passed, zero errors/warnings in the focused build |
| C# CLI test project | 146/146 passed, zero failed/skipped |
| SDK loopback connection/intent tests | LLRP 1.0.1, 1.1, 2.0 passed |
| Rust tests (default features) | 295/295 passed |
| Rust tests (no default features) | 295/295 passed |
| Rust debug build | Passed |
| SDK ConPTY | Passed, including caps, intent get/set, pending state, prepare, start/stop/disconnect/exit |
| Direct NDJSON protocol | Passed for simulation and SDK, malformed/repeated IDs, correlation, cancellation/exit |
| Cancellation ConPTY | Passed; cancelled connection leaves Host usable |
| git diff --check | Passed; LF-to-CRLF notices only |

Remote process 1904 completed exit 0 (CLI and three-version loopback). Process 3564 completed exit 0 (Rust, ConPTY, direct IPC, cancellation and diff check). Rust compilation emitted existing lifetime-style warnings; do not describe the entire build as warning-free.

Loopback cases cover active replacement refusal, invalid Session, prepare-while-running refusal, current vs applied Session while running, dirty reconnect refusal, later start applying updated intent, repeated start after stop, explicit disconnect and foreign resource rejection on a new connection. An earlier test initially tried to prepare after a connection switch with retained resources; SDK correctly rejected them. The successful normal path was moved to the original connection and explicit foreign-resource rejection preserved.

Reproduction from repository root (PowerShell):

```powershell
git status -sb
dotnet build src/LlrpCli.Host/LlrpCli.Host.csproj --nologo -v quiet
python tools/Test-InlineTuiConnection.py
dotnet test tests/LlrpCli.Tests/LlrpCli.Tests.csproj --nologo -v quiet
powershell -ExecutionPolicy Bypass -File tools/Test-InlineTui.ps1
$env:PYTHONDONTWRITEBYTECODE='1'
python tools/Test-InlineTuiSdkPty.py
python tools/Test-InlineTuiProtocol.py
python tools/Test-InlineTuiCancellationPty.py
git diff --check
```

Do not confuse these focused checks with the older SDK candidate's 950/950 nonhardware suite. Full current solution, release package/platform builds, physical reader acceptance and independent review have not been performed for slices 3–5. Existing cancellation behavior discards queued commands; accepted Q26 pause/generation policy is not implemented yet.

## 5. Next work, in order

1. Review slices 3–5 against accepted ADR and SDK contracts. Verify no changes outside CLI/TUI/tests/docs, validate the move of InventoryPatch and old CLI output compatibility. Review partial failures, cancellation/connection generation, stale applied state, caller-authored Plan guards, validation diagnostics and prepared-graph reuse. Add focused missing evidence and record independent review. Request commit authorization after review; do not commit automatically.
2. Finish Q19 ordinary inventory business parity: reset, load/save, edit workflow, restart, status/reports and clear. Follow existing SDK/settings file semantics. A clear removes managed resources and SDK intent but preserves the TUI's local parameters; stop retains normal graph. Explicitly separate current intent, applied graph, runtime state and foreign ownership. Extend triggers, attached report data and vendor-specific parameters without adding SDK public APIs. Add structured diagnostics and parameter metadata; final interactive forms are later work.
3. Implement Q18 configuration show/get/set/edit/save/validate/apply and GPIO by extracting reusable C# logic from existing handlers. No global configuration draft: fresh read, patch/validate/diff, explicit confirmation, apply/readback; scoped temporary editing transaction only. Preserve full-projection write semantics; do not claim atomic sparse patch. Detect configuration drift before applying.
4. Migrate Plan (Q20), ROSpec/AccessSpec and explicit resource authority (Q21), tag access (Q22), online/offline protocol debugging (Q23), settings and observation commands per ADR and capability matrix. Reuse existing SDK/codecs. Keep Plan definition separate from ordinary intent; run vs direct ROSpec start vs attach have distinct ownership. Never auto-retry uncertain tag writes, never persist passwords in history, and do not silently delete external resources.
5. Continue formal Grok app-level interaction architecture: command/focus ownership, Esc hierarchy, panes/cards, inline and temporary fullscreen, command queue failure pause and generation invalidation, assisted parameter completion, confirmation cards. Read actual Grok source first. Do not count prototype widgets or textual output as completion of this phase.
6. Finish product workflows, telemetry/monitor (one report consumer; bounded snapshots and view-independent lifecycle), and full acceptance including real devices and coordinated V3 integration. No package release before combined SDK/CLI acceptance and approval.

The next actionable implementation task after the current review is to finish ordinary inventory operations. Use the authoritative ADR and existing implementation for exact command grammar and confirmation rules; this checkpoint is not a replacement specification.
