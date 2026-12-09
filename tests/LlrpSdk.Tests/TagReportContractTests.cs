using LlrpNet.Core.Protocol;

namespace LlrpSdk.Tests;

public sealed class TagReportContractTests
{
    private static TagReport Report(uint? accessId = 8, uint? roId = 7, IReadOnlyList<TagAccessOperationResult>? results = null) =>
        new(new byte[] { 0xE2, 0x80 }, roId, null, null, null, null, null, null, null, null, accessId, results);

    [Fact]
    public void Collections_AreNonNullAfterConstructionAndWithExpression()
    {
        var tag = Report();
        Assert.Empty(tag.AccessOperationResults);
        Assert.Empty(tag.Extensions);
        Assert.Empty(tag.Tid);
        Assert.Equal(string.Empty, tag.TidHex);
        var edited = tag with { AccessOperationResults = null!, Extensions = null! };
        Assert.Empty(edited.AccessOperationResults);
        Assert.Empty(edited.Extensions);
    }

    [Fact]
    public void Timestamp_PreservesMicrosecondPrecisionAndRejectsOverflow()
    {
        var time = new TagTimestamp(1_234_567, 2_345_678);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddTicks(12_345_670), time.UtcTime);
        Assert.Equal(TimeSpan.FromTicks(23_456_780), time.Uptime);
        Assert.Equal(DateTimeOffset.UnixEpoch, new TagTimestamp(0, 0).UtcTime);
        Assert.Equal(TimeSpan.Zero, new TagTimestamp(0, 0).Uptime);
        Assert.Null(new TagTimestamp(null, null).UtcTime);
        Assert.Null(new TagTimestamp(null, null).Uptime);
        var overflow = new TagTimestamp(ulong.MaxValue, ulong.MaxValue);
        Assert.Null(overflow.UtcTime);
        Assert.Null(overflow.Uptime);
        Assert.False(overflow.IsEmpty);
        Assert.Equal(ulong.MaxValue, overflow.UtcMicroseconds);
    }

    [Theory]
    [InlineData(LlrpProtocolVersion.Version101)]
    [InlineData(LlrpProtocolVersion.Version11)]
    [InlineData(LlrpProtocolVersion.Version20)]
    public void TidProjection_RequiresMatchingAccessAndZeroOffsetSuccessfulTidRead(LlrpProtocolVersion version)
    {
        ILlrpProtocolAdapter adapter = version switch
        {
            LlrpProtocolVersion.Version101 => new Llrp101ProtocolAdapter(),
            LlrpProtocolVersion.Version11 => new Llrp11ProtocolAdapter(),
            LlrpProtocolVersion.Version20 => new Llrp20ProtocolAdapter(),
            _ => throw new ArgumentOutOfRangeException(nameof(version)),
        };
        var request = new ReadTagRequest
        {
            Selection = TagSelection.MatchAll(),
            MemoryBank = TagMemoryBank.Tid,
            WordCount = 2,
        };
        var definition = adapter.CompileAttachedRead(8, 7, request);
        ushort[] words = [0xE200, 0x0001];
        var result = new TagAccessOperationResult(1, true, words, null, null);
        var report = Report(results: [result]);
        var projected = TagTidProjector.Project(report, definition);
        Assert.Equal("E2000001", projected.TidHex);
        Assert.Equal(words, projected.Tid);
        words[0] = 0;
        Assert.Equal("E2000001", projected.TidHex);
        Assert.Empty(TagTidProjector.Project(report with { AccessSpecId = 9 }, definition).Tid);
        Assert.Empty(TagTidProjector.Project(report with { AccessSpecId = null }, definition).Tid);
        Assert.Empty(TagTidProjector.Project(report with { RoSpecId = 99 }, definition).Tid);
        Assert.Empty(TagTidProjector.Project(Report(results: [result with { Success = false }]), definition).Tid);
        Assert.Empty(TagTidProjector.Project(Report(results: [result with { OpSpecID = 2 }]), definition).Tid);
        Assert.Empty(TagTidProjector.Project(Report(results: [result with { ReadData = [1] }]), definition).Tid);
        Assert.Empty(TagTidProjector.Project(Report(results: [result, result]), definition).Tid);
        Assert.Empty(TagTidProjector.Project(report, adapter.CompileAttachedRead(8, 7, request with { MemoryBank = TagMemoryBank.User })).Tid);
        Assert.Empty(TagTidProjector.Project(report, adapter.CompileAttachedRead(8, 7, request with { WordPointer = 1 })).Tid);
    }
}