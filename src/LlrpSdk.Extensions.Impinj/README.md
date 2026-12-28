# LlrpSdk.Extensions.Impinj

`LlrpSdk.Extensions.Impinj` adds managed Impinj support to `LlrpSdk` for
readers such as Speedway R420 and Revolution R700. `UseImpinj()` registers a
protocol module and a candidate reader extension; after connection the SDK
activates it only when the standard identity and negotiated protocol match.
The active extension provides typed managed settings contributors and Impinj
fields projected into `TagReport.Extensions`.

The generated wire-level messages, parameters, and codecs are kept in the
independent `LlrpNet.Protocol.Impinj` project. This package contains the
application-facing mapping and extension lifecycle.

Install with `dotnet add package LlrpSdk.Extensions.Impinj --version 3.0.1` once published, alongside the same version of `LlrpSdk` and any other LLRPCSharp packages on .NET 10. The R420 has recorded, scoped V3 hardware evidence; other model names are not certification claims. See the [3.0.1 release and upgrade notes](https://github.com/newton5555/LLRPCSharp/blob/v3.0.1/docs/releases/v3.0.1.md) and [compatibility guide](https://github.com/newton5555/LLRPCSharp/blob/v3.0.1/docs/guides/compatibility.md).

## Quick Start

This example only compiles a vendor plan locally; it does not deploy inventory or write reader configuration. Use a dedicated test reader and replace the documentation address. For report consumption, use `report.GetSerializedTidHex()`.

```csharp
using LlrpSdk;
using LlrpSdk.Extensions.Impinj;

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
await using var reader = LlrpReader.CreateBuilder("192.0.2.10")
    .WithPort(5084).UseImpinj().Build();
await reader.ConnectAsync(timeout.Token);
if (reader.Extensions.Get<ImpinjReaderExtension>() is null)
{
    throw new NotSupportedException("Impinj extension is not active.");
}

var defaults = await reader.GetDefaultSettingsAsync(timeout.Token);
var settings = defaults.Settings.Inventory
    ?? throw new InvalidOperationException("No inventory defaults available.");
settings = settings.Edit(b => b.Impinj(i => i.IncludeSerializedTid().IncludePeakRssi()));
(await reader.ValidateInventoryAsync(settings, timeout.Token)).ThrowIfInvalid();
var plan = await reader.CompileInventoryPlanAsync(settings, timeout.Token);
Console.WriteLine(plan.ProtocolVersion);
```

`GetDefaultSettingsAsync()` uses the connected reader's identity and capability
tables. The core baseline selects the first advertised RF mode and receive
sensitivity, the highest transmit-power value and its index, and the first usable RF channel;
the Impinj contributor then adds typed model/firmware settings. The verified
R420 profile enables only the optional report fields covered by the capability
catalog. Unknown Impinj models retain the standard capability-derived values
and an explicit, conservative vendor extension object rather than invented
vendor defaults. For a disconnected, portable baseline use
`ReaderSettingsDefaults.CreateGeneric()` instead.

When `.UseImpinj()` is used with a standard non-Impinj reader, connection still
succeeds and all standard SDK APIs remain available, but no Impinj enable,
configuration query, or report projection runs. The typed `.Impinj(...)` builder
is local model construction only; check the active extension before applying
those settings. Recognized settings of registered but inactive extensions are rejected before device mutation.

Common report options can be expressed with the typed inventory builder:

```csharp
InventorySettings inventory = InventorySettings.Create(settings => settings
    .Antennas(1, 2)
    .Impinj(impinj => impinj
        .IncludeSerializedTid()
        .IncludeRfPhaseAngle()
        .IncludePeakRssi()));
```

Use only options verified for the target reader model and firmware. For an
active Impinj extension, unknown or unverified vendor features are rejected by
the configurator unless the explicit `AllowUnverified...` options are used.

## Package Boundaries

- `LlrpSdk.Extensions.Impinj`: managed extension activation, Settings and
  Inventory contributors, and TagReport projections.
- `LlrpNet.Protocol.Impinj`: generated Impinj wire assets and codec registry
  module for low-level protocol users.

## License And Definition Notice

- This SDK extension is distributed under the MIT License.
- Generated Impinj protocol assets are derived from Impinj LTK Definition Files.
  Copyright © Impinj, Inc. All rights reserved. The local definition source is
  not redistributed by this package.
