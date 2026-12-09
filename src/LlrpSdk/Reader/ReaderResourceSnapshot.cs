using LlrpNet.Protocol.Parameters;

namespace LlrpSdk;

/// <summary>Point-in-time observation of standard resources. Flags describe confirmed local deployment claims at capture, not device-enforced ownership. A confirmed stopped deployment retains its claim.</summary>
public sealed record ReaderResourceSnapshot(
    IReadOnlyList<ILlrpParameter> RoSpecs,
    IReadOnlyList<ILlrpParameter> AccessSpecs,
    bool HasManagedInventory,
    bool HasForeignResources,
    DateTimeOffset CapturedAtUtc)
{
    /// <summary>Observed runtime state of the matching confirmed ROSpec, or null when none matches.</summary>
    public InventoryRuntimeState? ManagedRoSpecState { get; init; }

    /// <summary>Observed enablement by ID for every matching confirmed AccessSpec.</summary>
    public IReadOnlyDictionary<uint, bool> ManagedAccessSpecStates { get; init; } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<uint, bool>(new Dictionary<uint, bool>());

    /// <summary>Whether the confirmed ROSpec and AccessSpec have different enablement states.</summary>
    /// <remarks>This is a runtime observation, not definition drift or evidence of an unauthorized mutation.
    /// Inactive ROSpecs are enabled; caller-authored finite AccessSpecs may legitimately differ.</remarks>
    public bool HasManagedAccessStateMismatch =>
        ManagedRoSpecState is { } ro &&
        ManagedAccessSpecStates.Values.Any(enabled => enabled != (ro != InventoryRuntimeState.Disabled));

    /// <summary>Gets an empty snapshot suitable for callers that need a stable collection instance.</summary>
    public static ReaderResourceSnapshot Empty { get; } = new(
        Array.Empty<ILlrpParameter>(),
        Array.Empty<ILlrpParameter>(),
        HasManagedInventory: false,
        HasForeignResources: false,
        DateTimeOffset.MinValue);
}
