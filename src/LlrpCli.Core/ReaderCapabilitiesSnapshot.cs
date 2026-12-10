using LlrpSdk;

namespace LlrpCli;

/// <summary>Normalized capability values shared by command hosts, without raw protocol objects.</summary>
internal sealed record ReaderCapabilitiesSnapshot(
    ushort MaxNumberOfAntennas,
    bool CanSetAntennaProperties,
    bool HasUtcClockCapability,
    short? MaximumReceiveSensitivityDbm,
    IReadOnlyList<TxPowerEntry> TxPowers,
    IReadOnlyList<RxSensitivityEntry> RxSensitivities,
    IReadOnlyList<uint> TxFrequencies,
    IReadOnlyList<FrequencyHopTableEntry> HopTables,
    IReadOnlyList<C1G2RfModeEntry> RfModes,
    ReaderResourceLimits ResourceLimits,
    int AdditionalParameterCount)
{
    public static ReaderCapabilitiesSnapshot Capture(ReaderCapabilities value) =>
        new(value.MaxNumberOfAntennas, value.CanSetAntennaProperties, value.HasUtcClockCapability,
            value.MaximumReceiveSensitivityDbm, value.TxPowers, value.RxSensitivities,
            value.TxFrequencies, value.HopTables, value.RfModes, value.ResourceLimits,
            value.AdditionalParameters.Count);

    public static async Task<ReaderCapabilitiesSnapshot> RefreshAsync(
        LlrpReader reader, CancellationToken cancellationToken)
        => Capture(await reader.RefreshCapabilitiesAsync(cancellationToken).ConfigureAwait(false));
}
