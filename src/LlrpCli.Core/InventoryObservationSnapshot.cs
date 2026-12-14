using LlrpSdk;

namespace LlrpCli;

internal sealed record InventoryStatusSnapshot(
    ReaderStatusSnapshot Status, InventoryIntentSnapshot? Intent, InventoryIntentSnapshot? Applied,
    bool Pending, bool? IsCallerAuthored, string? ObservedManagedState, string? SessionState,
    bool? SessionCompleted, long? DroppedReports, string? SessionMode, uint? SessionRoSpecId);

internal sealed record InventoryReportSnapshot(string Epc, string Tid, ushort? Antenna, sbyte? Rssi, ushort? Seen)
{
    public static InventoryReportSnapshot Capture(TagReport report) =>
        new(report.EpcHex, report.TidHex, report.AntennaId, report.PeakRssi, report.SeenCount);
}
