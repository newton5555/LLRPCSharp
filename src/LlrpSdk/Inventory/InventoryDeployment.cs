using LlrpNet.Core.Protocol;

namespace LlrpSdk;

/// <summary>
/// Identifies a resource graph whose deployment was acknowledged by the reader on the current connection.
/// This is a local claim, not a device-enforced lock or a live observation.
/// </summary>
public sealed record InventoryDeployment(
    LlrpProtocolVersion ProtocolVersion,
    uint RoSpecId,
    IReadOnlyList<uint> AccessSpecIds,
    bool IsCallerAuthored,
    DateTimeOffset ConfirmedAtUtc)
{
    /// <summary>The submitted inventory intent for a Settings deployment; null for a caller-authored Plan.</summary>
    /// <remarks>Source intent, not an observation or a lossless representation of the wire graph.
    /// Treat submitted Settings and their nested collections as read-only after submission.</remarks>
    public InventorySettings? SourceSettings { get; init; }
}
