using System.Globalization;
using System.Collections.Concurrent;
using V101 = LlrpNet.Protocol.Parameters.V1_0_1;
using V11 = LlrpNet.Protocol.Parameters.V1_1;
using V20 = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpSdk.Demo;

internal static partial class Workflows
{
    internal static async Task<bool> TagAccessAsync(LlrpReader reader, string scenario, string epc, string? data, TextWriter output, CancellationToken ct)
    {
        // Isolate a single expendable test tag. These examples use the default zero access password.
        var selection = TagSelection.ByEpc(epc);
        var read = new ReadTagRequest { Selection = selection, MemoryBank = TagMemoryBank.User, WordCount = 2 };
        var timeout = TimeSpan.FromSeconds(5);
        if (scenario == "sequence")
        {
            var sequence = await reader.ExecuteTagAccessSequenceAsync(new TagAccessSequenceRequest
            {
                Operations = [read with { MemoryBank = TagMemoryBank.Tid, WordCount = 6 }, read],
            }, timeout, ct);
            foreach (var operation in sequence.Operations)
            {
                output.WriteLine($"OpSpec {operation.OpSpecID}: success={operation.Success}; data={Hex(operation.ReadData)}; error={operation.Error}");
            }
            return sequence.Operations.Count == 2 && sequence.Operations.All(o => o.Success)
                && sequence.Operations.Select(o => o.OpSpecID).Order().SequenceEqual(new ushort[] { 1, 2 });
        }
        if (scenario == "write-epc")
        {
            var tid = await reader.ReadTidAsync(selection, timeout: timeout, cancellationToken: ct);
            if (!tid.Success || tid.ReadData.Count == 0) { output.WriteLine($"Cannot read verification TID: {tid.Error}"); return false; }
            // A TID prefix is not proof of uniqueness. Verify against the same isolated tag.
            var write = await reader.WriteEpcAsync(selection, data!, timeout: timeout, cancellationToken: ct);
            if (!write.Success) { output.WriteLine($"EPC write failed: {write.Error}; inspect tag before retrying."); return false; }
            var verify = await reader.ReadTidAsync(TagSelection.ByTid(tid.ReadDataHex), words: checked((ushort)tid.ReadData.Count), timeout: timeout, cancellationToken: ct);
            bool verified = verify.Success && verify.Tag.EpcHex.Equals(data, StringComparison.OrdinalIgnoreCase) && verify.ReadDataHex == tid.ReadDataHex;
            output.WriteLine(verified ? $"EPC verified: {verify.Tag.EpcHex}" : "EPC write acknowledged but readback not verified.");
            return verified;
        }
        if (scenario == "write-user")
        {
            ushort[] words = [ushort.Parse(data![..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                ushort.Parse(data[4..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)];
            var write = await reader.WriteTagMemoryAsync(new WriteTagRequest
            {
                Selection = selection, MemoryBank = TagMemoryBank.User, WriteData = words,
            }, timeout, ct);
            if (!write.Success) { output.WriteLine($"User write failed: {write.Error}"); return false; }
        }
        var result = await reader.ReadTagMemoryAsync(read, timeout, ct);
        output.WriteLine(result.Success ? $"User={result.ReadDataHex}" : $"User read failed: {result.Error}");
        return result.Success && (scenario != "write-user" || result.ReadDataHex.Equals(data, StringComparison.OrdinalIgnoreCase));
    }

    internal static async Task SetGpoAsync(LlrpReader reader, ushort port, bool state, TextWriter output, CancellationToken ct)
    {
        // This is a targeted write, not a full configuration apply.
        await reader.SetGpoAsync(port, state, ct);
        var snapshot = await reader.QueryConfigurationAsync(ct);
        if (!snapshot.Configuration.Gpos.Any(p => p.GpoPortNumber == port && p.GpoData == state))
        {
            throw new InvalidOperationException("GPO write not confirmed by readback.");
        }
        output.WriteLine($"GPO {port}={(state ? "on" : "off")} (configuration readback; not electrical measurement)");
    }

    internal static async Task ObserveEventsAsync(LlrpReader reader, TextWriter output, CancellationToken ct)
    {
        // Callbacks queue small observations only; don't reenter the reader or block the pump.
        int keepalives = 0;
        var pins = new ConcurrentQueue<string>();
        EventHandler<EventArgs> keepalive = (_, _) => Interlocked.Increment(ref keepalives);
        EventHandler<GpiChangedEventArgs> gpi = (_, e) => pins.Enqueue($"GPI {e.PortNumber}={e.State}");
        reader.KeepaliveReceived += keepalive;
        reader.GpiChanged += gpi;
        try { await Task.Delay(TimeSpan.FromSeconds(1), ct); }
        finally
        {
            reader.KeepaliveReceived -= keepalive;
            reader.GpiChanged -= gpi;
        }
        output.WriteLine($"Keepalives observed: {Volatile.Read(ref keepalives)}");
        foreach (string pin in pins) { output.WriteLine(pin); }
        output.WriteLine("No event configuration was changed.");
    }

    internal static async Task RunExpertAsync(LlrpReader reader, TextWriter output, CancellationToken ct)
    {
        // Expert mode is caller-controlled. Use a dedicated reader; never adopt or delete foreign resources.
        const uint id = 600;
        var before = await reader.ObserveResourcesAsync(ct);
        if (before.RoSpecs.Count != 0 || before.AccessSpecs.Count != 0)
        {
            throw new InvalidOperationException("Expert demo requires an empty dedicated reader.");
        }
        var settings = (await IntentAsync(reader, ct)).Edit(b => b.WithoutAttachedData());
        var plan = await reader.CompileInventoryPlanAsync(settings, ct);
        var definition = plan.RoSpec switch
        {
            V101.ROSpec ro => (LlrpNet.Protocol.Parameters.ILlrpParameter)(ro with { ROSpecID = id }),
            V11.ROSpec ro => ro with { ROSpecID = id },
            V20.ROSpec ro => ro with { ROSpecID = id },
            _ => throw new NotSupportedException("Unexpected ROSpec version."),
        };
        // An acknowledged Add establishes our definition; failed Add is never followed by blind deletion.
        await reader.RoSpecs.AddAsync(definition, ct);
        InventorySession? session = null;
        try
        {
            session = await reader.StartExistingRoSpecAsync(id, ct);
            await ReadReportsAsync(session, output, ct);
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            if (!reader.IsConnected || session is null) { throw new InvalidOperationException("Expert resource cleanup uncertain; inspect ROSpec 600."); }
            await session.StopAsync(cleanup.Token);
            // This demo assumes exclusive control of the dedicated endpoint. Stop must succeed before Delete.
            await reader.RoSpecs.DeleteAsync(id, cleanup.Token);
            output.WriteLine("Expert ROSpec cleared.");
        }
    }

    private static string Hex(IEnumerable<ushort> words) => string.Concat(words.Select(w => w.ToString("X4", CultureInfo.InvariantCulture)));
}
