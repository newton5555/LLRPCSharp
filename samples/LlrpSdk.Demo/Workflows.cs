using LlrpSdk.Extensions.Impinj;
using LlrpSdk.Extensions.Zebra;
using V101 = LlrpNet.Protocol.Parameters.V1_0_1;
using V11 = LlrpNet.Protocol.Parameters.V1_1;
using V20 = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpSdk.Demo;

internal static partial class Workflows
{
    internal static async Task ShowInfoAsync(LlrpReader reader, TextWriter output, CancellationToken ct)
    {
        var capabilities = await reader.RefreshCapabilitiesAsync(ct);
        var snapshot = await reader.QueryConfigurationAsync(ct);
        output.WriteLine($"Manufacturer: {reader.Identity?.ManufacturerId}; model: {reader.Identity?.ModelId}");
        output.WriteLine($"Antennas: {capabilities.MaxNumberOfAntennas}");
        output.WriteLine($"Keepalive: {snapshot.Configuration.Keepalive.IntervalMs} ms");
        output.WriteLine($"GPI readback entries: {snapshot.Status.Gpis.Count}; GPO configuration entries: {snapshot.Configuration.Gpos.Count}");
    }

    // Use negotiated/device-specific defaults. Do not assume RF indexes or antenna count.
    private static async Task<InventorySettings> IntentAsync(LlrpReader reader, CancellationToken ct)
    {
        var defaults = await reader.GetDefaultSettingsAsync(ct);
        var intent = defaults.Settings.Inventory ?? throw new InvalidOperationException("No default inventory intent.");
        return intent.Edit(b => b.StartExplicitly().StopManually().ReportEveryTag());
    }

    internal static async Task RunInventoryAsync(LlrpReader reader, bool prepared, TextWriter output, CancellationToken ct, bool attachedTid = false)
    {
        var settings = await IntentAsync(reader, ct);
        if (attachedTid) { settings = settings.Edit(b => b.WithTid()); }
        (await reader.ValidateInventoryAsync(settings, ct)).ThrowIfInvalid();
        try
        {
            InventorySession session;
            if (prepared)
            {
                await reader.PrepareInventoryAsync(settings, ct);
                output.WriteLine("Prepared (disabled).");
                session = await reader.StartPreparedInventoryAsync(ct);
            }
            else
            {
                session = await reader.StartInventoryAsync(settings, ct);
            }
            await ReadReportsAsync(session, output, ct);
            if (prepared)
            {
                await reader.StopInventoryAsync(ct);
                output.WriteLine("Stopped; definition retained.");
            }
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            if (reader.IsConnected && reader.AppliedInventory is { IsCallerAuthored: false })
            {
                await reader.ClearInventorySettingsAsync(cleanup.Token);
                output.WriteLine("Managed inventory cleared.");
            }
            else if (reader.DesiredSettings?.Inventory is not null || !reader.IsConnected)
            {
                throw new InvalidOperationException("Cleanup not confirmed; inspect resources before retrying.");
            }
        }
    }

    internal static async Task RunPlanAsync(LlrpReader reader, TextWriter output, CancellationToken ct)
    {
        var settings = await IntentAsync(reader, ct);
        var plan = await reader.CompileInventoryPlanAsync(settings, ct);
        // A Plan contains negotiated-version protocol records, not another connection.
        plan = plan with
        {
            RoSpec = plan.RoSpec switch
            {
                V101.ROSpec ro => ro with { Priority = 3 },
                V11.ROSpec ro => ro with { Priority = 3 },
                V20.ROSpec ro => ro with { Priority = 3 },
                _ => throw new NotSupportedException("Unexpected negotiated ROSpec type."),
            },
        };

        try
        {
            var session = await reader.StartInventoryPlanAsync(plan, InventoryResourceLifetime.RetainOnStop, ct);
            await ReadReportsAsync(session, output, ct);
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            if (reader.IsConnected && reader.AppliedInventory is { IsCallerAuthored: true })
            {
                await reader.StopInventoryAsync(cleanup.Token);
                await reader.ClearInventoryPlanAsync(cleanup.Token);
                output.WriteLine("Plan cleared.");
            }
            else
            {
                throw new InvalidOperationException("Plan cleanup not confirmed; inspect resources before retrying.");
            }
        }
    }

    private static async Task ReadReportsAsync(InventorySession session, TextWriter output, CancellationToken ct)
    {
        using var duration = CancellationTokenSource.CreateLinkedTokenSource(ct);
        duration.CancelAfter(TimeSpan.FromSeconds(1));
        try
        {
            await foreach (var tag in session.ReadReportsAsync(duration.Token))
            {
                output.WriteLine($"EPC={tag.EpcHex}; TID={tag.TidHex}; antenna={tag.AntennaId}; RSSI={tag.PeakRssi}");
                // Vendor fields are separate from standard attached TID, and may be absent.
                if (tag.GetSerializedTidHex() is { } serializedTid) { output.WriteLine($"Impinj serialized TID={serializedTid}"); }
                if (tag.GetPhase() is { } phase) { output.WriteLine($"Zebra phase (raw)={phase}"); }
            }
        }
        catch (OperationCanceledException) when (duration.IsCancellationRequested && !ct.IsCancellationRequested) { }
        ct.ThrowIfCancellationRequested();
        if (!duration.IsCancellationRequested) { throw new InvalidOperationException("Report stream ended early."); }
        output.WriteLine($"Dropped reports: {session.DroppedReportCount}");
    }

    internal static async Task<bool> ReadTidAsync(LlrpReader reader, string epc, TextWriter output, CancellationToken ct)
    {
        // EPC matching is not a guarantee of uniqueness; use one isolated test tag.
        var result = await reader.ReadTidAsync(TagSelection.ByEpc(epc), timeout: TimeSpan.FromSeconds(5), cancellationToken: ct);
        if (!result.Success)
        {
            output.WriteLine($"TID read failed: {result.Error}");
            return false;
        }
        output.WriteLine($"TID={result.ReadDataHex}");
        return true;
    }

    internal static async Task ChangeKeepaliveAsync(LlrpReader reader, uint intervalMs, TextWriter output, CancellationToken ct)
    {
        var readback = await reader.QueryConfigurationAsync(ct);
        var changed = readback.Configuration with
        {
            Keepalive = new KeepaliveConfiguration { TriggerType = KeepaliveTriggerType.Periodic, IntervalMs = intervalMs },
        };
        (await reader.ValidateConfigurationAsync(changed, ct)).ThrowIfInvalid();
        await reader.ApplyConfigurationAsync(changed, ct);
        var after = await reader.QueryConfigurationAsync(ct);
        if (after.Configuration.Keepalive != changed.Keepalive)
        {
            throw new InvalidOperationException("Keepalive readback does not match the requested configuration.");
        }
        output.WriteLine($"Keepalive applied and read back: {after.Configuration.Keepalive.IntervalMs} ms");
    }

    internal static async Task CompileVendorPlanAsync(LlrpReader reader, bool impinj, TextWriter output, CancellationToken ct)
    {
        if (impinj ? reader.Extensions.Get<ImpinjReaderExtension>() is null : reader.Extensions.Get<ZebraReaderExtension>() is null)
        {
            throw new InvalidOperationException("The requested vendor extension is not active on this reader.");
        }
        var settings = await IntentAsync(reader, ct);
        settings = impinj
            ? settings.Edit(b => b.Impinj(i => i.IncludeSerializedTid().IncludePeakRssi()))
            : settings.Edit(b => b.Zebra(z => z.IncludePhase()));
        (await reader.ValidateInventoryAsync(settings, ct)).ThrowIfInvalid();
        var plan = await reader.CompileInventoryPlanAsync(settings, ct);
        output.WriteLine($"Compiled {plan.ProtocolVersion}: {plan.RoSpec.GetType().Name}; AccessSpecs={plan.AccessSpecs.Count}");
        output.WriteLine("No inventory deployed.");
    }
}
