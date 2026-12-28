# LlrpSdk

`LlrpSdk` is the managed .NET API for connecting to one RFID reader and
running the normal reader workflow. It hides versioned LLRP messages and
resource lifecycles behind `LlrpReader`, `ReaderSettings`, and
`InventorySession`.

Install this version of the .NET 10 SDK with `dotnet add package LlrpSdk --version 3.0.1` once the package is published. Keep all LLRPCSharp packages used by the application at the same version. See the [V3 documentation](https://yankai0227.me/LLRPCSharp/), [3.0.1 release and upgrade notes](https://github.com/newton5555/LLRPCSharp/blob/v3.0.1/docs/releases/v3.0.1.md) and [compatibility](https://github.com/newton5555/LLRPCSharp/blob/v3.0.1/docs/guides/compatibility.md).

## What It Provides

- LLRP 1.0.1, 1.1 and 2.0 connection and version negotiation;
- managed Reader Settings defaults, validation, query, apply, and clear;
- managed inventory start, monitoring, stop, and report streams;
- translated `TagReport` values;
- standard C1G2 tag memory read, write, lock, kill, and block erase operations;
- protocol modules and vendor extensions without an `ImpinjReader` inheritance tree.

## Quick Start

```csharp
using LlrpSdk;

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
await using var reader = LlrpReader.CreateBuilder("192.0.2.10")
    .WithPort(5084).Build();
await reader.ConnectAsync(timeout.Token);

var defaults = await reader.GetDefaultSettingsAsync(timeout.Token);
var settings = defaults.Settings.Inventory
    ?? throw new InvalidOperationException("No inventory defaults available.");
settings = settings.Edit(b => b.StartExplicitly().StopManually().ReportEveryTag());
(await reader.ValidateInventoryAsync(settings, timeout.Token)).ThrowIfInvalid();

try
{
    var session = await reader.StartInventoryAsync(settings, timeout.Token);
    await foreach (TagReport report in session.ReadReportsAsync(timeout.Token))
    {
        Console.WriteLine(report.EpcHex);
        break;
    }
}
finally
{
    if (reader.AppliedInventory is { IsCallerAuthored: false } && reader.IsConnected)
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await reader.ClearInventorySettingsAsync(cleanup.Token);
    }
    else if (reader.DesiredSettings?.Inventory is not null || !reader.IsConnected)
    {
        Console.Error.WriteLine("Inventory cleanup is unconfirmed; inspect reader resources.");
    }
}
```

`ValidateSettingsAsync()` can be called before `ApplySettingsAsync()` and does
not send protocol messages. `ApplySettingsAsync()` deploys managed settings in
a stopped state; `StartPreparedInventoryAsync()` starts the deployed inventory and
returns an isolated report stream. The quick start above uses inventory-only deployment, does not write persistent reader configuration, and uses a separate cleanup token. Replace the documentation address with a dedicated test reader.

The SDK separates managed and expert control. 14150 and 14151 are default resource IDs, not proof of ownership. A managed claim requires confirmed resource definitions and lifecycle authority; foreign resources with those IDs are preserved by default. The expert
plane is exposed by `reader.RoSpecs`, `reader.AccessSpecs`, and `reader.Protocol`
side-by-side; it is available whenever the connection is Ready and callers own
the resource lifecycle. Expert writes end an active managed session and mark
`ObservedState` stale while retaining `DesiredSettings`. There is no separate
resource-mode gate: expert resource operations are available whenever the
connection is Ready.

When a resource write or exact raw frame makes the device observation stale, the
desired inventory settings remain available. High-level APIs do not adopt unconfirmed resources automatically; the default `PreserveForeign` policy leaves
foreign ROSpecs and AccessSpecs untouched. Use the overload accepting
`ResourceTakeoverPolicy.ReplaceAll` only when deleting every standard resource is
intentional. `ObserveResourcesAsync()` refreshes the observed resource snapshot
and is useful for inspection, but it is not required before a managed operation.
`StartExistingRoSpecAsync(id)` starts and controls execution of an existing eligible ROSpec without replacing its definition. `AttachInventoryAsync(id)` observes an already-running external ROSpec without starting or stopping it; stopping the observation session only detaches locally.

`ReaderCapabilities.ResourceLimits` exposes nullable ROSpec, AccessSpec, graph,
OpSpec, priority, and C1G2 select-filter limits. A zero is an explicit device
limit; `null` means the reader did not report that capability. Managed deployment
preflights final capacity under `PreserveForeign` (the default) or explicit
`ReplaceAll` before changing reader resources.

For connection-wide observation, use `TagsReported` or `ReadTagReportsAsync()`;
these observer outlets are mutually exclusive with the session stream during an
active inventory. When a reader omits the optional `ROSpecID`, the SDK-owned exclusive
session still accepts non-conflicting inventory reports. Do not consume both
`InventorySession.ReadReportsAsync()` and
an observer outlet for the same inventory. For direct LLRP messages, expert
ROSpec/AccessSpec ownership, or protocol generation, use the lower-level
`LlrpNet` projects.

Automatic reconnect is opt-in, bounded, and does not replay tag writes or restore inventory authority. After reconnect, inspect the actual resource state before deploying again. Hardware evidence is limited to recorded firmware and operations; 1.1 and 2.0 have virtual interoperability evidence, not physical certification.

## License And Standard

- This SDK is distributed under the MIT License.
- LLRP 1.0.1, 1.1 and 2.0 are open standards published by GS1/EPCglobal.
