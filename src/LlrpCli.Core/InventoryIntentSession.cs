using LlrpSdk;
using LlrpCli.Commands;

namespace LlrpCli;

internal sealed record InventoryIntentSnapshot(
    IReadOnlyList<ushort> AntennaIds, byte Session, ushort TagPopulationEstimate,
    ushort ModeIndex, ushort Tari, ushort ReportEveryNTags, byte Priority,
    InventoryParameterSnapshot[] AdvancedParameters, InventoryBasicParameterSnapshot[] BasicParameters,
    IReadOnlyList<InventoryAntennaConfiguration> AntennaConfigurations, InventoryFilterSnapshot[] Filters,
    InventorySingulationSnapshot? StateAwareSingulation, InventoryCollectionMetadata CollectionMetadata)
{
    public static InventoryIntentSnapshot Capture(InventorySettings settings, LlrpReader? reader = null) =>
        new(settings.AntennaIds, settings.Session, settings.TagPopulationEstimate,
            settings.ModeIndex, settings.Tari, settings.ReportEveryNTags, settings.Priority,
            InventoryAdvancedParameters.Capture(settings, reader), InventoryBasicParameters.Capture(settings, reader?.Capabilities),
            settings.AntennaConfigurations, InventoryCollectionParameters.CaptureFilters(settings),
            InventoryCollectionParameters.CaptureSingulation(settings), InventoryCollectionParameters.CaptureMetadata(reader?.Capabilities));
}

/// <summary>One connection-scoped ordinary inventory intent. Never owns a caller-authored Plan.</summary>
internal sealed class InventoryIntentSession
{
    private InventorySettings? current;
    private InventoryDeployment? deployment;
    public bool HasPendingChanges { get; private set; }

    public static async Task<InventorySettings> ResolveAsync(LlrpReader reader, InventorySettings? local, CancellationToken token) =>
        local ?? reader.AppliedInventory?.SourceSettings ?? reader.DesiredSettings?.Inventory
            ?? (await reader.GetDefaultSettingsAsync(token)).Settings.Inventory
            ?? throw new CliUsageException("No Inventory intent available.");

    public async Task<InventorySettings> GetAsync(LlrpReader reader, CancellationToken token) =>
        current ??= await ResolveAsync(reader, null, token);

    public static async Task<(InventorySettings Intent, SettingsValidationResult Validation)> PatchAsync(
        LlrpReader reader, InventorySettings source, Func<InventorySettings, InventorySettings> patch, CancellationToken token)
    {
        var next = patch(source);
        return (next, await reader.ValidateInventoryAsync(next, token));
    }

    public async Task<SettingsValidationResult> SetAsync(LlrpReader reader, string[] args, CancellationToken token)
    {
        var patch = InventoryAdvancedParameters.Parse(args, reader);
        var (next, validation) = await PatchAsync(reader, await GetAsync(reader, token), patch, token);
        validation.ThrowIfInvalid();
        current = next;
        HasPendingChanges = true;
        return validation;
    }

    public async Task<SettingsValidationResult> ValidateAsync(LlrpReader reader, CancellationToken token) =>
        await reader.ValidateInventoryAsync(await GetAsync(reader, token), token);

    private static async Task EnsureIdleAsync(LlrpReader reader, CancellationToken token)
    {
        await reader.ObserveResourcesAsync(token);
        if (reader.OperationState != ReaderOperationState.Idle)
        {
            throw new InvalidOperationException("Stop inventory before deploying or starting another run.");
        }
        if (reader.AppliedInventory is { IsCallerAuthored: true })
        {
            throw new InvalidOperationException("Clear or release the caller-authored Plan first.");
        }
    }

    public async Task<SettingsValidationResult> PrepareAsync(LlrpReader reader, CancellationToken token)
    {
        await EnsureIdleAsync(reader, token);
        var intent = await GetAsync(reader, token);
        var validation = await reader.ValidateInventoryAsync(intent, token);
        validation.ThrowIfInvalid();
        deployment = null;
        await reader.PrepareInventoryAsync(intent, ResourceTakeoverPolicy.PreserveForeign, token);
        deployment = reader.AppliedInventory;
        HasPendingChanges = false;
        return validation;
    }

    // Restart is only allowed for the ordinary graph previously confirmed by this intent session.
    // Validate before stopping; a failed start after a successful stop is not retried automatically.
    public async Task ValidateRestartAsync(LlrpReader reader, InventorySession? active, CancellationToken token)
    {
        await reader.ObserveResourcesAsync(token);
        if (deployment is null || reader.AppliedInventory is not { IsCallerAuthored: false } applied ||
            applied != deployment)
        {
            throw new InvalidOperationException("No confirmed ordinary inventory owned by this session to restart.");
        }
        if (active is not null && (active.Mode != InventorySessionMode.Managed ||
            active.Settings is null || active.RoSpecId != applied.RoSpecId))
        {
            throw new InvalidOperationException("Cannot restart an inventory session that is not owned ordinary inventory.");
        }
        if (reader.OperationState != ReaderOperationState.Idle &&
            (reader.OperationState != ReaderOperationState.Inventorying || active is null || active.IsCompleted))
        {
            throw new InvalidOperationException("Cannot restart without an owned active inventory session.");
        }
        (await ValidateAsync(reader, token)).ThrowIfInvalid();
    }

    public async Task<InventorySession> StartAsync(LlrpReader reader, CancellationToken token) =>
        (await StartWithValidationAsync(reader, token)).Session;

    public async Task<(InventorySession Session, SettingsValidationResult Validation)> StartWithValidationAsync(
        LlrpReader reader, CancellationToken token)
    {
        await EnsureIdleAsync(reader, token);
        var intent = await GetAsync(reader, token);
        var validation = await reader.ValidateInventoryAsync(intent, token);
        validation.ThrowIfInvalid();
        // A confirmed ordinary deployment may be reused only when this session has
        // not edited its intent and the exact local deployment claim still matches.
        bool reuse = !HasPendingChanges && deployment is not null &&
            reader.AppliedInventory is { IsCallerAuthored: false } applied && applied == deployment;
        deployment = null;
        var session = reuse
            ? await reader.StartPreparedInventoryAsync(token)
            : await reader.StartInventoryAsync(intent, ResourceTakeoverPolicy.PreserveForeign, token);
        deployment = reader.AppliedInventory;
        HasPendingChanges = false;
        return (session, validation);
    }

    public async Task<SettingsValidationResult> LoadAsync(LlrpReader reader, string path, CancellationToken token)
    {
        var next = ManagedSettingsWorkflow.Load(reader, path).Inventory
            ?? throw new CliUsageException("Inventory source must contain Inventory intent.");
        var validation = await reader.ValidateInventoryAsync(next, token);
        validation.ThrowIfInvalid();
        current = next;
        HasPendingChanges = true;
        return validation;
    }

    public async Task SaveAsync(LlrpReader reader, string path, CancellationToken token)
    {
        var settings = await GetAsync(reader, token);
        token.ThrowIfCancellationRequested();
        ManagedSettingsWorkflow.Save(reader, path, new ReaderSettings { Inventory = settings });
    }

    public async Task<SettingsValidationResult> ResetToDefaultsAsync(LlrpReader reader, CancellationToken token)
    {
        var defaults = (await reader.GetDefaultSettingsAsync(token)).Settings.Inventory
            ?? throw new CliUsageException("No default Inventory intent available.");
        var validation = await reader.ValidateInventoryAsync(defaults, token);
        validation.ThrowIfInvalid();
        current = defaults;
        HasPendingChanges = true;
        return validation;
    }

    public async Task ClearAsync(LlrpReader reader, CancellationToken token)
    {
        // Preserve the local intent even when the SDK clears its desired settings.
        await GetAsync(reader, token);
        deployment = null;
        await reader.ClearInventorySettingsAsync(token);
        HasPendingChanges = true;
    }

    public async Task<InventoryStatusSnapshot> GetStatusAsync(
        LlrpReader reader, InventorySession? session, bool refresh, CancellationToken token)
    {
        if (refresh)
        {
            await reader.ObserveResourcesAsync(token);
        }
        var status = ReaderStatusSnapshot.Capture(reader, reader.Options.Host, reader.Options.Port);
        var applied = reader.AppliedInventory;
        var observed = reader.ResourceObservation;
        return new(status, current is null ? null : InventoryIntentSnapshot.Capture(current, reader),
            applied?.SourceSettings is { } settings ? InventoryIntentSnapshot.Capture(settings, reader) : null,
            HasPendingChanges, applied?.IsCallerAuthored,
            observed.State == ReaderObservedState.Synchronized
                ? observed.Snapshot?.ManagedRoSpecState?.ToString() : null,
            session?.State.ToString(), session?.IsCompleted, session?.DroppedReportCount, session?.Mode.ToString(), session?.RoSpecId);
    }

    public void Reset()
    {
        current = null;
        deployment = null;
        HasPendingChanges = false;
    }
}
