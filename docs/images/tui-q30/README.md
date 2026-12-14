# Q30 Windows Terminal captures — 2026-12-12

See the [current UI verification](acceptance.md) and the [subsequent UI audit and real-reader checks](result-audit.md).

Captures of the earlier Q30 build replacing the earlier Q30 evidence set. The earlier
Grok reference frames and pre/post comparison series were removed on 2026-12-12 at the
maintainer's request; historical test output stays in [verification.txt](verification.txt).

## How the frames were captured

- Build: local `feature/v3-tui` HEAD `238ed41` (TUI code `bc1975b`), debug frontend plus
  Host, launched in simulation mode with no device access.
- Terminal: Windows Terminal, 112 x 34 grid (1041 x 703 px client area including the tab
  strip), default dark profile, default GrokNight theme, no environment overrides.
- Method: automated Windows Terminal client-area capture while the UI was driven through
  the command palette and composer; no simulated rendering or chat artwork was used.

## Frames

| File | What it shows |
|---|---|
| [welcome.png](welcome.png) | Brand-only startup: radio wavefront mark and version, `[Dashboard]` entry, idle dock. |
| [status.png](status.png) | `status` command band with full-width shading, UTC receipt time, typed Property/Value result. |
| [commands.png](commands.png) | Command palette modal: grouped commands, right-aligned command names, count, `[x]` on the border. |
| [help.png](help.png) | Keyboard Shortcuts modal: registry groups with folding, right-aligned keys, search line. |
| [completion.png](completion.png) | Composer completion dropdown over SIM inventory commands while results stay in history. |
| [dashboard-overview.png](dashboard-overview.png) | Dashboard modal over the live console: Overview tab with real SIM session values, visible background transcript and composer. |
| [dashboard-tags.png](dashboard-tags.png) | Dashboard Tags tab: retained live sample with EPC/Ant/Reads/RSSI table, rate trend, filter and footer hints. |
| [diagnostics.png](diagnostics.png) | Independent Diagnostics view: session fields plus the bounded event stream with source and local receipt times. |

## Scope and differences

- These frames document the current LLRP behavior; they do not establish pixel parity
  with Grok CLI or a visual freeze. Grok's palettes, model selector, session tools and
  token counters have no LLRP counterpart.
- Times shown are local receipt times in UTC, never reader clocks. Diagnostics events
  include only what the Host reported.
- SIM data is synthetic and bounded; the tag table is a retained sample, not a full
  inventory. No Impinj or Zebra hardware acceptance is claimed.
- Retention remains 2,000 text lines, 1 MiB text, 16 KiB per line, 128 semantic
  snapshots and 512 KiB semantic data; the full viewer cannot recover evicted values.

**Evidence limitation (2026-12-12 source review):** `diagnostics.png` demonstrates SIM event browsing and layout only. It does not establish real SDK Host TX/RX capture or physical reader acceptance. See [open Diagnostics integration issue](../../agents/v3-tui-diagnostics.md).
