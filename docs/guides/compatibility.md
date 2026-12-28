# V3 compatibility

This page separates implemented software paths, physical evidence and downloadable artifacts. A passing virtual reader test is not device or firmware certification. For the bounded 3.0.1 maintenance-patch evidence and the unresolved R420 sustained-load incident, see the [3.0.1 qualification and upgrade notes](../releases/v3.0.1.md). The 3.0.0 historical checks below retain their original scope.

| Area | Verified scope or current limit |
|---|---|
| SDK | .NET 10. Install the core SDK and any optional packages at the same exact version. |
| Reader CLI (`llrp`) | Rust front end plus bundled .NET Host. The V3 Reader CLI archive is Windows x64; no Linux or macOS Rust CLI qualification is claimed. |
| C# CLI (`LlrpCli`) | Separate self-contained archives for Windows x64, Linux x64, macOS Intel x64 and macOS ARM64. This is not the Rust TUI. See [C# CLI guide](csharp-cli.md). |
| WinForms Demo | Windows source sample; not a NuGet package or a separate release download. |
| LLRP 1.0.1 | Physical read-only evidence on Impinj R420 6.4.1.240 and Zebra FX9600 3.32.37.0. |
| LLRP 1.1 and 2.0 | The SDK implements both protocol versions; V3.0.0 gates them with virtual negotiation and interoperability tests. Neither version has a V3.0.0 physical certification. |
| Seuic | Standard-protocol profiles/defaults are available in source. No separate NuGet package or current V3 physical acceptance is claimed. |
| Virtual reader | Deterministic TCP/LLRP endpoint for tests. It models protocol and resource behavior, not physical RF. |

## Physical evidence

- **R420:** real EPC and standard TID, selected Impinj report fields (serialized TID, phase and peak RSSI), plus explicit reconnect and cleanup on the V3 preview source (`0aebe05`).
- **FX9600:** real EPC and attached TID, and Zebra phase on the recorded firmware. Candidate `96f179c` also passed inventory, explicit reconnect, a 60 s inventory and a User word0 write/restore closed loop on a test tag; this does not qualify the Rust CLI end to end on FX9600. Firmware-reported antenna status may not match physically attached antennas.
- These records do not qualify arbitrary tag writes or locks, all vendor extensions, long-duration capture, or recovery from cable loss. Validate the operations, firmware and antennas used in the deployment.

## Resource state ordering

ROSpec and AccessSpec commands are order-sensitive on real readers even when a reader acknowledges an out-of-order command with `M_Success`.

- The SDK uses this explicit-start order for managed deployments, including temporary TagAccess inventory:
  1. `ADD_ROSPEC` (Disabled)
  2. `ENABLE_ROSPEC` (Inactive/Enabled)
  3. `ADD_ACCESSSPEC` + `ENABLE_ACCESSSPEC` (graph AccessSpecs and, for TagAccess, the temporary AccessSpec)
  4. `START_ROSPEC` (Active)
- Observed device differences:
  - **Impinj R420:** accepts and executes AccessSpecs enabled either before or after `START_ROSPEC`; all three tested command orders returned `M_Success`.
  - **Zebra FX9600 `3.32.37.0`:** accepts `ADD_ACCESSSPEC` / `ENABLE_ACCESSSPEC` after `START_ROSPEC` with `M_Success` but does not execute that AccessSpec (no `OpSpecResult`); the AccessSpec must be enabled before `START_ROSPEC`.
  - **Virtual reader:** rejects `ENABLE_ACCESSSPEC` while the associated ROSpec is `Disabled`; the ROSpec must be Enabled or Active.
- For temporary inventory and a confirmed stopped managed inventory, the SDK therefore installs and enables the temporary AccessSpec after `ENABLE_ROSPEC` and before `START_ROSPEC`, which all three satisfy.
- TagAccess on an inventory that is already `Running` reuses the running graph without stopping or restarting the ROSpec (it temporarily disables and restores enabled AccessSpecs; it sends no `STOP_ROSPEC` or `START_ROSPEC`). On FX9600 an AccessSpec enabled after `START_ROSPEC` is not executed, so TagAccess while an inventory is already running is not supported by that firmware; stop the inventory first (the stopped path uses the order above) or perform TagAccess from idle.
- SDK defaults do not write optional Zebra vendor parameters (`autonomous`, `save-*`, `nxp-quiet`); an explicit `ApplySettingsAsync` with non-null `ZebraReaderConfiguration` fields is required.

See the dated [interoperability record](../acceptance/reader-interoperability.md) for exact scope and the [WinForms instructions](../../samples/LlrpSdk.Demo.WinForms/README.md) for its dedicated test-device workflow.
