# Q30 Windows Terminal evidence — 2026-12-12

The local branch was fast-forwarded to fa93a40 before capture. The tested Rust implementation is 18b0dc483805dcd167b894aa904855a61ad90326 on feature/v3-tui. SDK and Host business sources are unchanged. [Layout contract](../../agents/v3-tui-q30.md) · [Product boundary](../../adr/0010-v3-tui-product-boundary.md)

## How to read the frames

These PNGs are Windows Terminal client-area captures, including the tab strip. The main grid is 112 × 34, 1041 × 703 px with the same Windows Terminal profile, font, DPI and window size. Terminal output was captured from the foreground client rectangle. The black offscreen capture and incomplete frames were excluded. No simulated rendering or chat artwork was used.

The initial shell exported TERM=dumb and NO_COLOR=1. The first option selects native fallback. The fullscreen baseline used TERM=xterm-256color. The baseline-* series records the initial monochrome run before edits. The original-* series reuses the saved baseline binary with the same GrokNight truecolor settings as dark-*. Light frames explicitly select GrokDay and ASCII. The reference is the separately installed Grok Build 1.0.106, using its own palette. Source comparison used F:\Projects\LLRP\References\grok-build, revision 2bdd1d6. The agent frame, message layout, modal_window, picker, dashboard list/footer, table and composer code informed the comparison. The installed binary is a separate observation.

| Scenario | Before or reference | Observed result and remaining difference |
|---|---|---|
| Startup | [Original](original-welcome.png) · [Grok](grok-welcome.png) · [initial monochrome](baseline-welcome.png) | [Welcome](dark-welcome.png) adapts the radio rings and central tag from Assets/llrpcsharp-icon.svg and PNG. The requested minimal brand omits Grok's menu and session actions. |
| Short command | [Original](original-status.png) · [initial monochrome](baseline-status.png) · [Grok shell](grok-shell.png) | [Status](dark-status.png) starts below status, padded across the content width. The result shares the two-cell inset. Space remains above the dock. The timestamp is UTC at command recording. A real model conversation was not submitted to Grok. |
| Commands and help | [Grok Commands](grok-commands.png) · [Grok completion](grok-completion.png) | [Commands](dark-commands.png) · [F1](dark-keys.png) · [Completion](dark-completion.png). Domain groups, descriptions, count and shortcuts differ. Candidate acceptance and explicit dispatch remain separate. |
| Dashboard | [Original](original-dashboard.png) · [initial monochrome](baseline-dashboard.png) · [Grok context modal](grok-context.png) | [Overview](dark-dashboard.png) · [Tags](dark-tags.png). At this size the centered frame is 70 × 30 cells inside the 110 × 34 content area. The transcript and prompt remain visible. Mouse entry and border close were exercised. Live tags use one selectable row per sampled EPC. |
| Diagnostics | [Grok shell](grok-shell.png) | [From Dashboard](dark-diagnostics.png) · [Frames on](dark-stream.png). Independent in-terminal view with retained event navigation, substring filter and top-line copy. Frames continue while the view is open. No severity or device clock is inferred. |
| Loopback SDK | [Connected](sdk-connect.png) · [Caps](sdk-caps.png) | [Full block](sdk-viewer.png) · [Configuration](sdk-config.png) · [GPIO](sdk-gpio.png). Typed previews are limited to 12 records per table and 18 visual lines per table-containing block plus overflow guidance. Tab then Enter opens the selected retained block. Use arrows to pan, r to reflow and s to sort eligible collections. |
| Review and resize | [GPIO preview](sdk-confirmation.png) · [Paged history](sdk-history.png) | [Narrow](sdk-narrow.png) at 561 × 532 px · [Restored](sdk-resized.png). Esc cancelled the preview. No mutation was approved for screenshots. Narrow hints shorten, and long fields may wrap mid-word. |
| Light and fallback | [ASCII welcome](light-ascii-welcome.png) · [ASCII status](light-ascii-status.png) | [Light Dashboard](light-ascii-dashboard.png). The same grid uses ASCII chrome. ConPTY separately checks no-alt and disabled mouse. |

## Scope and differences

- The executable's Dashboard link opened a full-screen session list containing unrelated private titles. That capture is excluded. Its local /context view supplies a real same-size tabbed modal comparison. LLRP follows the maintainer's two-tab modal direction. Grok's project paths, session management, token counters and model selector have no LLRP counterpart.
- The SIM transcript and loopback reader have different data from Grok. The command band is compared with the supplied conversation description and source. Grok did not receive a model prompt. These frames do not establish pixel parity or a visual freeze.
- The system clipboard was not overwritten. Automated copy tests use the internal provider and the disabled-system path. Manual strong-phrase enforcement is covered by Rust tests. Device testing used only SIM and disposable loopback readers. No Impinj or Zebra hardware acceptance is claimed.
- Retention remains 2,000 text lines, 1 MiB text, 16 KiB per line, 128 semantic snapshots and 512 KiB semantic data. A full viewer cannot recover evicted values or information never reported by a reader. Tags are a retained sample. Live clipping blocks drafts until the selected identifier is fully painted. Diagnostic copy operates on the first visible retained source line, with no packet decoder or independent process.
- The initial palette test failed when a late catalog replaced a fuzzy match. Exact command identity now wins on refresh. Early ConPTY runs exposed an obsolete welcome assertion, historical review matches and passive frame events closing observation. The final tests inspect current review pages and verify the observer remains present across subsequent frames. The package check requires a self-contained build. An initial framework-dependent run correctly failed that requirement.
## Verification

[Recorded output and SDK checkpoints](verification.txt). Commands ran locally in PowerShell with the repository toolchain and TERM=xterm-256color for modern ConPTY.

| Command or group | Result |
|---|---|
| dotnet build src/LlrpCli.Host and dotnet build src/LlrpVirtualDevice.Cli | Passed. Final Host build had zero errors and zero warnings. |
| tools/Test-InlineTui.ps1 | 399 passed in each Rust configuration, zero failures or ignored tests. Default debug build passed. |
| cargo build --no-default-features | Passed with a separate target directory for the final build. Rust reports unused code and vendored lifetime warnings. |
| python tools/Test-InlineTui*Pty.py, each script individually | All 12 non-package scripts exited 0. Includes a stalled loopback cancellation, no queued dispatch, visible contiguous review, blocked approval after shrink, restore, cancellation, reflow, typed diff and tree, sample identity, copy fallback, Unicode and ASCII. |
| python tools/Test-InlineTuiProtocol.py and python tools/Test-InlineTuiConnection.py | 7 IPC checks and 9 loopback checks across 1.0.1, 1.1 and 2.0. |
| tools/Publish-InlineTui.ps1 -Offline -RuntimeFrameworkVersion 10.0.12 -OutputDirectory &lt;fresh-dir&gt; then python tools/Test-InlineTuiPackagePty.py &lt;fresh-dir&gt; | Passed. Relocation, no dotnet on PATH, missing Host, normal shutdown and abrupt terminal close. 13 PTY scripts total including packaging. |

The local, untracked package is artifacts/llrp-tui/q30-18b0dc4 (90,796,159 bytes). SHA256 of llrp.exe is 3A402B7A53AC8A763A72F6F04D2C48CF603CDC0E75FD116FDEE5BED3FF4165CD. This is a local candidate only.

The dark series was recaptured on 18b0dc4. The SDK and ASCII/light series were captured on 3e12059 before the final metadata tint, event receipt clock, F1 description and footer wording adjustment. The initial development run also hit a Host DLL lock held by the baseline windows. Closing those test sessions allowed the rebuild to pass. No build or test failure remains open.
