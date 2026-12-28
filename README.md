# LLRPCSharp

[中文](README.zh.md)

![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet)
![LLRP](https://img.shields.io/badge/LLRP-1.0.1%20%7C%201.1%20%7C%202.0-2563eb?style=flat-square)
![License](https://img.shields.io/badge/license-MIT-16a34a?style=flat-square)

[V3 Docs Site](https://yankai0227.me/LLRPCSharp/) · [Documentation Index](docs/README.md) · [v3.0.1 Release Notes](docs/releases/v3.0.1.md) · [V2 Archive](https://yankai0227.me/LLRPCSharp/v2/)

**Modern .NET 10 RFID / LLRP SDK, protocol stack, interactive CLIs, and deterministic virtual reader.**

LLRPCSharp replaces legacy LLRP libraries with an async, strongly typed .NET 10 toolkit. Control physical readers through the version-neutral **LlrpSdk**, drop down to raw LLRP frames via **LlrpNet**, operate devices from the terminal, or test deterministically in CI against a built-in TCP virtual reader.

> This source and its installation examples target **V3.0.1**, a maintenance patch for V3. Use these assets once the [3.0.1 release](https://github.com/newton5555/LLRPCSharp/releases/tag/v3.0.1) is available; until then, [V3.0.0](docs/releases/v3.0.0.md) remains the published baseline. Upgrading from 3.0.0? See the [patch upgrade notes](https://github.com/newton5555/LLRPCSharp/blob/v3.0.1/docs/releases/v3.0.1.md#upgrade-from-300). V2 to V3 is a breaking migration; see [Migrating from V2 to V3](docs/guides/migrate-v2-to-v3.md).

## Highlights

- **Version-neutral managed SDK (`LlrpSdk`)**: One `LlrpReader` API across LLRP 1.0.1, 1.1, and 2.0 with `IAsyncEnumerable<TagReport>` streaming, device capability discovery, and standard C1G2 Tag Access (`Read`, `Write`, `Lock`, `Kill`, `BlockErase`).
- **Safe by default, expert when needed**: Managed operations preserve external reader resources (`PreserveForeign`) and never claim ownership by ID alone. Need low-level control? Use `reader.RoSpecs`, `reader.AccessSpecs`, or raw `reader.Protocol` frames on the same connection.
- **On-demand vendor extensions**: Opt into typed Impinj or Zebra features with `.UseImpinj()` / `.UseZebra()`. Extensions activate only when reader identity and negotiated protocol match—keeping core `LlrpSdk` vendor-free.
- **Terminal tools & offline virtual reader**: Includes a Windows x64 Rust Reader Console (`llrp`), a cross-platform C# CLI (`LlrpCli`), and a deterministic TCP virtual reader (`LlrpDevice.Virtual.Hosting`) for local development and CI.

## Quick Start

**Requirements:** .NET 10 SDK and a TCP-reachable LLRP reader (default port `5084`), or a local virtual reader.

```powershell
dotnet add package LlrpSdk --version 3.0.1
```

```csharp
using LlrpSdk;

await using LlrpReader reader = LlrpReader
    .CreateBuilder("192.168.1.100")
    .Build();

await reader.ConnectAsync();

InventorySettings settings = new InventorySettingsBuilder()
    .Antennas(1)
    .StartExplicitly()
    .StopAfter(5_000)
    .ReportEveryTag()
    .Build();

await using InventorySession inventory =
    await reader.StartInventoryAsync(settings);

await foreach (TagReport report in inventory.ReadReportsAsync())
{
    Console.WriteLine(
        $"EPC={report.EpcHex} Antenna={report.AntennaId} RSSI={report.PeakRssi}");
    break;
}

await reader.StopInventoryAsync();
await reader.ClearInventorySettingsAsync();
```

### Enable a Vendor Extension (Optional)

Install the matching extension at the same exact version as `LlrpSdk`:

```powershell
dotnet add package LlrpSdk.Extensions.Impinj --version 3.0.1
```

```csharp
using LlrpSdk;
using LlrpSdk.Extensions.Impinj;

await using LlrpReader reader = LlrpReader
    .CreateBuilder("192.168.1.100")
    .UseImpinj()
    .Build();
```

For device configuration, two-stage deploy/start, C1G2 tag memory access, and expert protocol APIs, see the [SDK API Guide](docs/guides/sdk-api-guide.md) and [V3 Public API Contract](docs/guides/v3-public-api.md).

## Packages & Tools

| Component | Distribution | Use Case |
|---|---|---|
| **`LlrpSdk`** | NuGet (`3.0.1`) | Managed reader API for .NET 10 applications |
| **`LlrpSdk.Extensions.Impinj`** / **`Zebra`** | NuGet (`3.0.1`) | Optional typed vendor settings, inventory options, and report fields |
| **`LlrpNet.Core`** + **`LlrpNet.Protocol`** | Source / SDK dependency | Async TCP transport, framing, generated protocol types & codecs (LTK.NET replacement) |
| **`LlrpDevice.Virtual.Hosting`** | NuGet (`3.0.1`) | Host a deterministic TCP virtual reader inside automated tests |
| **[Reader Console (`llrp`)](docs/guides/reader-console.md)** | Release ZIP (**Windows x64**) | Interactive Rust TUI with bundled .NET Host, live tags & wire diagnostics |
| **[C# CLI (`LlrpCli`)](docs/guides/csharp-cli.md)** | Release ZIP (Win / Linux / macOS) | Cross-platform scripted reader operations & offline protocol frame tools |
| **[Virtual Device CLI](docs/guides/virtual-device-cli.md)** | Source (`LlrpVirtualDevice.Cli`) | Run a standalone virtual LLRP reader process locally |
| **[WinForms Demo](samples/LlrpSdk.Demo.WinForms/README.md)** | Source (`samples/`) | Desktop GUI example for reader settings and bounded inventory |

Spin up a local virtual reader in live mode:

```powershell
dotnet run --project src/LlrpVirtualDevice.Cli/LlrpVirtualDevice.Cli.csproj -- live --config src/LlrpDevice.Virtual/config/virtual-device.example.json
```

## Protocol & Hardware Support

LLRPCSharp strictly distinguishes **implemented software paths**, **virtual-device tests**, and **physical hardware acceptance**. The physical-reader results in the table below are historical results from 3.0.0. The earlier 3.0.1 candidate has bounded read-only hardware evidence; R420 sustained-load qualification did not pass (cause undetermined), and no additional physical tag write or lock verification was performed. See [3.0.1 qualification](docs/releases/v3.0.1.md#qualification-scope).

| Scope | Software support and 3.0.0 hardware baseline |
|---|---|
| **LLRP 1.0.1** | Mainline client & virtual path; physically accepted on **Impinj R420 (`6.4.1.240`)** and **Zebra FX9600 (`3.32.37.0`)**. |
| **LLRP 1.1 / 2.0** | Full generated protocol, SDK adapters, negotiation, CLI & virtual server; **virtual interoperability only** (neither 3.0.0 nor 3.0.1 claims physical certification). |
| **Impinj** | Mainline extension (`UseImpinj()`). R420 verified for capabilities/settings, inventory, extended reports, and non-destructive Tag Access. |
| **Zebra** | Wire package & SDK extension (`UseZebra()`). FX9600 verified for selected config/phase/attached TID and User word0 write/restore; remaining custom parameters need byte-level validation. |
| **Seuic** | Standard-protocol device profile/defaults in source (`LlrpSdk.Extensions.Seuic`); no separate NuGet or V3 physical certification. |
| **Virtual Device** | Deterministic LLRP 1.0.1/1.1/2.0 protocol & resource endpoint (standard + Impinj profiles); does not simulate RF physics. |

Full platform, firmware, and edge-case details: [Compatibility Matrix](docs/guides/compatibility.md) · [Hardware Interoperability Record](docs/acceptance/reader-interoperability.md).

## Architecture

![LLRPCSharp Architecture](docs/images/architecture.svg)

Client and device stacks share `LlrpNet` while isolating client and server responsibilities:

- **Protocol & Transport (`LlrpNet.*`)**: Async TCP framing, sessions, and generated versioned types/codecs driven by `definitions/` (do not hand-edit `*.g.cs`).
- **Client SDK (`LlrpSdk`, `LlrpSdk.Extensions.*`)**: Managed lifecycle, state/authority separation, version adapters, and vendor contributors.
- **CLIs (`LlrpCli.*`)**: Shared command catalog (`LlrpCli.Core`), cross-platform C# CLI (`LlrpCli`), and Windows Rust TUI (`LlrpCli.Tui` + private `LlrpCli.Host`).
- **Virtual Device (`LlrpDevice.*`, `LlrpVirtualDevice.Cli`)**: Version-neutral `ILlrpDevice` server, deterministic virtual engine, and public hosting facade.

See [Architecture Overview](docs/architecture/overview.md) and [Source Structure](docs/architecture/source-structure.md) for the complete module map.

## Build & Test

```powershell
dotnet restore LLRPCSharp.slnx
dotnet build LLRPCSharp.slnx --no-restore
dotnet test LLRPCSharp.slnx --no-build
```

Physical hardware tests run separately against a dedicated reader (tests may return early if no reader is reachable—see [`tests/README.md`](tests/README.md)):

```powershell
dotnet test tests/LlrpSdk.Hardware.Tests/LlrpSdk.Hardware.Tests.csproj
```

## Documentation & License

- **Online Portal**: [V3 Documentation Site](https://yankai0227.me/LLRPCSharp/) · [V2 Archive](https://yankai0227.me/LLRPCSharp/v2/) · [Privacy Policy](https://yankai0227.me/LLRPCSharp/privacy.html)
- **Developer Guides**: [Documentation Index](docs/README.md) · [SDK API Guide](docs/guides/sdk-api-guide.md) · [V3 Public API](docs/guides/v3-public-api.md) · [Declaration Index](docs/guides/v3-public-api-reference.md) · [V2 → V3 Migration](docs/guides/migrate-v2-to-v3.md)
- **Project Status**: [Current Status](docs/status.md) · [Roadmap](docs/roadmap.md) · [Protocol Extension Guide](docs/architecture/protocol-extension-guide.md) · [Testing Guide](tests/README.md)

Licensed under the [MIT License](LICENSE).
