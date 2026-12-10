using LlrpCli.Commands;
using LlrpSdk;

namespace LlrpCli.Tests;

public sealed class TagAccessCommandValidationTests
{
    private const string Epc = "E28011910000000000000001";

    [Theory]
    [InlineData("1234", TagMemoryBank.ElectronicProductCode, 32)]
    [InlineData("epc:1234", TagMemoryBank.ElectronicProductCode, 32)]
    [InlineData("tid:1234", TagMemoryBank.Tid, 0)]
    public void Selection_UsesSdkFactories(string value, TagMemoryBank bank, int pointer)
    {
        var selection = TagAccessCliRequest.ParseSelection(value);
        Assert.Equal(bank, selection.MemoryBank);
        Assert.Equal(pointer, selection.BitPointer);
        Assert.Equal("1234", Convert.ToHexString(selection.Data.Span));
        Assert.Equal("FFFF", Convert.ToHexString(selection.Mask.Span));
    }

    [Theory]
    [InlineData("")]
    [InlineData("tid:")]
    [InlineData("epc:ABC")]
    public void Selection_RejectsInvalidOrEmptyInput(string value) =>
        Assert.Throws<CliUsageException>(() => TagAccessCliRequest.ParseSelection(value));

    [Fact]
    public void ReadTid_DefaultsToSixWordsAndAcceptsExplicitRange()
    {
        Assert.Equal((ushort)6, LiveTagAccessHandler.ParseOptions("read-tid", [], 0).WordCount);
        var options = LiveTagAccessHandler.ParseOptions("read-tid", ["--word", "1", "--count", "2"], 0);
        Assert.Equal((ushort)1, options.WordPointer);
        Assert.Equal((ushort)2, options.WordCount);
        Assert.Throws<CliUsageException>(() => LiveTagAccessHandler.ParseOptions("read-tid", ["--count", "0"], 0));
    }

    [Theory]
    [InlineData("")]
    [InlineData("123456")]
    public void NewEpc_RejectsIncompleteWords(string value) =>
        Assert.Throws<CliUsageException>(() => TagAccessCliRequest.ParseNewEpc(value));

    [Fact]
    public void WriteEpc_RejectsDryRunAndUnrelatedFlags()
    {
        Assert.Throws<CliUsageException>(() => LiveTagAccessHandler.ParseOptions("write-epc", ["--dry-run"], 0));
        Assert.Throws<CliUsageException>(() => LiveTagAccessHandler.ParseOptions("write-epc", ["--bank", "user"], 0));
        Assert.Equal("1234ABCD", TagAccessCliRequest.ParseNewEpc("1234abcd"));
    }

    [Theory]
    [InlineData("lock")]
    [InlineData("kill")]
    [InlineData("erase")]
    [InlineData("block-erase")]
    [InlineData("read")]
    public void DryRun_IsRejectedForUnsupportedActions(string action)
    {
        Assert.Throws<CliUsageException>(() =>
            LiveTagAccessHandler.ParseOptions(action, ["--dry-run", "--yes"], 0));
    }

    [Fact]
    public void Write_DryRunRemainsAvailable()
    {
        var options = LiveTagAccessHandler.ParseOptions(
            "write", ["--bank", "user", "--data", "CAFE", "--dry-run", "--yes"], 0);
        Assert.True(options.DryRun);
        Assert.True(options.Confirm);
        Assert.Equal("CAFE", options.Data);
    }

    [Fact]
    public void Read_DuplicateOptionIsRejectedCaseInsensitively()
    {
        Assert.Throws<CliUsageException>(() =>
            LiveTagAccessHandler.ParseOptions("read", ["--count", "1", "--COUNT", "2"], 0));
    }

    [Theory]
    [InlineData("kill", "--data")]
    [InlineData("write", "--count")]
    [InlineData("lock", "--bank")]
    [InlineData("erase", "--kill-pwd")]
    public void UnusedOption_IsRejected(string action, string option)
    {
        Assert.Throws<CliUsageException>(() =>
            LiveTagAccessHandler.ParseOptions(action, [option, "1"], 0));
    }

    [Fact]
    public void Sequence_RejectsIgnoredFlagAndUnknownLockTarget()
    {
        Assert.Throws<CliUsageException>(() =>
            LiveTagAccessHandler.ParseSequenceRequest(Epc, ["--read", "user:0:1", "--anticol"], 0));
        Assert.Throws<CliUsageException>(() =>
            LiveTagAccessHandler.ParseSequenceRequest(Epc, ["--lock", "invalid:lock", "--yes"], 0));
    }

    [Fact]
    public void Sequence_RejectsDuplicateScalarButPreservesRepeatedOperations()
    {
        Assert.Throws<CliUsageException>(() =>
            LiveTagAccessHandler.ParseSequenceRequest(Epc,
                ["--read", "user:0:1", "--antenna", "1", "--antenna", "2"], 0));

        var (request, _) = LiveTagAccessHandler.ParseSequenceRequest(Epc,
            ["--read", "user:0:1", "--read", "tid:0:2"], 0);
        Assert.Collection(request.Operations,
            op => Assert.Equal(TagMemoryBank.User, Assert.IsType<ReadTagRequest>(op).MemoryBank),
            op => Assert.Equal(TagMemoryBank.Tid, Assert.IsType<ReadTagRequest>(op).MemoryBank));
    }
}
