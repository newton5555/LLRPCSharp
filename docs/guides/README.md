# Programmer’s Guides

These guides describe the two application-facing entry points. Protocol
models, codecs, and generated assets belong to `LlrpNet` and are documented in
the architecture and protocol reference sections.

- [Reader SDK Programmer’s Guide](sdk-api-guide.md): use the managed
  `LlrpReader` client from a .NET application.
- [C# CLI Guide](csharp-cli.md): separate command-line client for Windows, Linux and macOS.
- [Reader CLI Guide](reader-console.md): operate a reader, monitor inventory, and inspect wire traffic with `llrp`.
- [Virtual Device CLI and SDK tool](virtual-device-cli.md): host one virtual
  LLRP device through the device-side CLI or public SDK facade when writing tests.

- [SDK developer demo](sdk-demo.md): executable examples using the frozen public V3 SDK.

## V3 adoption

- [V2 → V3 migration](migrate-v2-to-v3.md)

- [Check platforms, protocols and tested reader firmware](compatibility.md)

- [3.0.1 release notes, package scope and patch upgrade](../releases/v3.0.1.md)
- [WinForms SDK Demo](../../samples/LlrpSdk.Demo.WinForms/README.md)
