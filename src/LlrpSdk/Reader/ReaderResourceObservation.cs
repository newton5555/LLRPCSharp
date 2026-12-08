namespace LlrpSdk;

/// <summary>A point-in-time view of the last resource query and its SDK-known freshness.</summary>
/// <remarks>Synchronized does not imply an exclusive device lock or rule out external changes.</remarks>
public sealed record ReaderResourceObservation(ReaderObservedState State, ReaderResourceSnapshot? Snapshot);
