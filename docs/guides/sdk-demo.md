# SDK developer demo

For V3, the [WinForms Demo](../../samples/LlrpSdk.Demo.WinForms/README.md) is a separate Windows source sample. It starts from the UI parameters, can optionally prefill from an existing ROSpec, and confirms the exact stopped task before any necessary replacement. Its manual JSON files save UI parameters, not the full device configuration. The console SDK examples below remain independent of WinForms and the [Rust Reader Console](reader-console.md).


The executable in [samples/LlrpSdk.Demo](../../samples/LlrpSdk.Demo) demonstrates the frozen V3 public client SDK. It is intentionally not another CLI shell, GUI, device simulator, or hardware acceptance tool. It references only the public SDK and vendor packages.

Run from the repository root:

```powershell
dotnet run --project samples/LlrpSdk.Demo -- --help
dotnet run --project samples/LlrpSdk.Demo -- info 192.0.2.10 5084
dotnet run --project samples/LlrpSdk.Demo -- inventory 192.0.2.10 5084 --yes
dotnet run --project samples/LlrpSdk.Demo -- prepared 192.0.2.10 5084 --yes
dotnet run --project samples/LlrpSdk.Demo -- plan 192.0.2.10 5084 --yes
dotnet run --project samples/LlrpSdk.Demo -- read-tid 192.0.2.10 5084 E28011710000020D056E9BEE --yes
dotnet run --project samples/LlrpSdk.Demo -- keepalive 192.0.2.10 5084 5000 --yes
dotnet run --project samples/LlrpSdk.Demo -- impinj-plan 192.0.2.10 5084
dotnet run --project samples/LlrpSdk.Demo -- zebra-plan 192.0.2.10 5084
```

Replace the documentation IP address, port and EPC with an explicitly selected test reader and tag. Use an isolated test tag and a dedicated reader for mutations; keepalive changes persist on the device. Vendor Plan examples compile only and require the matching active extension. They do not start RF inventory; extension initialization can still exchange messages.

## Learning order

| Scenario | Public API demonstrated |
| --- | --- |
| info | Reader builder, automatic negotiation, capabilities and configuration/status readback |
| inventory | Device defaults, fluent editing, independent validation, start, report stream and scoped cleanup |
| prepared | Prepare disabled graph, start confirmed graph, stop/retain, then clear |
| plan | Compile/edit version-explicit protocol records, retain-on-stop, then clear |
| read-tid | EPC selection, one-shot TID result and failure handling |
| keepalive | Read/merge/validate/apply full writable configuration, readback |
| impinj-plan | Matching Impinj extension and typed report selection |
| zebra-plan | Matching Zebra extension and typed report selection |

All examples use public APIs; none uses CLI handlers or internal coordinator access. Read one report outlet at a time. Inventory and Plan demos read for one second, with a distinct bounded cleanup token. Default takeover preserves foreign resources; no ID-zero delete or automatic restore. A lost connection or authority cannot be treated as cleanup success. See the [V3 public API guide](v3-public-api.md).

`DeveloperDemoTests` in Interop.Tests exercises the executable dispatcher using actual TCP virtual readers on 1.0.1/1.1/2.0, verifies negotiated version, report delivery, cleanup readback, TID and keepalive, and verifies Impinj R420 virtual Plan compilation. The initial slice verified Impinj compilation; the additional scenarios below extend this evidence.

## Additional scenarios (slice 2)

```powershell
dotnet run --project samples/LlrpSdk.Demo -- inventory-tid 192.0.2.10 5084 --yes
dotnet run --project samples/LlrpSdk.Demo -- read-user 192.0.2.10 5084 E28011710000020D056E9BEE --yes
dotnet run --project samples/LlrpSdk.Demo -- write-user 192.0.2.10 5084 E28011710000020D056E9BEE ABCD1234 --yes
dotnet run --project samples/LlrpSdk.Demo -- write-epc 192.0.2.10 5084 E28011710000020D056E9BEE E28011710000020D056E9BEF --yes
dotnet run --project samples/LlrpSdk.Demo -- sequence 192.0.2.10 5084 E28011710000020D056E9BEE --yes
dotnet run --project samples/LlrpSdk.Demo -- gpo 192.0.2.10 5084 1 on --yes
dotnet run --project samples/LlrpSdk.Demo -- events 192.0.2.10 5084
dotnet run --project samples/LlrpSdk.Demo -- expert 192.0.2.10 5084 --yes
```

Use an isolated expendable tag, a dedicated reader and safe output wiring. User memory examples use two words at offset zero and the zero access password. EPC writes are non-atomic: the demo reads TID first and attempts readback using that selector; a TID prefix is not unique proof. Do not blindly retry a failed write. GPIO readback is configuration evidence, not an electrical measurement. Events are observed without changing notification settings; zero received events is a valid observation. Expert requires an empty exclusive reader, adds ROSpec 600 and only deletes after a successful stop of its acknowledged execution session; do not run on a shared production reader.

The virtual Server now executes continuous attached AccessSpecs in inventory rounds. The attached-TID and EPC-write/readback demos pass on TCP virtual devices for 1.0.1, 1.1 and 2.0. Virtual EPC length/index changes and prefix-sharing tags are covered. Full virtual RF, CRC, security and AccessSpec trigger conformance is not implied. Zebra compilation passes against a simulated matching identity. The initial 2026-12-09 zero-tag runs were superseded by later recorded R420 and FX9600 inventory and selected vendor-field evidence. See the [dated interoperability record](../acceptance/reader-interoperability.md). The demo tests do not qualify every physical tag write, lock, reader or vendor feature.

## Windows graphical demo

The separate [WinForms SDK demo](../../samples/LlrpSdk.Demo.WinForms/README.md) provides manual connection, live inventory, configuration and tag access using the same public SDK. Run `dotnet run --project samples/LlrpSdk.Demo.WinForms -c Release` on Windows. It is a nonpackable sample, not part of the SDK package or Rust TUI.
