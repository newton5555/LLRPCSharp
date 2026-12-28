# Documentation Index

The V3 [documentation site](https://yankai0227.me/LLRPCSharp/) and the
legacy V2 [SDK documentation site](https://yankai0227.me/LLRPCSharp/v2/) are
deployed automatically from docs-site/ on pushes to master.

The root [README](../README.md) is the short project introduction. This
directory contains only the deeper material needed to use, maintain, or extend
the project.

## Use The Project

Start with the [V3 quick start](../README.md#quick-start) or the [compatibility matrix](guides/compatibility.md). Installation examples use the current V3 release.

- [V3 public API guide](guides/v3-public-api.md) and [declaration index](guides/v3-public-api-reference.md).

- [SDK API Guide](guides/sdk-api-guide.md): managed `LlrpReader`, settings,
  inventory, and tag reports.
- [Reader Console (`llrp`, Rust TUI)](guides/reader-console.md): Windows x64, live inventory, and diagnostics.
- [C# CLI (`LlrpCli`)](guides/csharp-cli.md): separate multi-platform command-line client.
- [Virtual Device SDK and CLI](guides/virtual-device-cli.md): deterministic test endpoints.
- [V2 → V3 migration](guides/migrate-v2-to-v3.md): breaking changes and upgrade checklist.
- [Console SDK Demo](guides/sdk-demo.md): public API scenarios, virtual interop and hardware boundaries.
- [WinForms SDK Demo](../samples/LlrpSdk.Demo.WinForms/README.md): source sample, inventory profiles and safe replacement.
- [Current Status](status.md): released scope and current limits; not a development log.
- [Architecture and capability map](showcase.md) · [中文](showcase.zh.md).
- [LLRP-TUI privacy policy](https://yankai0227.me/LLRPCSharp/privacy.html).

## Develop The Project

- [Architecture Overview](architecture/overview.md): layer boundaries and
  ownership.
- [SDK architecture](architecture/llrpsdk-architecture.md): reader facade, state and version adapters.
- [Source Structure](architecture/source-structure.md): repository and project
  map.
- [Protocol Extension Guide](architecture/protocol-extension-guide.md): adding
  protocol or vendor extensions.
- [Decision Records](adr/README.md): decisions that affect long-term design.
- [Local artifact policy](agents/local-artifact-policy.md): output layout, retention and safe cleanup.
- [Historical LlrpNet/SDK analysis](architecture/llrpnet-llrpsdk-analysis.md): design analysis; check the current API guide for released contracts.
- [Historical Virtual Reader Core and Manager Decision](adr/0006-preset-driven-virtual-reader-manager.md): superseded preset/Manager design retained for architectural history.

## Validate And Reference

- [Testing and release validation](../tests/README.md): .NET, Windows Rust PTY, package-consumer and hardware gates.
- [Reader Interoperability Acceptance](acceptance/reader-interoperability.md):
  real-device and virtual-device release checks.
- [Protocol References](references/README.md): standards and vendor references.
- [Coverage: standard SDK](coverage/llrp101-sdk-coverage.md) · [device server](coverage/llrp101-device-server-coverage.md) · [Impinj](coverage/impinj-extension-coverage.md). These are scoped coverage records, not hardware certification.
- [Protocol Definitions](../definitions/README.md): definition and code
  generation workflow.

## Releases

- [v3.0.1 release and upgrade notes](releases/v3.0.1.md)
- [v3.0.0 release notes](releases/v3.0.0.md) and [stable release checklist](releases/v3.0.0-checklist.md)
- [v3.0.0-preview.1 Release Notes](releases/v3.0.0-preview.1.md)
- [v2.0.6 Release Notes](releases/v2.0.6.md)
- [v2.0.5 Release Notes](releases/v2.0.5.md)
- [v2.0.4 Release Notes](releases/v2.0.4.md)
- [v2.0.3 Release Notes](releases/v2.0.3.md)
- [Complete release history](releases/README.md): all available historical release notes.

Current maintenance priorities: [roadmap](roadmap.md). For dated evidence see the [development archive](archive/v3-development/status-history.md), [runtime evidence](archive/v3-development/v3-runtime-evidence.md), [TUI handoff](archive/v3-development/v3-tui-handoff.md), [TUI prototype](architecture/v3-inline-tui-spike.md), [CLI design history](architecture/cli-command-system.md) and [pre-release roadmap](archive/v3-development/roadmap-v3-development.md). These records do not override current guides or create release blockers.
