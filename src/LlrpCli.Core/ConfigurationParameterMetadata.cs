using LlrpSdk;

namespace LlrpCli;

internal sealed record ConfigurationChoiceTable(ushort[] Values, string Source, bool Complete);
internal sealed record ConfigurationParameterMetadata(
    string[] EventNames, string[] KeepaliveModes, string KeepaliveUnit,
    ushort? MaxAntennas, ConfigurationChoiceTable AntennaIds,
    ConfigurationChoiceTable ReceiveSensitivityIndexes, ConfigurationChoiceTable TransmitPowerIndexes,
    ConfigurationChoiceTable HopTableIds, bool TransmitterTupleRequired,
    ushort[] ReportedGpiPorts, ushort[] ReportedGpoPorts)
{
    public static ConfigurationParameterMetadata Capture(ReaderConfigurationSnapshot snapshot, ReaderCapabilities? caps)
    {
        ushort? max = caps?.MaxNumberOfAntennas is > 0 ? caps.MaxNumberOfAntennas : null;
        var antennas = max.HasValue
            ? Table(Enumerable.Range(1, max.Value).Select(n => (ushort)n))
            : new ConfigurationChoiceTable([], "unknown", false);
        return new(Commands.ConfigurationPatch.EventNames, ["off", "periodic"], "ms", max, antennas,
            Table(caps?.RxSensitivities.Select(x => x.Index)),
            Table(caps?.TxPowers.Select(x => x.Index)),
            Table(caps?.HopTables.Select(x => (ushort)x.HopTableId)),
            true, snapshot.Status.Gpis.Select(x => x.GpiPortNumber).Distinct().Order().ToArray(),
            snapshot.Configuration.Gpos.Select(x => x.GpoPortNumber).Distinct().Order().ToArray());
    }

    private static ConfigurationChoiceTable Table(IEnumerable<ushort>? source)
    {
        var values = source?.Distinct().Order().Take(257).ToArray() ?? [];
        return new(values.Take(256).ToArray(), values.Length == 0 ? "unknown" : "reader",
            values.Length is > 0 and <= 256);
    }
}
