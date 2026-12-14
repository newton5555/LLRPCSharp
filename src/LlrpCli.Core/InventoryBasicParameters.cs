using System.Globalization;
using LlrpSdk;

namespace LlrpCli;

internal sealed record InventoryNumberRange(uint Min, uint Max, uint Step);

internal sealed record InventoryBasicParameterSnapshot(
    string Option, string Kind, string Value, string? Unit,
    IReadOnlyList<string> Choices, string ChoiceSource, bool ChoicesComplete,
    uint? MinValue, uint? MaxValue, IReadOnlyList<InventoryNumberRange> Ranges);

/// <summary>Editor hints from the active reader capabilities, not additional validation rules.</summary>
internal static class InventoryBasicParameters
{
    private const int ChoiceLimit = 256;

    public static InventoryBasicParameterSnapshot[] Capture(InventorySettings intent, ReaderCapabilities? capabilities)
    {
        var antennaCount = capabilities?.MaxNumberOfAntennas ?? 0;
        var modes = capabilities?.RfModes ?? [];
        var advertisedModes = modes.Select(m => m.ModeIdentifier)
            .Where(id => id <= ushort.MaxValue).Distinct().Order().ToArray();
        var selectedRanges = modes.Where(m => m.ModeIdentifier == intent.ModeIndex)
            .Select(m => new InventoryNumberRange(m.MinTariValue, m.MaxTariValue, m.StepTariValue))
            .Distinct().ToArray();
        var antennaChoices = antennaCount == 0 ? ["all"] : new[] { "all" }
            .Concat(Enumerable.Range(1, Math.Min((int)antennaCount, ChoiceLimit - 1))
                .Select(n => n.ToString(CultureInfo.InvariantCulture))).ToArray();

        return
        [
            new("--antennas", "multi-choice",
                intent.AntennaIds.Count == 1 && intent.AntennaIds[0] == 0 ? "all" : string.Join(',', intent.AntennaIds),
                null, antennaChoices, antennaCount == 0 ? "unknown" : "reader",
                antennaCount > 0 && antennaCount < ChoiceLimit, 1,
                antennaCount == 0 ? null : antennaCount, []),
            new("--session", "choice", Format(intent.Session), null, ["0", "1", "2", "3"], "static", true, 0, 3, []),
            new("--population", "uint16", Format(intent.TagPopulationEstimate), null, [], "static", false, 1, ushort.MaxValue, []),
            new("--mode", "uint16", Format(intent.ModeIndex), null,
                advertisedModes.Take(ChoiceLimit).Select(Format).ToArray(), modes.Count == 0 ? "unknown" : "reader",
                modes.Count > 0 && advertisedModes.Length <= ChoiceLimit, 0, ushort.MaxValue, []),
            new("--tari", "uint16", Format(intent.Tari), "ns", [], selectedRanges.Length == 0 ? "unknown" : "reader",
                false, 0, ushort.MaxValue, selectedRanges),
            new("--report-every", "uint16", Format(intent.ReportEveryNTags), "tags", [], "static", false, 0, ushort.MaxValue, []),
            new("--priority", "choice", Format(intent.Priority), null, ["0", "1", "2", "3", "4", "5", "6", "7"],
                "static", true, 0, 7, []),
        ];
    }

    private static string Format(uint value) => value.ToString(CultureInfo.InvariantCulture);
}
