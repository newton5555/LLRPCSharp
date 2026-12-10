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

This demo is for a dedicated test reader only. Every Start Inventory action uses the public SDK StartInventoryAsync with ResourceTakeoverPolicy.ReplaceAll, deleting all existing standard ROSpec and AccessSpec definitions before deploying the new inventory. The connection area displays this warning; no additional takeover checkbox or confirmation is needed. Connecting alone does not replace resources. The SDK's default PreserveForeign policy is unchanged. Do not use this demo against a shared or production reader. No automatic retry. Configuration apply and individual tag access retain their dedicated-reader safety checks. Operations are serialized, the report stream is consumed on a worker and the grid is refreshed in batches. The finite ROSpec duration plus host deadline limit normal inventory; cancellation and close use bounded SDK-owned inventory cleanup and show the remaining resource counts. A lost connection, forced process termination or device failure can leave resources; inspect the Reader before reconnecting. The sample is not a production fleet-management application.

## Automated smoke

`--smoke` opens the UI, verifies required controls are visible and not clipped on all four tabs at the default and minimum window sizes, then closes without connecting to a reader. For explicit tag-read acceptance against a dedicated endpoint with available tags (this replaces all existing standard inventory resources):

```powershell
& "./artifacts/winforms-demo/LlrpSdk.Demo.WinForms.exe" --verify-read-only 127.0.0.1 18584 "$env:TEMP/llrp-gui-result.txt"
```

This runs a ten-second attached-TID inventory on antenna 1, requests supported vendor fields, checks the displayed grid, confirms empty resources after takeover and cleanup, then disconnects. It never writes device configuration or tags. The result file and process exit code distinguish success from failure. Use the virtual device CLI to test without RF hardware. Physical write and configuration-apply interactions require separate manual acceptance.
