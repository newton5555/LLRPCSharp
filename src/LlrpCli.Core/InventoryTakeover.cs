using LlrpNet.Protocol.Parameters;
using LlrpSdk;

namespace LlrpCli.Commands;

/// <summary>Explicit, narrowly scoped replacement of unclaimed ordinary inventory IDs.</summary>
internal static class InventoryTakeover
{
    public static ConfirmationArguments Parse(string[] args)
    {
        var parsed = OperationConfirmation.Parse(args);
        if (parsed.Values.Length != 0 || parsed.Authorization is not null)
        {
            throw new CliUsageException("Use inventory start or inventory prepare [--confirm TOKEN]; request a fresh preview first.");
        }
        return parsed;
    }

    public static async Task<ScopedClearPreview?> RunAsync(LlrpReader reader, InventoryIntentSession intent,
        string action, ConfirmationArguments parsed, OperationConfirmation confirmations,
        ExpertMutationReview review, CancellationToken token)
    {
        review.EnsureReady();
        var connection = reader.ConnectionId;
        var settings = await intent.GetAsync(reader, token);
        (await intent.ValidateAsync(reader, token)).ThrowIfInvalid();
        var graph = await reader.ObserveResourcesAsync(token);
        if (reader.ConnectionId != connection || reader.ObservedState != ReaderObservedState.Synchronized ||
            reader.AppliedInventory is not null || reader.OperationState != ReaderOperationState.Idle)
        {
            throw new InvalidOperationException("Takeover requires synchronized resources and no owned deployment or active local operation.");
        }
        if (graph.RoSpecs.Count + graph.AccessSpecs.Count > 128)
        {
            throw new InvalidOperationException("Resource graph too large for ordinary takeover; inspect resources explicitly.");
        }
        ExpertResourceIdentity Identity(ILlrpParameter p, bool ro) => ExpertResourceDefinition.Identity(reader.NegotiatedVersion, ro, p);
        var roots = graph.RoSpecs.Where(p => Identity(p, true).Id == LlrpReader.ManagedInventoryRoSpecId).ToArray();
        var accesses = graph.AccessSpecs.Where(p =>
        {
            var id = Identity(p, false);
            return (roots.Length != 0 && id.Target == LlrpReader.ManagedInventoryRoSpecId) ||
                (settings.AttachedData.Enabled && id.Id == LlrpReader.ManagedInventoryAttachedDataAccessSpecId);
        }).ToArray();
        // A wildcard AccessSpec can affect the new inventory; never silently remove or activate it.
        if (graph.AccessSpecs.Any(p => Identity(p, false) is { Target: 0, State: not 0 }))
        {
            throw new InvalidOperationException("An enabled wildcard AccessSpec may affect inventory; inspect it explicitly before takeover.");
        }
        if (roots.Length == 0 && accesses.Length == 0)
        {
            throw new CliUsageException("Conflict no longer present; run inventory command again.");
        }
        string[] Encode(IEnumerable<ILlrpParameter> items, bool ro) => items.OrderBy(p => Identity(p, ro).Id)
            .Select(p => Convert.ToHexString(reader.Registry.EncodeParameter(reader.NegotiatedVersion, p))).ToArray();
        var binding = new { Intent = InventoryIntentSnapshot.Capture(settings, reader),
            Ro = Encode(graph.RoSpecs, true), Access = Encode(graph.AccessSpecs, false),
            Roots = Encode(roots, true), Targets = Encode(accesses, false) };
        if (parsed.Token is null)
        {
            var challenge = confirmations.Issue(connection, action, [], OperationRisk.Review, binding);
            var rows = ExpertResourceWorkflow.Project(reader, true, roots).Items
                .Concat(ExpertResourceWorkflow.Project(reader, false, accesses).Items).ToArray();
            return new(action + " takeover", challenge.Token, rows, [],
                "Default inventory resources are already in use. Review the listed conflicting resources (including linked AccessSpecs). Confirm to stop/remove only these resources and continue the requested inventory operation. Other resources are preserved.");
        }
        if (!confirmations.Consume(connection, action, [], OperationRisk.Review, binding, parsed.Token))
        {
            throw new CliUsageException("Takeover confirmation is stale, used or mismatched. Run the inventory command again.");
        }
        token.ThrowIfCancellationRequested();
        await review.ExecuteAsync("Inventory", LlrpReader.ManagedInventoryRoSpecId, "takeover", async () =>
        {
            if (reader.ConnectionId != connection || reader.AppliedInventory is not null)
            {
                throw new InvalidOperationException("Resource authority changed; inspect resources.");
            }
            foreach (var p in accesses)
            {
                var target = Identity(p, false);
                if (target.State != 0)
                {
                    await ExpertResourceWorkflow.ControlAsync(reader, false, "disable", target.Id, token);
                }
                await ExpertResourceWorkflow.ControlAsync(reader, false, "delete", target.Id, token);
            }
            foreach (var p in roots)
            {
                var target = Identity(p, true);
                if (target.State == 2)
                {
                    await ExpertResourceWorkflow.ControlAsync(reader, true, "stop", target.Id, token);
                }
                if (target.State != 0)
                {
                    await ExpertResourceWorkflow.ControlAsync(reader, true, "disable", target.Id, token);
                }
                await ExpertResourceWorkflow.ControlAsync(reader, true, "delete", target.Id, token);
            }
            var after = await reader.ObserveResourcesAsync(token);
            if (reader.ObservedState != ReaderObservedState.Synchronized ||
                after.RoSpecs.Any(p => roots.Any(r => Identity(r, true).Id == Identity(p, true).Id)) ||
                after.AccessSpecs.Any(p => accesses.Any(a => Identity(a, false).Id == Identity(p, false).Id)))
            {
                throw new InvalidOperationException("Takeover removal could not be verified; inspect resources.");
            }
        });
        return null;
    }
}
