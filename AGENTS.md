# Agent Guide

First stop for coding agents working in this repository. Keep this file short and operational: for user-facing docs start at `README.md`; for current project truth start at `docs/status.md`.

## Project Facts

- **Product**: modern .NET 10 LLRP RFID SDK (`LlrpSdk`), protocol stack (`LlrpNet`), CLIs (`llrp` Rust TUI / `LlrpCli`), and deterministic virtual reader (`LlrpDevice.*`).
- **Main solution**: `LLRPCSharp.slnx` (`master` is the V3.0.0 maintenance line).
- **Source of truth**: `docs/status.md` (current capabilities & limits), `docs/roadmap.md` (maintenance priorities), `docs/architecture/overview.md` (layer boundaries), `definitions/README.md` (protocol codegen).

## Reading Order & V3 Maintenance Rules

Read in this order before acting: `AGENTS.md` → `GLOSSARY.md` → `docs/status.md` → the relevant guide under `docs/guides/` → `tests/README.md`.

- **Frozen V3 public API**: The released V3 contract baseline is [v3-public-api.md](docs/guides/v3-public-api.md) and [v3-public-api-reference.md](docs/guides/v3-public-api-reference.md). Prefer focused, evidence-backed fixes over architectural redesign; do not expand or break public contracts without explicit maintainer review. CLI, demos, and hardware acceptance must consume the public SDK without internal workarounds.
- **Workflow & decisions**: Follow `docs/agents/workflow.md` and accepted ADRs (`docs/adr/README.md`). Use lightweight Grill with Docs for ambiguous design, TDD, and independent review—do not introduce a parallel permanent spec hierarchy.
- **V2 preservation**: V2 is a historical release line; do not alter V2 tags or `docs-site/v2/`. Keep V3 guides current.

## Build & Test

Run from the repository root in PowerShell (see [`tests/README.md`](tests/README.md) for full details):

```powershell
# Automated build & unit/virtual tests
dotnet build LLRPCSharp.slnx --no-restore
dotnet test LLRPCSharp.slnx --no-build

# Physical hardware acceptance (requires a configured reachable reader)
dotnet test tests/LlrpSdk.Hardware.Tests/LlrpSdk.Hardware.Tests.csproj
```

Track build/test counts only in `docs/status.md`—never hard-code dated test counts here.

## Do Not Hand-Edit Generated Code

Generated protocol assets are committed, but their source of truth is `definitions/` plus the importer/generator. Never manually edit:

- `src/LlrpNet/LlrpNet.Protocol/**/*.g.cs`
- `src/LlrpNet/LlrpNet.Protocol.Impinj/**/*.g.cs`
- `src/LlrpNet/LlrpNet.Protocol.Zebra/**/*.g.cs`

Tests must never write to or normalize committed `.g.cs` files; use temp directories, in-memory sources, or separate fixtures. Modify `definitions/` or generator code, then regenerate via `tools/Generate-ProtocolCode.ps1` and verify.

## Multi-Version Protocol Code Convention

The protocol tree ships separate generated type sets per LLRP version (`V1_0_1`, `V1_1`, `V2_0` under `LlrpNet.Protocol.Messages|Parameters|Enumerations.*`). Protocol version must always be explicit in SDK/CLI/tool code—never introduce a default-version path.

- **No bare versioned `using` directives** in multi-version files (e.g., no `using LlrpNet.Protocol.Parameters.V1_0_1;`).
- **Use version-prefixed namespace aliases** and qualify every reference:
  ```csharp
  using V101Messages = LlrpNet.Protocol.Messages.V1_0_1;
  using V101Parameters = LlrpNet.Protocol.Parameters.V1_0_1;
  using V101Enumerations = LlrpNet.Protocol.Enumerations.V1_0_1;
  using V11Messages = LlrpNet.Protocol.Messages.V1_1;
  using V11Parameters = LlrpNet.Protocol.Parameters.V1_1;
  using V11Enumerations = LlrpNet.Protocol.Enumerations.V1_1;
  using V20Messages = LlrpNet.Protocol.Messages.V2_0;
  using V20Parameters = LlrpNet.Protocol.Parameters.V2_0;
  using V20Enumerations = LlrpNet.Protocol.Enumerations.V2_0;
  ```
- **No legacy camel-case type aliases** (`using RoSpec = ...V1_0_1.ROSpec;`).
- Single-version files may use bare references only when unambiguously version-bound by filename (e.g., `Llrp101InventoryCompiler.cs`). Follow the same `V<N>*` alias rule for any future protocol version.

## Key Entry Points

- **SDK facade & options**: `src/LlrpSdk/Reader/LlrpReader.cs`, `LlrpReaderBuilder.cs`, `LlrpReaderOptions.cs`
- **Protocol adapters**: `src/LlrpSdk/Protocol/Llrp101ProtocolAdapter.cs`, `Llrp11ProtocolAdapter.cs`, `Llrp20ProtocolAdapter.cs`
- **Transport & session core**: `src/LlrpNet/LlrpNet.Core/Session/`, `src/LlrpNet/LlrpNet.Core/Transport/`
- **CLIs**: `src/LlrpCli/`, `src/LlrpCli.Core/`, `src/LlrpCli.Host/` (NDJSON IPC), `src/LlrpCli.Tui/` (Rust console)
- **Virtual device**: `src/LlrpDevice.Abstractions/`, `src/LlrpDevice.Server/`, `src/LlrpDevice.Virtual/`, `src/LlrpDevice.Virtual.Hosting/`, `src/LlrpDevice.Virtual.Impinj/`, `src/LlrpVirtualDevice.Cli/`
- **Hardware smoke tool**: `tools/LlrpSdk.LiveSmoke/`

## Current V3 Boundaries

- **Protocol & hardware scope**: LLRP 1.0.1, 1.1, and 2.0 all have released SDK and virtual-device paths. Physical V3.0.0 evidence covers only recorded 1.0.1 readers/operations (Impinj R420, Zebra FX9600 in `docs/acceptance/reader-interoperability.md`); 1.1 and 2.0 are virtual-only acceptance.
- **Configuration & state**: `InventorySettings` represents inventory intent, not a device snapshot. Independent configuration uses `QueryConfigurationAsync`, `ApplyConfigurationAsync`, and `SetGpoAsync`; standard C1G2 Tag Access and extension contributors are implemented; dynamic YAML runtime loading remains planned.
- **Reconnect**: Automatic reconnect is off by default, opt-in, and bounded. It recovers only the connection—never silently restoring inventory, reclaiming resources, or replaying commands.
- **CLI platforms**: Rust Reader Console (`llrp`) 3.0.0 ships **Windows x64 only**. Separate `LlrpCli` C# archives ship for Windows/Linux/macOS; never infer Rust TUI qualification from C# CLI builds.

## Documentation & Artifact Rules

- Keep `docs/status.md` factual and concise (aim for ≤ 150 lines); move dated logs and superseded plans to `docs/archive/v3-development/`.
- Keep `docs/roadmap.md` focused on future priorities, `README.md` user-facing and brief, and clearly mark planned APIs in design docs.
- **Bilingual convention**: Paired docs (`README*.md`, `docs/architecture/overview*.md`, `docs/showcase*.md`, `docs/architecture/protocol-extension-guide*.md`) keep **English as authoritative** and Chinese as a synchronized translation—always update both together.
- **Local artifacts**: Follow [local-artifact-policy.md](docs/agents/local-artifact-policy.md). Keep custom outputs in root `artifacts/`, protect private inputs/hardware evidence, and obtain explicit approval before deleting local files.
- **Hardware acceptance evidence**: Record verified physical-device runs in `docs/acceptance/reader-interoperability.md`. `tools/LlrpSdk.LiveSmoke` is a smoke check, not formal acceptance; because `LlrpSdk.Hardware.Tests` may return early when a device is unreachable, confirm target tests actually executed.

## Git & Release Workflow

- **Do Not Automatically Commit**: Never run `git commit` unless explicitly requested by the user; always ask permission first.
- **Release steps** (e.g., `3.0.1`):
  1. Create release branch: `git checkout -b release/<version>`.
  2. Add `docs/releases/v<version>.md` and update `<Version>` in `Directory.Build.props`.
  3. Run mandatory local hardware smoke/acceptance: `dotnet run --project tools/LlrpSdk.LiveSmoke -- <real-reader-ip> --inventory`.
  4. Commit locally (`release: prepare <version>`) and create annotated tag `git tag -a v<version> -m "release v<version>"`.
  5. **Confirm 1**: Ask explicit permission before `git push origin release/<version> --tags`.
  6. Verify GitHub Actions build/test/publish succeeds.
  7. **Confirm 2**: Ask explicit permission before merging `release/<version>` into `master`.
  8. **Confirm 3**: Ask explicit permission before deleting local and remote `release/<version>` branches.
