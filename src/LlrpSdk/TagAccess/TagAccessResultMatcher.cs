using LlrpNet.Protocol.Parameters;
using V101Parameters = LlrpNet.Protocol.Parameters.V1_0_1;
using V11Parameters = LlrpNet.Protocol.Parameters.V1_1;
using V20Parameters = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpSdk;

/// <summary>Matches one tag against the actual compiled command, including Write vs BlockWrite.</summary>
internal sealed class TagAccessResultMatcher
{
    private readonly record struct Expected(Type ResultType, int? Words = null);
    private readonly Expected[] _expected;

    internal TagAccessResultMatcher(ILlrpParameter accessSpec)
    {
        IReadOnlyList<ILlrpParameter> operations = accessSpec switch
        {
            V101Parameters.AccessSpec spec => spec.AccessCommand.AccessCommandOpSpecItems,
            V11Parameters.AccessSpec spec => spec.AccessCommand.AccessCommandOpSpecItems,
            V20Parameters.AccessSpec spec => spec.AccessCommand.AccessCommandOpSpecItems,
            _ => throw new NotSupportedException("Unsupported AccessSpec."),
        };
        // The one-shot compilers assign consecutive OpSpecIDs starting at one.
        _expected = operations.Select(Describe).ToArray();
    }

    internal TagAccessSequenceResult? Match(TagReport report, IReadOnlyList<Type> types)
    {
        var results = new TagAccessOperationResult[_expected.Length];
        TagAccessOperationResult[]? corrected = null;
        int matched = 0;
        for (int i = 0; i < report.AccessOperationResults.Count; i++)
        {
            var result = report.AccessOperationResults[i];
            int index = result.OpSpecID - 1;
            if (index < 0 || index >= results.Length) { continue; }
            var expected = _expected[index];
            // Missing, duplicate or contradictory entries cannot complete this waiter.
            if (results[index] is not null || types[i] != expected.ResultType) { return null; }
            if (result.Success && expected.Words is int words &&
                (result.WordsWritten ?? result.ReadData.Count) != words)
            {
                result = result with
                {
                    Success = false,
                    Error = result.WordsWritten is null
                        ? $"Expected {words} read words but received {result.ReadData.Count}."
                        : $"Expected {words} written words but received {result.WordsWritten}. Inspect the tag before retrying.",
                };
                corrected ??= report.AccessOperationResults.ToArray();
                corrected[i] = result;
            }
            results[index] = result;
            matched++;
        }
        if (matched != results.Length) { return null; }
        if (corrected is not null) { report = report with { AccessOperationResults = corrected }; }
        return new TagAccessSequenceResult(report, results);
    }

    private static Expected Describe(ILlrpParameter operation) => operation switch
    {
        V101Parameters.C1G2Read op => new(typeof(V101Parameters.C1G2ReadOpSpecResult), op.WordCount),
        V101Parameters.C1G2Write op => new(typeof(V101Parameters.C1G2WriteOpSpecResult), op.WriteData.Count),
        V101Parameters.C1G2BlockWrite op => new(typeof(V101Parameters.C1G2BlockWriteOpSpecResult), op.WriteData.Count),
        V101Parameters.C1G2Lock => new(typeof(V101Parameters.C1G2LockOpSpecResult)),
        V101Parameters.C1G2Kill => new(typeof(V101Parameters.C1G2KillOpSpecResult)),
        V101Parameters.C1G2BlockErase => new(typeof(V101Parameters.C1G2BlockEraseOpSpecResult)),
        V11Parameters.C1G2Read op => new(typeof(V11Parameters.C1G2ReadOpSpecResult), op.WordCount),
        V11Parameters.C1G2Write op => new(typeof(V11Parameters.C1G2WriteOpSpecResult), op.WriteData.Count),
        V11Parameters.C1G2BlockWrite op => new(typeof(V11Parameters.C1G2BlockWriteOpSpecResult), op.WriteData.Count),
        V11Parameters.C1G2Lock => new(typeof(V11Parameters.C1G2LockOpSpecResult)),
        V11Parameters.C1G2Kill => new(typeof(V11Parameters.C1G2KillOpSpecResult)),
        V11Parameters.C1G2BlockErase => new(typeof(V11Parameters.C1G2BlockEraseOpSpecResult)),
        V20Parameters.C1G2Read op => new(typeof(V20Parameters.C1G2ReadOpSpecResult), op.WordCount),
        V20Parameters.C1G2Write op => new(typeof(V20Parameters.C1G2WriteOpSpecResult), op.WriteData.Count),
        V20Parameters.C1G2BlockWrite op => new(typeof(V20Parameters.C1G2BlockWriteOpSpecResult), op.WriteData.Count),
        V20Parameters.C1G2Lock => new(typeof(V20Parameters.C1G2LockOpSpecResult)),
        V20Parameters.C1G2Kill => new(typeof(V20Parameters.C1G2KillOpSpecResult)),
        V20Parameters.C1G2BlockErase => new(typeof(V20Parameters.C1G2BlockEraseOpSpecResult)),
        _ => throw new NotSupportedException("Unsupported compiled tag access operation."),
    };
}
