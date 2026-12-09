namespace LlrpSdk;

/// <summary>
/// Owns the active report session independently of deployed resource ownership.
/// Reader commands serialize creation; protocol events and disconnect may complete
/// a session concurrently, so completion must be identity-aware.
/// </summary>
internal sealed class InventoryController(LlrpReader reader, int reportCapacity)
{
    private InventorySession? active;

    // Report outlet arbitration shares this boundary with session publication.
    // No application callbacks are invoked while this gate is held.
    internal object DeliveryGate { get; } = new();
    internal event Action? SessionActivated;
    internal event Action<InventorySession>? SessionEnded;

    internal InventorySession? Active => Volatile.Read(ref active);

    internal InventorySession Create(InventorySettings? settings, uint roSpecId, IReadOnlyList<uint>? accessSpecIds,
        InventoryRuntimeState state, InventorySessionMode mode = InventorySessionMode.Managed, byte[]? attachedRoDefinition = null) =>
        new(reader, settings, roSpecId, accessSpecIds, state, reportCapacity, mode)
        {
            AttachedRoDefinition = attachedRoDefinition,
        };

    internal void Activate(InventorySession session)
    {
        lock (DeliveryGate)
        {
            if (session.IsCompleted || Active is not null)
            {
                throw new InvalidOperationException("An active inventory session already exists or the session has ended.");
            }
            SessionActivated?.Invoke();
            Volatile.Write(ref active, session);
        }
    }

    internal bool IsCurrent(InventorySession session) => ReferenceEquals(Active, session);

    internal bool Complete(InventorySession expected, InventoryRuntimeState state = InventoryRuntimeState.Disabled)
    {
        lock (DeliveryGate)
        {
            if (!IsCurrent(expected))
            {
                return false;
            }
            Volatile.Write(ref active, null);
            expected.Complete(state);
            SessionEnded?.Invoke(expected);
            return true;
        }
    }

    internal void CompleteCurrent()
    {
        lock (DeliveryGate)
        {
            if (Active is { } session)
            {
                Complete(session);
            }
        }
    }
}
