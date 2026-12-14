# LlrpSdk.Demo.WinForms

Windows GUI sample for manual testing with the V3 SDK. The demo uses only public SDK APIs and optional vendor registrations; it does not depend on CLI internals or change the SDK API.

See [V3 compatibility](../../docs/guides/compatibility.md) before testing on hardware. This is a source sample, not a separate release download.

## Run

From the repository root on Windows with the .NET 10 SDK:

```powershell
dotnet run --project samples/LlrpSdk.Demo.WinForms -c Release
```

Self-contained local publish:

```powershell
dotnet publish samples/LlrpSdk.Demo.WinForms -c Release -r win-x64 --self-contained true -o artifacts/winforms-demo
& "./artifacts/winforms-demo/LlrpSdk.Demo.WinForms.exe"
```

## Manual test

1. Enter the Reader IP and port, select protocol/vendor Auto or explicit values, and connect. The identity and current configuration are read back.
2. Select only the physically connected antenna(s). Reader-reported connection status is advisory; FX9600 can report all ports connected even with a single attached antenna. The default is antenna 1.
3. Start a finite inventory (default 15 s). By default the sample uses reader-selected RF settings; the optional power index/hop/channel override applies only to this inventory. Enable attached TID and supported vendor report fields as needed. Stop early with Stop and clear.
4. Inspect the EPC/TID table, antenna, RSSI, raw extension values, report count, and SDK drops. SeenCount is the sum of reported counts; an absent count is treated as 1. The table aggregates by EPC, not by physical tag identity, and holds at most 2000 distinct EPCs. Capacity-excluded observations are counted separately.
5. Configuration tab: read current JSON, edit, validate and explicitly confirm apply. Readback is shown, not a promise of identical firmware behavior. No inventory is deployed by configuration apply.
6. Tag access tab: select a tag by EPC or TID, memory bank, antenna, word offset and count. User write and EPC write require explicit confirmation and physically isolating one expendable test tag; the demo reads TID before writing and verifies by TID afterwards. Selection matches bits, not uniqueness. Do not retry a failed/uncertain write without inspecting the tag. Lock/Kill are not exposed.

### Start inventory and save settings

- A single existing ROSpec can prefill UI-supported fields (antennas, common session/population, shared RF override, and a supported duration). The UI does not copy filters, automatic triggers, per-antenna differences or vendor/AccessSpec settings.
- Start always validates the UI and builds a new finite scan. Keep a single stopped ROSpec if there is verified spare capacity and its ID does not conflict. Otherwise show its exact ID and ask before deleting it. Recheck the stopped definition after confirmation, then start from the UI. Reject active or ambiguous resources and any existing AccessSpec.
- Stop and normal window close clean up only the newly created task. There is no automatic backup, restoration, bulk delete, retry or restart. If deployment fails after deletion, report that the old task was removed and not restored.
- Export and Import save/load only the parameters exposed in the inventory UI. Import never writes to the reader. A UI JSON file is not a backup of the full ROSpec or Reader configuration.

Use a dedicated test device to replace a task. Resource rechecks are not an exclusive device lock. Inspect the device after a lost connection.

## Automated smoke

`--smoke` opens the UI, verifies required controls are visible and not clipped on all four tabs at the default and minimum window sizes, then closes without connecting to a reader. For explicit tag-read acceptance against an empty dedicated endpoint with available tags:

```powershell
& "./artifacts/winforms-demo/LlrpSdk.Demo.WinForms.exe" --verify-read-only 127.0.0.1 18584 "$env:TEMP/llrp-gui-result.txt"
```

This runs a ten-second attached-TID inventory on antenna 1, requests supported vendor fields, checks the displayed grid, confirms empty resources after SDK-owned cleanup, then disconnects. It never writes device configuration or tags. The result file and process exit code distinguish success from failure. Use the virtual device CLI to test without RF hardware. Physical write and configuration-apply interactions require separate manual acceptance.

The optional `--verify-resource-modes 127.0.0.1 PORT RESULT` probe uses an empty disposable loopback reader. It checks prefill, manual profile round-trip, cancellation preserving the old ROSpec, edited values in the newly deployed wire definition, no restoration on stop, and protection of running ROSpecs and AccessSpecs.
