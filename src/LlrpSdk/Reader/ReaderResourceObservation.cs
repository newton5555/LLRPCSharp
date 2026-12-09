namespace LlrpSdk;

/// <summary>A point-in-time view of the last resource query and its SDK-known freshness.</summary>
/// <remarks>Synchronized does not imply an exclusive device lock or rule out external changes.</remarks>
public sealed record ReaderResourceObservation(ReaderObservedState State, ReaderResourceSnapshot? Snapshot)
{
    /// <summary>Foreign-resource presence at a synchronized observation, or null when unknown or stale.</summary>
    /// <remarks>Historical facts remain available on Snapshot even when they are stale.</remarks>
    public bool? HasForeignResources =>
        State == ReaderObservedState.Synchronized ? Snapshot?.HasForeignResources : null;
}
