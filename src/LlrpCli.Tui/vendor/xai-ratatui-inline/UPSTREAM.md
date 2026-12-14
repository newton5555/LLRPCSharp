# Experimental vendored xAI inline renderer

Source: https://github.com/xai-org/grok-build/tree/2bdd1d6a6369de0e8c68132ea4539e9abd9e14a8/crates/codegen/xai-ratatui-inline

Upstream revision: 2bdd1d6a6369de0e8c68132ea4539e9abd9e14a8.
Apache-2.0; the original Ratatui attribution, LICENSE, NOTICE and upstream
THIRD-PARTY-NOTICES are retained. The repository root MIT license remains
unchanged and does not supersede these third-party terms.

Local changes:
- Replace workspace dependency declarations with a standalone manifest.
- Pin the Ratatui/Crossterm versions used by the baseline TUI.
- Replace unsafe private Frame layout transmutation with an explicit OurFrame API.
- Replace the segment pointer addition with safe wrapping_add; forbid unsafe code.
- Retain upstream unit tests in src; the external differential test, examples and
  benchmarks are not imported in this initial extraction.
- Do not use resize_purge_rerender in LLRP: it clears terminal scrollback.

Experimental source candidate only; verify compilation and upstream tests before
integrating into the executable. No Grok Agent or model runtime is included.