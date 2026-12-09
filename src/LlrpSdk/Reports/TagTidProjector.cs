using LlrpNet.Protocol.Parameters;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpSdk;

/// <summary>Projects a TID prefix only from a known, matching standard access definition.</summary>
internal static class TagTidProjector
{
    internal static TagReport Project(TagReport report, ILlrpParameter definition)
    {
        // A report with an explicit conflicting ROSpec must never be attributed to the definition.
        (uint id, uint target, IEnumerable<ILlrpParameter> operations) = definition switch
        {
            P101.AccessSpec access => (access.AccessSpecID, access.ROSpecID, access.AccessCommand.AccessCommandOpSpecItems),
            P11.AccessSpec access => (access.AccessSpecID, access.ROSpecID, access.AccessCommand.AccessCommandOpSpecItems),
            P20.AccessSpec access => (access.AccessSpecID, access.ROSpecID, access.AccessCommand.AccessCommandOpSpecItems),
            _ => (0u, 0u, Array.Empty<ILlrpParameter>()),
        };
        if (id == 0 || report.AccessSpecId != id ||
            (target != 0 && report.RoSpecId is uint ro && ro != 0 && ro != target))
        {
            return report;
        }

        // Require a single zero-offset TID read. Multiple candidates or duplicate
        // operation identifiers are ambiguous; do not merge arbitrary read results.
        var reads = operations.Select(ReadDefinition).Where(item => item.HasValue).Select(item => item!.Value).ToArray();
        var candidates = reads.Where(item => item.Bank == (byte)TagMemoryBank.Tid && item.Pointer == 0).ToArray();
        if (candidates.Length != 1)
        {
            return report;
        }
        var read = candidates[0];
        if (reads.Count(item => item.Id == read.Id) != 1)
        {
            return report;
        }
        var results = report.AccessOperationResults.Where(item => item.OpSpecID == read.Id).ToArray();
        if (results.Length != 1 || !results[0].Success || results[0].WordsWritten is not null ||
            results[0].ReadData.Count == 0 || (read.Count != 0 && results[0].ReadData.Count != read.Count))
        {
            return report;
        }
        return report with { Tid = Array.AsReadOnly(results[0].ReadData.ToArray()) };
    }

    private static (ushort Id, byte Bank, ushort Pointer, ushort Count)? ReadDefinition(ILlrpParameter operation) => operation switch
    {
        P101.C1G2Read read => (read.OpSpecID, read.MB, read.WordPointer, read.WordCount),
        P11.C1G2Read read => (read.OpSpecID, read.MB, read.WordPointer, read.WordCount),
        P20.C1G2Read read => (read.OpSpecID, read.MB, read.WordPointer, read.WordCount),
        _ => null,
    };
}
