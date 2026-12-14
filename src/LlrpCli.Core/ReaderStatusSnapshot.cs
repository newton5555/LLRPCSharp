using LlrpSdk;

namespace LlrpCli;

/// <summary>Host-neutral projection of the current connected reader's known state.</summary>
internal sealed record ReaderStatusSnapshot(
    string Host, int Port, string ConnectionState, string ConnectionId,
    string NegotiatedVersion, string OperationState, string ResourceMode,
    string ObservedState, uint? AppliedRoSpecId, bool? AccessStateMismatch,
    bool? HasForeignResources, uint? ManufacturerId, uint? ModelId,
    string? Firmware, string[] ActiveExtensions)
{
    public static ReaderStatusSnapshot Capture(LlrpReader reader, string host, int port)
    {
        if (!reader.IsConnected)
        {
            throw new InvalidOperationException("Reader status requires a connected reader.");
        }

        var observed = reader.ResourceObservation;
        var runtime = reader.RuntimeState;
        return new(host, port, reader.ConnectionState.ToString(), reader.ConnectionId,
            reader.NegotiatedVersion.ToString(), runtime.Operation.ToString(), runtime.ResourceMode.ToString(),
            observed.State.ToString(), reader.AppliedInventory?.RoSpecId,
            observed.State == ReaderObservedState.Synchronized && observed.Snapshot is { HasManagedInventory: true } snapshot
                ? snapshot.HasManagedAccessStateMismatch : null,
            observed.HasForeignResources, reader.Identity?.ManufacturerId, reader.Identity?.ModelId,
            reader.Identity?.FirmwareVersion, reader.Extensions.Select(static ext => ext.Id).ToArray());
    }
}
