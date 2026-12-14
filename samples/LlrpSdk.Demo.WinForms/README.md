# LlrpSdk.Demo.WinForms

Windows GUI sample for manual testing with the V3 SDK. The demo uses only public SDK APIs and optional vendor registrations; it does not depend on CLI internals or change the SDK API.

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

### Existing reader resources

- Empty reader: Start creates a bounded inventory with the selected Demo settings. Stop, disconnect and normal window close stop the run and clean up only the SDK deployment owned by this Demo connection.
- One disabled ROSpec with an explicit start trigger and no enabled linked or wildcard AccessSpec: confirm to run its original definition. This does not apply Demo antenna, power or TID options. Stop restores Disabled and retains the definition. Control existing tasks only on a dedicated test reader: the resource query is not a device lock.
- One active ROSpec: confirm to view its reports. Stop or close only detaches the local observer.
- Other or unknown resource states: refuse to start, replace or delete anything. After unexpected disconnect, no automatic restart, stop or deletion is attempted. Inspect the device if cleanup is not confirmed.

Operations are serialized and the report stream is consumed on a worker. A lost connection or forced process termination can leave resources on the device. This sample is not a production fleet-management application.

## Automated smoke

`--smoke` opens the UI, verifies required controls are visible and not clipped on all four tabs at the default and minimum window sizes, then closes without connecting to a reader. For explicit tag-read acceptance against an empty dedicated endpoint with available tags:

```powershell
& "./artifacts/winforms-demo/LlrpSdk.Demo.WinForms.exe" --verify-read-only 127.0.0.1 18584 "$env:TEMP/llrp-gui-result.txt"
```

This runs a ten-second attached-TID inventory on antenna 1, requests supported vendor fields, checks the displayed grid, confirms empty resources after SDK-owned cleanup, then disconnects. It never writes device configuration or tags. The result file and process exit code distinguish success from failure. Use the virtual device CLI to test without RF hardware. Physical write and configuration-apply interactions require separate manual acceptance.

The optional `--verify-resource-modes 127.0.0.1 PORT RESULT` probe runs only on an empty disposable loopback reader. It verifies confirmation cancellation, repeat reuse and disabled readback, observation-only detach, and refusal with an enabled AccessSpec or multiple ROSpecs. Close the virtual reader after the probe; its test fixtures are deliberately left intact.
