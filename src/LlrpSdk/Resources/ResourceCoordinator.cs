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
        return ro is not null && graph.MatchesDefinition(ro, accesses, protocol, registry) &&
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
                        !scopedAuthority.AccessSpecIds.SequenceEqual(deployment.AccessSpecIds)
                    : scopedAuthority is not null))
            {
                throw new InvalidOperationException("Resource authority changed during deployment.");
            }
            Volatile.Write(ref confirmed, new ConfirmedDeployment(deployment, graph));
        }
    }

    // Identity and policy travel together; this lease survives report-session
    // replacement and uncertain deployment outcomes, but never a connection reset.
    internal sealed record PlanAuthority(uint RoSpecId, IReadOnlyList<uint> AccessSpecIds, InventoryResourceLifetime Lifetime);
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
        if (ScopedAuthority is { } authority)
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.ScopedPlanAuthority,
                "A scoped plan holds or has uncertain resource authority. Stop it or explicitly release it.",
                [authority.RoSpecId], authority.AccessSpecIds);
        }
    }

    internal (PlanAuthority Authority, long Generation) BeginScopedDeployment(long expectedGeneration,
        uint roSpecId, IReadOnlyList<uint> accessSpecIds, InventoryResourceLifetime lifetime)
    {
        lock (deploymentGate)
        {
            if (expectedGeneration != deploymentGeneration || scopedAuthority is not null)
            {
                throw new InvalidOperationException("Plan authority changed during deployment preflight.");
            }
            var authority = new PlanAuthority(roSpecId, Array.AsReadOnly(accessSpecIds.ToArray()), lifetime);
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

    internal async Task<(InventoryRuntimeState State, bool HasOtherRoSpecs)> VerifyDefinitionAsync(InventoryDeployment expected, LlrpCodecRegistry registry,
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
        // State fields are the only normalized fields; definition drift is not ownership.
        if (!ReferenceEquals(Confirmed, claim))
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.AuthorityChanged,
                "Resource authority changed while verifying the graph.", [expected.RoSpecId], expected.AccessSpecIds);
        }
        if (ro is null || !graph.MatchesDefinition(ro, accesses, protocol, registry))
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.DefinitionChanged,
                "The device graph differs from the confirmed deployment.", [expected.RoSpecId], expected.AccessSpecIds);
        }
        if (requireDisabled && (protocol.GetRoSpecRuntimeState(ro) != InventoryRuntimeState.Disabled ||
            accesses.Any(item => graph.AccessSpecs.ContainsKey(protocol.GetAccessSpecId(item)) &&
                InventoryPlanGraph.AccessMetadata(item).State != 0)))
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.ResourceNotDisabled,
                "The confirmed graph is not fully disabled.", [expected.RoSpecId], expected.AccessSpecIds);
        }
        if (requireExclusive && (ros.Count != 1 || accesses.Count != graph.AccessSpecs.Count))
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.ForeignResources,
                "The confirmed graph requires an exclusive resource set.",
                ros.Select(protocol.GetRoSpecId).Where(id => id != expected.RoSpecId),
                accesses.Select(protocol.GetAccessSpecId).Where(id => !expected.AccessSpecIds.Contains(id)));
        }
        return (protocol.GetRoSpecRuntimeState(ro), ros.Count > 1);
    }

    internal sealed class Deployment(InventoryPlanGraph graph)
    {
        internal InventoryPlanGraph Graph { get; } = graph;
        internal bool RoAdded { get; set; }
        internal HashSet<uint> AddedAccessIds { get; } = [];
    }

    internal async Task DeployAsync(Deployment deployment, bool enable, bool explicitStart,
        Action? beforeStart, CancellationToken cancellationToken)
    {
        var graph = deployment.Graph;
        await roSpecs.AddCoreAsync(graph.RoSpec, cancellationToken).ConfigureAwait(false);
        deployment.RoAdded = true;
        foreach (var pair in graph.AccessSpecs)
        {
            await accessSpecs.AddCoreAsync(pair.Value, cancellationToken).ConfigureAwait(false);
            deployment.AddedAccessIds.Add(pair.Key);
        }
        if (enable)
        {
            await EnableAsync(graph.RoSpecId, graph.AccessSpecIds, explicitStart, beforeStart,
                deployment, cancellationToken).ConfigureAwait(false);
        }
    }

    internal async Task EnableAsync(uint roSpecId, IReadOnlyList<uint> accessSpecIds, bool explicitStart,
        Action? beforeStart, Deployment? deployment, CancellationToken cancellationToken,
        Func<CancellationToken, Task>? beforeStartAsync = null)
    {
        async Task EnableRoAsync()
        {
            await roSpecs.EnableCoreAsync(roSpecId, cancellationToken).ConfigureAwait(false);

        }

        // Explicit start can safely arm the ROSpec before the AccessSpec.
        // Automatic triggers may execute as soon as ENABLE_ROSPEC reaches the reader;
        // install access and report routing first.
        if (explicitStart)
        {
            await EnableRoAsync().ConfigureAwait(false);
        }
        foreach (uint accessId in accessSpecIds)
        {
            await accessSpecs.EnableCoreAsync(accessId, cancellationToken).ConfigureAwait(false);
        }
        if (beforeStartAsync is not null)
        {
            await beforeStartAsync(cancellationToken).ConfigureAwait(false);
        }
        beforeStart?.Invoke();
        if (explicitStart)
        {
            await roSpecs.StartCoreAsync(roSpecId, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await EnableRoAsync().ConfigureAwait(false);
        }
    }


    // A lost DISABLE response is ambiguous: query actual state before restoring.
    internal async Task RestoreSuspendedAccessAsync(InventoryDeployment expected, uint id, LlrpCodecRegistry registry,
        CancellationToken cancellationToken)
    {
        var claim = Confirmed;
        if (!ReferenceEquals(claim?.Identity, expected) || !expected.AccessSpecIds.Contains(id))
        {
            throw new InvalidOperationException("No matching confirmed AccessSpec is available to restore.");
        }
        var protocol = adapter();
        var current = (await accessSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false))
            .SingleOrDefault(item => protocol.GetAccessSpecId(item) == id);
        if (current is null || !claim!.Graph.MatchesAccessDefinition(current, protocol.Version, registry) ||
            !ReferenceEquals(Confirmed, claim))
        {
            throw new InvalidOperationException("AccessSpec definition or authority changed before restoration.");
        }
        if (InventoryPlanGraph.AccessMetadata(current).State == 0)
        {
            await accessSpecs.EnableCoreAsync(id, cancellationToken).ConfigureAwait(false);
        }
        if (!ReferenceEquals(Confirmed, claim))
        {
            throw new InvalidOperationException("AccessSpec authority changed during restoration.");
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
            current = (await accessSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false))
                .SingleOrDefault(item => protocol.GetAccessSpecId(item) == id);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (!ReferenceEquals(Applied, expected))
        {
            throw new InvalidOperationException("Inventory authority changed during temporary AccessSpec cleanup.");
        }
        if (current is null)
        {
            return;
        }
        if (!InventoryPlanGraph.MatchesAccessDefinitions(definition, current, protocol.Version, registry) ||
            InventoryPlanGraph.AccessMetadata(current).State != 0)
        {
            throw new InvalidOperationException("Temporary AccessSpec definition or state changed before deletion.");
        }
        await accessSpecs.DeleteCoreAsync(id, cancellationToken).ConfigureAwait(false);
    }

    // Carry the exact acknowledged graph and authority generation through every cleanup query.
    // A readback cannot make LLRP atomic, but a visible definition change must never be ignored.
    private (InventoryPlanGraph Graph, long Generation) CaptureCleanup(InventoryDeployment expected)
    {
        lock (deploymentGate)
        {
            if (!ReferenceEquals(confirmed?.Identity, expected))
            {
                throw new LlrpResourceConflictException(LlrpResourceConflictReason.AuthorityChanged,
                    "Inventory authority changed before cleanup.", [expected.RoSpecId], expected.AccessSpecIds);
            }
            return (confirmed!.Graph, deploymentGeneration);
        }
    }

    internal Task DisableGraphAsync(InventoryDeployment expected, LlrpCodecRegistry registry,
        CancellationToken cancellationToken)
    {
        var (graph, generation) = CaptureCleanup(expected);
        return DisableGraphAsync(graph, expected.AccessSpecIds, true, generation, registry, cancellationToken);
    }

    internal Task RemoveGraphAsync(InventoryDeployment expected, LlrpCodecRegistry registry,
        CancellationToken cancellationToken)
    {
        var (graph, generation) = CaptureCleanup(expected);
        return RemoveGraphAsync(graph, expected.AccessSpecIds, true, generation, registry, cancellationToken);
    }

    private void EnsureCleanupAuthority(InventoryPlanGraph graph, long generation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrentGeneration(generation))
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.AuthorityChanged,
                "Inventory authority changed during cleanup.", [graph.RoSpecId], graph.AccessSpecIds);
        }
    }

    private async Task<ILlrpParameter?> ObserveCleanupRoAsync(InventoryPlanGraph graph, long generation,
        LlrpCodecRegistry registry, CancellationToken cancellationToken)
    {
        EnsureCleanupAuthority(graph, generation, cancellationToken);
        var protocol = adapter();
        var ro = (await roSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false))
            .SingleOrDefault(item => protocol.GetRoSpecId(item) == graph.RoSpecId);
        EnsureCleanupAuthority(graph, generation, cancellationToken);
        if (ro is not null && !graph.MatchesRoDefinition(ro, protocol.Version, registry))
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.DefinitionChanged,
                "ROSpec definition changed during cleanup; refusing mutation.", [graph.RoSpecId]);
        }
        return ro;
    }

    private async Task<ILlrpParameter?> ObserveCleanupAccessAsync(InventoryPlanGraph graph, uint id, long generation,
        LlrpCodecRegistry registry, CancellationToken cancellationToken)
    {
        EnsureCleanupAuthority(graph, generation, cancellationToken);
        var protocol = adapter();
        var access = (await accessSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false))
            .SingleOrDefault(item => protocol.GetAccessSpecId(item) == id);
        EnsureCleanupAuthority(graph, generation, cancellationToken);
        if (access is not null && !graph.MatchesAccessDefinition(access, protocol.Version, registry))
        {
            throw new LlrpResourceConflictException(LlrpResourceConflictReason.DefinitionChanged,
                "AccessSpec definition changed during cleanup; refusing mutation.", accessSpecIds: [id]);
        }
        return access;
    }

    private async Task DisableGraphAsync(InventoryPlanGraph graph, IReadOnlyCollection<uint> accessSpecIds, bool roAdded,
        long generation, LlrpCodecRegistry registry, CancellationToken cancellationToken)
    {
        var protocol = adapter();
        if (roAdded)
        {
            var ro = await ObserveCleanupRoAsync(graph, generation, registry, cancellationToken).ConfigureAwait(false);
            if (ro is not null && protocol.GetRoSpecRuntimeState(ro) == InventoryRuntimeState.Running)
            {
                await roSpecs.StopCoreAsync(graph.RoSpecId, cancellationToken).ConfigureAwait(false);
                ro = await ObserveCleanupRoAsync(graph, generation, registry, cancellationToken).ConfigureAwait(false);
            }
            if (ro is not null && protocol.GetRoSpecRuntimeState(ro) != InventoryRuntimeState.Disabled)
            {
                await roSpecs.DisableCoreAsync(graph.RoSpecId, cancellationToken).ConfigureAwait(false);
            }
        }
        foreach (uint accessId in accessSpecIds)
        {
            var access = await ObserveCleanupAccessAsync(graph, accessId, generation, registry, cancellationToken).ConfigureAwait(false);
            if (access is not null && InventoryPlanGraph.AccessMetadata(access).State != 0)
            {
                await accessSpecs.DisableCoreAsync(accessId, cancellationToken).ConfigureAwait(false);
            }
        }
        EnsureCleanupAuthority(graph, generation, cancellationToken);
    }

    internal async Task RemoveGraphAsync(InventoryPlanGraph graph, IReadOnlyCollection<uint> accessSpecIds, bool roAdded,
        long generation, LlrpCodecRegistry registry, CancellationToken cancellationToken)
    {
        await DisableGraphAsync(graph, accessSpecIds, roAdded, generation, registry, cancellationToken).ConfigureAwait(false);
        await RemoveDisabledGraphAsync(graph, accessSpecIds, roAdded, generation, registry, cancellationToken).ConfigureAwait(false);
    }

    internal async Task RemoveDisabledGraphAsync(InventoryPlanGraph graph, IReadOnlyCollection<uint> accessSpecIds, bool roAdded,
        long generation, LlrpCodecRegistry registry, CancellationToken cancellationToken)
    {
        var protocol = adapter();
        foreach (uint accessId in accessSpecIds)
        {
            var access = await ObserveCleanupAccessAsync(graph, accessId, generation, registry, cancellationToken).ConfigureAwait(false);
            if (access is not null)
            {
                if (InventoryPlanGraph.AccessMetadata(access).State != 0)
                {
                    throw new LlrpResourceConflictException(LlrpResourceConflictReason.ResourceNotDisabled,
                        "AccessSpec became enabled before deletion.", accessSpecIds: [accessId]);
                }
                await accessSpecs.DeleteCoreAsync(accessId, cancellationToken).ConfigureAwait(false);
            }
        }
        if (roAdded)
        {
            var ro = await ObserveCleanupRoAsync(graph, generation, registry, cancellationToken).ConfigureAwait(false);
            if (ro is not null)
            {
                if (protocol.GetRoSpecRuntimeState(ro) != InventoryRuntimeState.Disabled)
                {
                    throw new LlrpResourceConflictException(LlrpResourceConflictReason.ResourceNotDisabled,
                        "ROSpec became enabled before deletion.", [graph.RoSpecId]);
                }
                // DELETE_ROSPEC may cascade to every AccessSpec targeting this ROSpec.
                // Even a matching, acknowledged ROSpec cannot authorize deletion of an
                // unacknowledged or foreign dependent. Preserve the disabled parent instead.
                var dependents = (await accessSpecs.GetAllCoreAsync(cancellationToken).ConfigureAwait(false))
                    .Where(item => InventoryPlanGraph.AccessMetadata(item).Target == graph.RoSpecId)
                    .Select(protocol.GetAccessSpecId).ToArray();
                EnsureCleanupAuthority(graph, generation, cancellationToken);
                if (dependents.Length != 0)
                {
                    throw new LlrpResourceConflictException(LlrpResourceConflictReason.ForeignResources,
                        "ROSpec deletion could remove remaining unclaimed AccessSpecs; refusing deletion.",
                        [graph.RoSpecId], dependents);
                }
                await roSpecs.DeleteCoreAsync(graph.RoSpecId, cancellationToken).ConfigureAwait(false);
            }
        }
        EnsureCleanupAuthority(graph, generation, cancellationToken);
    }
}
