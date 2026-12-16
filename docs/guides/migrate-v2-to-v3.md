# Migrating from V2 to V3

V3.0.0 is a breaking architecture revision targeting .NET 10. Keep existing V2 applications on their pinned V2 packages until the migration is verified. The [V2 site](https://yankai0227.me/LLRPCSharp/v2/) is retained for historical reference.

## Upgrade checklist

1. Update the application to .NET 10. Upgrade all LLRPCSharp packages together to 3.0.0; do not mix V2 and V3 packages.
2. Rebuild against the [public API guide](v3-public-api.md) and [declaration index](v3-public-api-reference.md). Review build errors rather than assuming a drop-in API replacement.
3. Separate device configuration from inventory intent and observed resource state. Use `QueryConfigurationAsync` and `ApplyConfigurationAsync` for independent configuration.
4. Review resource ownership and takeover. `PreserveForeign` is the default; a resource ID alone does not establish ownership. Inspect conflicts before authorizing changes.
5. Use `StartInventoryAsync(settings)` or `PrepareInventoryAsync(settings)` followed by `StartPreparedInventoryAsync()`; do not expect the removed V2-style start overload to recreate resources. Use one report outlet per active inventory.
6. Treat reconnect as connection recovery only. Automatic reconnect is opt-in and bounded; neither automatic nor explicit reconnect replays writes or restores inventory ownership. Re-observe resources and explicitly prepare or deploy when needed.
7. Verify reader firmware, antennas, protocol policy and operation-specific support. LLRP 1.1/2.0 are validated against virtual endpoints, not physically certified.
8. Test representative workloads against a virtual reader and then your dedicated hardware. Validate tag access readback and cleanup; do not infer arbitrary write or lock safety from inventory success.

## Tools

The new [Rust Reader Console](reader-console.md) is Windows x64 only in 3.0.0. The separate [C# CLI](csharp-cli.md) retains its multi-platform archives. The [WinForms sample](../../samples/LlrpSdk.Demo.WinForms/README.md) is a source example. For the exact release scope see [release notes](../releases/v3.0.0.md) and [compatibility](compatibility.md).
