using LlrpSdk;

namespace LlrpCli.Commands;

internal sealed record TagReadInput(TagAccessCliRequest Request, ushort WordCount);
internal sealed record TagReadView(string Action, string Selector, string Bank, ushort Word, ushort Count, ushort RequestedAntenna,
    string Epc, string Tid, ushort? Antenna, ushort OpSpecId, bool Success, ushort[] ReadWords, int TotalWords, string ReadDataHex, bool Truncated, string? Error);

internal static class TagReadWorkflow
{
    internal static TagReadInput Parse(string action, string[] args)
    {
        if (action is not ("read" or "read-tid") || args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
        {
            throw new CliUsageException("An explicit EPC or tid:HEX target is required.");
        }
        var options = TagAccessOptionParser.ParseOptions(action, args, 1);
        var request = TagAccessCliRequest.Create(args[0], action == "read-tid" ? "tid" : options.Bank,
            options.WordPointer, options.AntennaId, options.Password, options.TimeoutSeconds);
        if (options.WordCount == 0)
        {
            throw new CliUsageException("--count must be greater than zero.");
        }
        return new(request, options.WordCount);
    }

    internal static Task<TagAccessResult> ExecuteAsync(LlrpReader reader, string action, TagReadInput input, CancellationToken token)
    {
        var request = input.Request;
        return action == "read-tid"
            ? reader.ReadTidAsync(request.Selection, input.WordCount, request.WordPointer, request.AntennaId,
                request.AccessPassword, request.Timeout, token)
            : TagAccessOperations.ReadAsync(reader, request.ToReadRequest(input.WordCount), request.Timeout, token);
    }

    public static Task<TagAccessResult> ReadAsync(LlrpReader reader, string action, string[] args, CancellationToken token) =>
        ExecuteAsync(reader, action, Parse(action, args), token);

    public static TagReadView Project(string action, TagReadInput input, TagAccessResult result)
    {
        var request = input.Request;
        var operation = result.Operation;
        var sample = operation.ReadData.Take(4096).ToArray();
        string selector = (request.Selection.MemoryBank == TagMemoryBank.Tid ? "tid:" : "epc:") +
            Convert.ToHexString(request.Selection.Data.Span);
        return new(action, selector, request.MemoryBank.ToString(), request.WordPointer, input.WordCount,
            request.AntennaId, result.Tag.EpcHex, result.Tag.TidHex, result.Tag.AntennaId, operation.OpSpecID,
            operation.Success, sample, operation.ReadData.Count,
            string.Concat(sample.Select(w => w.ToString("X4", System.Globalization.CultureInfo.InvariantCulture))),
            sample.Length < operation.ReadData.Count, operation.Error);
    }
}
