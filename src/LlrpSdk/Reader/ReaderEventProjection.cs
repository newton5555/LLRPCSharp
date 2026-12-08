namespace LlrpSdk;

/// <summary>
/// Version-independent projection of one reader event notification produced by a version-specific projector.
/// The facade publishes each projection through the matching public event without knowing wire types.
/// </summary>
internal abstract record ReaderEventProjection;

internal enum RoSpecExecutionEventKind
{
    Started,
    Ended,
    Preempted,
}

// An execution notification is not a GET_ROSPECS response. Ending an
// execution normally leaves the spec enabled/inactive, not disabled.
internal sealed record ManagedRoSpecEventProjection(
    uint? RoSpecId,
    RoSpecExecutionEventKind? Kind,
    uint? PreemptingRoSpecId) : ReaderEventProjection
{
    internal bool ExecutionEnded => Kind is RoSpecExecutionEventKind.Ended or RoSpecExecutionEventKind.Preempted;
    internal InventoryRuntimeState? State => Kind switch
    {
        RoSpecExecutionEventKind.Started => InventoryRuntimeState.Running,
        RoSpecExecutionEventKind.Ended or RoSpecExecutionEventKind.Preempted => InventoryRuntimeState.Enabled,
        _ => null,
    };
}

internal sealed record GpiChangedEventProjection(
    ushort PortNumber,
    bool State) : ReaderEventProjection;

internal sealed record AntennaChangedEventProjection(
    ushort AntennaId,
    bool IsConnected) : ReaderEventProjection;

internal sealed record ReportBufferOverflowEventProjection : ReaderEventProjection;

internal sealed record ReportBufferWarningEventProjection(
    byte PercentageFull) : ReaderEventProjection;

internal sealed record ReaderExceptionEventProjection(
    string Message,
    uint? RoSpecId,
    ushort? SpecIndex,
    ushort? InventoryParameterSpecId,
    ushort? AntennaId,
    uint? AccessSpecId,
    ushort? OpSpecId) : ReaderEventProjection;
