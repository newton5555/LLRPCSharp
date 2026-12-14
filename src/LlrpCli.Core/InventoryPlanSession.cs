using LlrpCli.Commands;
using LlrpSdk;

namespace LlrpCli;

internal sealed record PlanDefinitionView(string ProtocolVersion, string RoSpecType, int AccessSpecCount,
    string RoSpecHex, string[] AccessSpecHex);
internal sealed record PlanSessionView(PlanDefinitionView? Definition, string? Lifetime,
    bool ConfirmedDeployment, uint? AppliedRoSpecId, string OperationState, string Authority);

/// <summary>One local version-specific definition, scoped to the connection. Never restores it on reconnect.</summary>
internal sealed class InventoryPlanSession
{
    private InventoryPlan? definition;
    private string? connectionId;
    private InventoryResourceLifetime? lifetime;
    private InventoryDeployment? deployed;
    private bool needsReview;
    public bool HasDefinition => definition is not null;
    public bool NeedsReview => needsReview;

    public static Task<InventoryPlan> CompileFileAsync(LlrpReader reader, string file, CancellationToken token) =>
        reader.CompileInventoryPlanAsync(ManagedSettingsWorkflow.Load(reader, file).Inventory
            ?? throw new CliUsageException("Plan source must contain Inventory intent."), token);

    public static Task<InventorySession> StartDefinitionAsync(LlrpReader reader, InventoryPlan plan,
        InventoryResourceLifetime lifetime, CancellationToken token) =>
        reader.StartInventoryPlanAsync(plan, lifetime, token);

    public static async Task StopDefinitionAsync(LlrpReader reader, CancellationToken token)
    {
        if (reader.AppliedInventory is not { IsCallerAuthored: true })
        {
            throw new CliUsageException("No confirmed Plan deployment to stop.");
        }
        await reader.StopInventoryAsync(token);
    }
    public static Task ReleaseDefinitionAsync(LlrpReader reader, CancellationToken token)
    {
        if (reader.OperationState != ReaderOperationState.Idle)
        {
            throw new CliUsageException("Stop the Plan before releasing local authority.");
        }
        return reader.ReleaseInventoryPlanAsync(token);
    }
    public static Task ClearDefinitionAsync(LlrpReader reader, CancellationToken token)
    {
        if (reader.OperationState != ReaderOperationState.Idle)
        {
            throw new CliUsageException("Stop inventory before clearing the Plan.");
        }
        return reader.ClearInventoryPlanAsync(token);
    }

    public void Reset()
    {
        needsReview = false;
        definition = null;
        connectionId = null;
        lifetime = null;
        deployed = null;
    }

    private void EnsureConnection(LlrpReader reader)
    {
        if (!reader.IsConnected || (connectionId is not null && connectionId != reader.ConnectionId))
        {
            throw new InvalidOperationException("Plan belongs to a different or disconnected reader. Explicitly reconnect and compile again.");
        }
    }
    private InventoryPlan RequireDefinition(LlrpReader reader)
    {
        EnsureConnection(reader);
        return definition ?? throw new CliUsageException("No compiled Plan. Run 'plan compile' first.");
    }
    private void EnsureReplaceAllowed(LlrpReader reader, bool replace)
    {
        EnsureConnection(reader);
        if (needsReview || deployed is not null || reader.AppliedInventory is { IsCallerAuthored: true })
        {
            throw new InvalidOperationException("Clear or release the deployed Plan before replacing its definition.");
        }
        if (definition is not null && !replace)
        {
            throw new CliUsageException("A local Plan already exists. Use --replace to replace it explicitly.");
        }
    }

    private void SetDefinition(LlrpReader reader, InventoryPlan next, CancellationToken token)
    {
        // Store only a locally validated, codec-snapshotted definition.
        var copy = PlanFileCodec.Decode(reader, PlanFileCodec.Encode(reader, next));
        token.ThrowIfCancellationRequested();
        definition = copy;
        connectionId = reader.ConnectionId;
    }

    public async Task CompileAsync(LlrpReader reader, InventorySettings source, bool replace, CancellationToken token)
    {
        EnsureReplaceAllowed(reader, replace);
        SetDefinition(reader, await reader.CompileInventoryPlanAsync(source, token), token);
    }

    public void Import(LlrpReader reader, string path, bool replace, CancellationToken token)
    {
        EnsureReplaceAllowed(reader, replace);
        SetDefinition(reader, PlanFileCodec.Load(reader, path), token);
    }

    public void Export(LlrpReader reader, string path, bool overwrite, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        PlanFileCodec.Save(reader, RequireDefinition(reader), path, overwrite);
    }

    public void Validate(LlrpReader reader)
    {
        var current = RequireDefinition(reader);
        _ = PlanFileCodec.Decode(reader, PlanFileCodec.Encode(reader, current));
    }
    public PlanTreeView Tree(LlrpReader reader, string? path) =>
        PlanParameterTree.Project(RequireDefinition(reader), path);

    public void SetField(LlrpReader reader, string path, string value, CancellationToken token)
    {
        EnsureReplaceAllowed(reader, true);
        SetDefinition(reader, PlanParameterTree.SetScalar(RequireDefinition(reader), path, value), token);
    }

    public void Edit(LlrpReader reader, string[] args, CancellationToken token)
    {
        EnsureReplaceAllowed(reader, true);
        SetDefinition(reader, PlanParameterTree.Edit(reader, RequireDefinition(reader), args), token);
    }

    public PlanSessionView Show(LlrpReader reader)
    {
        EnsureConnection(reader);
        var plan = definition;
        PlanDefinitionView? view = plan is null ? null : new(
            plan.ProtocolVersion.ToString(), plan.RoSpec.GetType().Name, plan.AccessSpecs.Count,
            Convert.ToHexString(reader.Registry.EncodeParameter(plan.ProtocolVersion, plan.RoSpec)),
            plan.AccessSpecs.Select(p => Convert.ToHexString(reader.Registry.EncodeParameter(plan.ProtocolVersion, p))).ToArray());
        var claim = reader.AppliedInventory;
        bool confirmed = !needsReview && deployed is not null && ReferenceEquals(deployed, claim);
        string authority = needsReview || deployed is not null && !confirmed ? "review_required" : confirmed ? "confirmed" : "none";
        return new(view, lifetime?.ToString(), confirmed, confirmed ? claim!.RoSpecId : null, reader.OperationState.ToString(), authority);
    }

    public async Task<InventorySession> StartAsync(LlrpReader reader, InventoryResourceLifetime requested, CancellationToken token)
    {
        var plan = RequireDefinition(reader);
        if (needsReview)
        {
            throw new InvalidOperationException("Previous Plan transition is unconfirmed. Inspect resources and explicitly release before another start.");
        }
        if (reader.OperationState != ReaderOperationState.Idle)
        {
            throw new InvalidOperationException("Stop the current inventory before starting the Plan.");
        }
        InventorySession session;
        if (deployed is not null)
        {
            if (!ReferenceEquals(deployed, reader.AppliedInventory) || lifetime != InventoryResourceLifetime.RetainOnStop)
            {
                throw new InvalidOperationException("Plan authority is uncertain. Inspect and explicitly release before another start.");
            }
            if (requested != lifetime)
            {
                throw new CliUsageException("Retained Plan requires plan start --retain; clear or release first to change lifetime.");
            }
            session = await TransitionAsync(() => reader.StartPreparedInventoryAsync(token));
        }
        else
        {
            if (reader.AppliedInventory is { IsCallerAuthored: true })
            {
                throw new InvalidOperationException("A different caller-authored Plan is already deployed.");
            }
            session = await TransitionAsync(() => StartDefinitionAsync(reader, plan, requested, token));
        }
        deployed = reader.AppliedInventory;
        lifetime = requested;
        return session;
    }
    private async Task<T> TransitionAsync<T>(Func<Task<T>> transition)
    {
        try
        {
            return await transition();
        }
        catch
        {
            // Even an acknowledged failure can follow partial graph mutation or uncertain cleanup.
            // Do not infer ownership from the absence of AppliedInventory.
            needsReview = true;
            throw;
        }
    }

    public async Task StopAsync(LlrpReader reader, CancellationToken token)
    {
        RequireDefinition(reader);
        if (deployed is null || !ReferenceEquals(deployed, reader.AppliedInventory))
        {
            throw new InvalidOperationException("No confirmed Plan owned by this session to stop.");
        }
        if (needsReview)
        {
            throw new InvalidOperationException("Previous Plan transition is unconfirmed. Inspect resources before recovery.");
        }
        await TransitionAsync(async () => { await StopDefinitionAsync(reader, token); return true; });
        if (lifetime == InventoryResourceLifetime.RemoveOnStop)
        {
            deployed = null;
            lifetime = null;
        }
    }
    public async Task ReleaseAsync(LlrpReader reader, CancellationToken token)
    {
        RequireDefinition(reader);
        await ReleaseDefinitionAsync(reader, token);
        needsReview = false;
        deployed = null;
        lifetime = null;
    }
    public async Task ClearAsync(LlrpReader reader, CancellationToken token)
    {
        RequireDefinition(reader);
        if (needsReview)
        {
            throw new InvalidOperationException("Previous Plan transition is unconfirmed. Explicitly release before clearing the local definition.");
        }
        await TransitionAsync(async () => { await ClearDefinitionAsync(reader, token); return true; });
        Reset();
    }
}
