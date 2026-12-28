# Migrating from V2 to V3

V3.0.0 is a breaking architecture revision targeting .NET 10. Keep existing V2 applications on their pinned V2 packages until the migration is verified. The [V2 site](https://yankai0227.me/LLRPCSharp/v2/) is retained for historical reference.

## Upgrade checklist

1. Update the application to .NET 10. Upgrade all LLRPCSharp packages together to the same V3 version. This snapshot targets 3.0.1; use it once published, or the preceding 3.0.0 release before that. Do not mix V2 and V3 or differing V3 package versions.
2. Rebuild against the [public API guide](v3-public-api.md) and [declaration index](v3-public-api-reference.md). Review build errors rather than assuming a drop-in API replacement.
3. Separate device configuration from inventory intent and observed resource state. Use `QueryConfigurationAsync` and `ApplyConfigurationAsync` for independent configuration.
4. Review resource ownership and takeover. `PreserveForeign` is the default; a resource ID alone does not establish ownership. Inspect conflicts before authorizing changes.
5. Use `StartInventoryAsync(settings)` or `PrepareInventoryAsync(settings)` followed by `StartPreparedInventoryAsync()`; do not expect the removed V2-style start overload to recreate resources. Use one report outlet per active inventory.
6. Treat reconnect as connection recovery only. Automatic reconnect is opt-in and bounded; neither automatic nor explicit reconnect replays writes or restores inventory ownership. Re-observe resources and explicitly prepare or deploy when needed.
7. Verify reader firmware, antennas, protocol policy and operation-specific support. LLRP 1.1/2.0 are validated against virtual endpoints, not physically certified.
8. Test representative workloads against a virtual reader and then your dedicated hardware. Validate tag access readback and cleanup; do not infer arbitrary write or lock safety from inventory success.

## Tools

The [Rust Reader Console](reader-console.md) remains Windows x64 only for 3.0.1. The separate [C# CLI](csharp-cli.md) retains its multi-platform archives. The [WinForms sample](../../samples/LlrpSdk.Demo.WinForms/README.md) is a source example. For an existing V3 application, use the [3.0.0 → 3.0.1 patch upgrade notes](../releases/v3.0.1.md#upgrade-from-300). For exact release scope see [3.0.1 release notes](../releases/v3.0.1.md) and [compatibility](compatibility.md).
