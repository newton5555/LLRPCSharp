using LlrpNet.Protocol.Parameters;
using LlrpNet.Protocol.Registry;

namespace LlrpSdk;

/// <summary>
/// Owns inventory resource authority and the common wire deployment sequence.
/// Commands are serialized by the reader operation gate.
/// </summary>
internal sealed class ResourceCoordinator(
    RoSpecService roSpecs,
    AccessSpecService accessSpecs,
    Func<ILlrpProtocolAdapter> adapter)
{
    private readonly object deploymentGate = new();
    private long deploymentGeneration;
    internal sealed record ConfirmedDeployment(InventoryDeployment Identity, InventoryPlanGraph Graph);
    private ConfirmedDeployment? confirmed;
    internal ConfirmedDeployment? Confirmed => Volatile.Read(ref confirmed);
    internal InventoryDeployment? Applied => Confirmed?.Identity;

    // Invalidation can race the operation gate on connection loss. A late acknowledgement
    // cannot publish a deployment after its generation has been invalidated.
    internal long BeginDeployment()
    {
        lock (deploymentGate)
        {
            Volatile.Write(ref confirmed, null);
            return ++deploymentGeneration;
        }
    }

    internal long BeginSettingsDeployment(long expectedGeneration)
    {
        lock (deploymentGate)
        {
            if (expectedGeneration != deploymentGeneration || scopedAuthority is not null)
            {
                throw new InvalidOperationException("Inventory authority changed during deployment preflight.");
            }
            Volatile.Write(ref confirmed, null);
            return ++deploymentGeneration;
        }
    }

    internal void InvalidateDeployment() => BeginDeployment();

    internal bool TryInvalidateConfirmed(ConfirmedDeployment expected)
    {
        lock (deploymentGate)
        {
            if (!ReferenceEquals(confirmed, expected))
            {
                return false;
            }
            Volatile.Write(ref confirmed, null);
            ++deploymentGeneration;
            return true;
        }
    }

    internal bool MatchesObservedDefinition(ConfirmedDeployment claim,
        IReadOnlyList<ILlrpParameter> ros, IReadOnlyList<ILlrpParameter> accesses, LlrpCodecRegistry registry)
    {
        var protocol = adapter();
        var graph = claim.Graph;
        var ro = ros.SingleOrDefault(item => protocol.GetRoSpecId(item) == graph.RoSpecId);
        var access = graph.AccessSpecId is uint id
            ? accesses.SingleOrDefault(item => protocol.GetAccessSpecId(item) == id)
            : null;
        return ro is not null && graph.MatchesDefinition(ro, access, protocol.Version, registry) &&
            ReferenceEquals(Confirmed, claim);
    }

    internal void ResetConnectionAuthority()
    {
        lock (deploymentGate)
        {
            Volatile.Write(ref confirmed, null);
            Volatile.Write(ref scopedAuthority, null);
            ++deploymentGeneration;
        }
    }

    internal void ConfirmDeployment(long generation, InventoryDeployment deployment, InventoryPlanGraph graph)
    {
        lock (deploymentGate)
        {
            if (generation != deploymentGeneration ||
                (deployment.IsCallerAuthored
                    ? scopedAuthority is null || scopedAuthority.RoSpecId != deployment.RoSpecId ||
                        scopedAuthority.AccessSpecId != deployment.AccessSpecId
                    : scopedAuthority is not null))
            {
                throw new InvalidOperationException("Resource authority changed during deployment.");
            }
            Volatile.Write(ref confirmed, new ConfirmedDeployment(deployment, graph));
        }
    }

    // Identity and policy travel together; this lease survives report-session
    // replacement and uncertain deployment outcomes, but never a connection reset.
    internal sealed record PlanAuthority(uint RoSpecId, uint? AccessSpecId, InventoryResourceLifetime Lifetime);
    private PlanAuthority? scopedAuthority;
    internal PlanAuthority? ScopedAuthority => Volatile.Read(ref scopedAuthority);

    internal long CurrentGeneration
    {
        get
        {
            lock (deploymentGate)
            {
                return deploymentGeneration;
            }
        }
    }

    internal void EnsureUnclaimed()
    {
        if (ScopedAuthority is not null)
        {
            throw new InvalidOperationException("A scoped plan holds or has uncertain resource authority. Stop it or explicitly release it.");
        }
    }

    internal (PlanAuthority Authority, long Generation) BeginScopedDeployment(long expectedGeneration,
        uint roSpecId, uint? accessSpecId, InventoryResourceLifetime lifetime)
    {
        lock (deploymentGate)
        {
            if (expectedGeneration != deploymentGeneration || scopedAuthority is not null)
            {
                throw new InvalidOperationException("Plan authority changed during deployment preflight.");
            }
            var authority = new PlanAuthority(roSpecId, accessSpecId, lifetime);
            Volatile.Write(ref confirmed, null);
            Volatile.Write(ref scopedAuthority, authority);
            return (authority, ++deploymentGeneration);
        }
    }

    internal bool ReleaseScoped(PlanAuthority expected)
    {
        lock (deploymentGate)
        {
            if (!ReferenceEquals(scopedAuthority, expected))
            {
                return false;
            }
            Volatile.Write(ref confirmed, null);
            Volatile.Write(ref scopedAuthority, null);
            ++deploymentGeneration;
            return true;
        }
    }

    internal bool IsCurrentGeneration(long generation)
    {
        lock (deploymentGate)
        {
            return generation == deploymentGeneration;
        }
    }

    internal async Task<InventoryRuntimeState> VerifyDefinitionAsync(InventoryDeployment expected, LlrpCodecRegistry registry,
        bool requireDisabled, bool requireExclusive, CancellationToken cancellationToken)
    {
        var claim = Confirmed;
        if (!ReferenceEquals(claim?.Identity, expected))
        {
            throw new InvalidOperationException("No matching confirmed deployment.");
        }

        var graph = claim!.Graph;
        var protocol = adapter();
        var ros = await roSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false);
        var accesses = await accessSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false);
        var ro = ros.SingleOrDefault(item => protocol.GetRoSpecId(item) == graph.RoSpecId);
        var access = graph.AccessSpecId is uint id
            ? accesses.SingleOrDefault(item => protocol.GetAccessSpecId(item) == id)
            : null;

        // State fields are the only normalized fields; definition drift is not ownership.
        if (ro is null || !graph.MatchesDefinition(ro, access, protocol.Version, registry) ||
            (requireDisabled && (protocol.GetRoSpecRuntimeState(ro) != InventoryRuntimeState.Disabled ||
                (access is not null && InventoryPlanGraph.AccessMetadata(access).State != 0))) ||
            (requireExclusive && (ros.Count != 1 || accesses.Count != (graph.AccessSpecId.HasValue ? 1 : 0))) ||
            !ReferenceEquals(Confirmed, claim))
        {
            throw new InvalidOperationException("The device graph differs from the confirmed deployment.");
        }
        return protocol.GetRoSpecRuntimeState(ro);
    }

    internal sealed class Deployment(InventoryPlanGraph graph)
    {
        internal InventoryPlanGraph Graph { get; } = graph;
        internal bool RoAdded { get; set; }
        internal bool RoEnabled { get; set; }
        internal bool AccessAdded { get; set; }
        internal bool AccessEnabled { get; set; }
    }

    internal async Task DeployAsync(Deployment deployment, bool enable, bool explicitStart,
        Action? beforeStart, CancellationToken cancellationToken)
    {
        var graph = deployment.Graph;
        await roSpecs.AddCoreAsync(graph.RoSpec, cancellationToken).ConfigureAwait(false);
        deployment.RoAdded = true;
        if (graph.AccessSpec is { } access)
        {
            await accessSpecs.AddCoreAsync(access, cancellationToken).ConfigureAwait(false);
            deployment.AccessAdded = true;
        }
        if (enable)
        {
            await EnableAsync(graph.RoSpecId, graph.AccessSpecId, explicitStart, beforeStart,
                deployment, cancellationToken).ConfigureAwait(false);
        }
    }

    internal async Task EnableAsync(uint roSpecId, uint? accessSpecId, bool explicitStart,
        Action? beforeStart, Deployment? deployment, CancellationToken cancellationToken)
    {
        await roSpecs.EnableCoreAsync(roSpecId, cancellationToken).ConfigureAwait(false);
        if (deployment is not null)
        {
            deployment.RoEnabled = true;
        }
        if (accessSpecId is uint accessId)
        {
            await accessSpecs.EnableCoreAsync(accessId, cancellationToken).ConfigureAwait(false);
            if (deployment is not null)
            {
                deployment.AccessEnabled = true;
            }
        }
        if (explicitStart)
        {
            beforeStart?.Invoke();
            await roSpecs.StartCoreAsync(roSpecId, cancellationToken).ConfigureAwait(false);
        }
    }


    // A lost DISABLE response is ambiguous: query actual state before restoring.
    internal async Task RestoreAttachedDataAsync(InventoryDeployment expected, LlrpCodecRegistry registry,
        CancellationToken cancellationToken)
    {
        var claim = Confirmed;
        if (!ReferenceEquals(claim?.Identity, expected) || expected.AccessSpecId is not uint id)
        {
            throw new InvalidOperationException("No confirmed AttachedData deployment is available to restore.");
        }
        var protocol = adapter();
        var current = (await accessSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false))
            .SingleOrDefault(item => protocol.GetAccessSpecId(item) == id);
        if (current is null || !claim!.Graph.MatchesAccessDefinition(current, protocol.Version, registry) ||
            !ReferenceEquals(Confirmed, claim))
        {
            throw new InvalidOperationException("AttachedData definition or authority changed before restoration.");
        }
        if (InventoryPlanGraph.AccessMetadata(current).State == 0)
        {
            await accessSpecs.EnableCoreAsync(id, cancellationToken).ConfigureAwait(false);
        }
        if (!ReferenceEquals(Confirmed, claim))
        {
            throw new InvalidOperationException("AttachedData authority changed during restoration.");
        }
    }

    internal async Task RemoveTemporaryAccessAsync(InventoryDeployment expected, ILlrpParameter definition,
        LlrpCodecRegistry registry, CancellationToken cancellationToken)
    {
        var protocol = adapter();
        var id = protocol.GetAccessSpecId(definition);
        var current = (await accessSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false))
            .SingleOrDefault(item => protocol.GetAccessSpecId(item) == id);
        if (!ReferenceEquals(Applied, expected))
        {
            throw new InvalidOperationException("Inventory authority changed before temporary AccessSpec cleanup.");
        }
        if (current is null)
        {
            return; // A finite AccessSpec may already have been deleted by the reader.
        }
        if (!InventoryPlanGraph.MatchesAccessDefinitions(definition, current, protocol.Version, registry))
        {
            throw new InvalidOperationException("Temporary AccessSpec definition changed; refusing deletion.");
        }
        if (InventoryPlanGraph.AccessMetadata(current).State != 0)
        {
            await accessSpecs.DisableCoreAsync(id, cancellationToken).ConfigureAwait(false);
        }
        await accessSpecs.DeleteCoreAsync(id, cancellationToken).ConfigureAwait(false);
    }

    internal async Task DisableGraphAsync(uint roSpecId, uint? accessSpecId, bool roAdded, bool accessAdded,
        CancellationToken cancellationToken)
    {
        var protocol = adapter();
        if (roAdded)
        {
            var ro = (await roSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false))
                .SingleOrDefault(item => protocol.GetRoSpecId(item) == roSpecId);
            if (ro is not null)
            {
                var state = protocol.GetRoSpecRuntimeState(ro);
                if (state == InventoryRuntimeState.Running)
                {
                    await roSpecs.StopCoreAsync(roSpecId, cancellationToken).ConfigureAwait(false);
                }

                if (state != InventoryRuntimeState.Disabled)
                {
                    await roSpecs.DisableCoreAsync(roSpecId, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        if (accessAdded && accessSpecId is uint accessId)
        {
            var access = (await accessSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false))
                .SingleOrDefault(item => protocol.GetAccessSpecId(item) == accessId);
            if (access is not null)
            {
                if (InventoryPlanGraph.AccessMetadata(access).State != 0)
                {
                    await accessSpecs.DisableCoreAsync(accessId, cancellationToken).ConfigureAwait(false);
                }

            }
        }
    }

    internal async Task RemoveGraphAsync(uint roSpecId, uint? accessSpecId, bool roAdded, bool accessAdded,
        CancellationToken cancellationToken)
    {
        await DisableGraphAsync(roSpecId, accessSpecId, roAdded, accessAdded, cancellationToken).ConfigureAwait(false);
        var protocol = adapter();
        if (accessAdded && accessSpecId is uint accessId)
        {
            var remaining = await accessSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false);
            if (remaining.Any(item => protocol.GetAccessSpecId(item) == accessId))
            {
                await accessSpecs.DeleteCoreAsync(accessId, cancellationToken).ConfigureAwait(false);
            }
        }
        if (roAdded)
        {
            var remaining = await roSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false);
            if (remaining.Any(item => protocol.GetRoSpecId(item) == roSpecId))
            {
                await roSpecs.DeleteCoreAsync(roSpecId, cancellationToken).ConfigureAwait(false);
            }
        }
    }

}
