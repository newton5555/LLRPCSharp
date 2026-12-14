# Q30 terminal layout

Baseline fa93a40, SIM, Windows Terminal 112 × 34. The installed 1.0.106 Dashboard entry opened a full-screen session list. Use the maintainer's overlay target for LLRP. Grok source 2bdd1d6 separates agent framing, message layout, picker state, dashboard body/footer and modal chrome. Reuse the local ports of modal_window, picker, list navigation and composer. Keep real reader state outside the widgets.

Reserve one status row, a two-cell text inset, a bottom 3–7 row composer and contextual footer. Short history begins at the first body row. A command owns one shaded row above and below its text. Long history follows the tail until paged. Reflow from retained blocks with logical row anchors. Tables use measured cells, a two-cell gap and labeled records at narrow widths. Preview 12 records, retain full viewer/search data. Dashboard aims at 64% width with roughly 8% margin above and below, expanding when needed. Diagnostics owns a separate viewport. Only painted controls receive clicks.

## Follow-up: real Diagnostics data

This layout checkpoint covers presentation. The real SDK Host does not yet produce frame observation events; the Q30 SIM capture is not evidence of physical reader capture. See [open Diagnostics integration issue](v3-tui-diagnostics.md) for current source findings and proposed acceptance gates.
