using LlrpNet.Core.Protocol;

namespace LlrpSdk;

/// <summary>
/// Identifies a resource graph whose deployment was acknowledged by the reader on the current connection.
/// This is a local claim, not a device-enforced lock or a live observation.
/// </summary>
public sealed record InventoryDeployment(
    LlrpProtocolVersion ProtocolVersion,
    uint RoSpecId,
    uint? AccessSpecId,
    bool IsCallerAuthored,
    DateTimeOffset ConfirmedAtUtc);
