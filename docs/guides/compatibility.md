# V3 compatibility

This page separates implemented software paths, physical evidence and downloadable artifacts. A passing virtual reader test is not device or firmware certification.

| Area | Verified scope or current limit |
|---|---|
| SDK | .NET 10. Install the core SDK and any optional packages at the same exact version. |
| Reader CLI (`llrp`) | Rust front end plus bundled .NET Host. The V3 Reader CLI archive is Windows x64; no Linux or macOS Rust CLI qualification is claimed. |
| WinForms Demo | Windows source sample; not a NuGet package or a separate release download. |
| LLRP 1.0.1 | Physical read-only evidence on Impinj R420 6.4.1.240 and Zebra FX9600 3.32.37.0. |
| LLRP 1.1 and 2.0 | The SDK implements both protocol versions; V3.0.0 gates them with virtual negotiation and interoperability tests. Neither version has a V3.0.0 physical certification. |
| Seuic | Standard-protocol profiles/defaults are available in source. No separate NuGet package or current V3 physical acceptance is claimed. |
| Virtual reader | Deterministic TCP/LLRP endpoint for tests. It models protocol and resource behavior, not physical RF. |

## Physical evidence

- **R420:** real EPC and standard TID, selected Impinj report fields (serialized TID, phase and peak RSSI), plus explicit reconnect and cleanup on the V3 preview source (`0aebe05`).
- **FX9600:** real EPC and attached TID, and Zebra phase on the recorded firmware. This is SDK evidence; it does not qualify the Rust CLI end to end on FX9600. Firmware-reported antenna status may not match physically attached antennas.
- These records do not qualify real tag writes or locks, all vendor extensions, long-duration capture, or recovery from cable loss. Validate the operations, firmware and antennas used in the deployment.

See the dated [interoperability record](../acceptance/reader-interoperability.md) for exact scope and the [WinForms instructions](../../samples/LlrpSdk.Demo.WinForms/README.md) for its dedicated test-device workflow.
