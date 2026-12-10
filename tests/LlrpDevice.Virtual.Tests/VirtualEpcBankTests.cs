using LlrpDevice.Abstractions;
using LlrpDevice.Virtual;

namespace LlrpDevice.Virtual.Tests;

public sealed class VirtualEpcBankTests
{
    [Fact]
    public void WritesUpdatePcLengthEpcIndexAndPreserveOtherMemory()
    {
        byte[] old = Convert.FromHexString("11223344");
        byte[] same = Convert.FromHexString("55667788");
        byte[] longer = Convert.FromHexString("AABBCCDDEEFF");
        var store = new VirtualTagStore([new VirtualTagDefinition
        {
            ElectronicProductCode = old, Tid = Convert.FromHexString("E2001234"), UserMemory = [0x1234],
        }]);
        Assert.Equal(new ushort[] { 0x1000 }, store.ReadWords(old, LlrpTagMemoryBank.ElectronicProductCode, 1, 1));
        Assert.True(store.WriteWords(old, LlrpTagMemoryBank.ElectronicProductCode, 2, [0x5566, 0x7788]));
        Assert.Null(store.MarkSeen(old, DateTimeOffset.UtcNow));
        Assert.Equal("55667788", Convert.ToHexString(Assert.Single(store.Snapshot()).ElectronicProductCode.Span));
        Assert.True(store.WriteWords(same, LlrpTagMemoryBank.ElectronicProductCode, 1, [0x1923, 0xAABB, 0xCCDD, 0xEEFF]));
        var observed = Assert.Single(store.Snapshot());
        Assert.Equal("AABBCCDDEEFF", Convert.ToHexString(observed.ElectronicProductCode.Span));
        Assert.Equal((ushort)0x1923, observed.PcBits);
        Assert.Equal(new ushort[] { 0xE200, 0x1234 }, store.ReadWords(longer, LlrpTagMemoryBank.Tid, 0, 2));
        Assert.Equal(new ushort[] { 0x1234 }, store.ReadWords(longer, LlrpTagMemoryBank.User, 0, 1));
        Assert.True(store.WriteWords(longer, LlrpTagMemoryBank.ElectronicProductCode, 1, [0x0923, 0xBEEF]));
        Assert.Equal("BEEF", Convert.ToHexString(Assert.Single(store.Snapshot()).ElectronicProductCode.Span));
    }

    [Fact]
    public void RejectsCollisionAndInvalidPcWithoutPartialMutation()
    {
        byte[] a = Convert.FromHexString("1122");
        byte[] b = Convert.FromHexString("3344");
        var store = new VirtualTagStore([new VirtualTagDefinition { ElectronicProductCode = a },
            new VirtualTagDefinition { ElectronicProductCode = b }]);
        Assert.False(store.WriteWords(a, LlrpTagMemoryBank.ElectronicProductCode, 2, [0x3344]));
        Assert.False(store.WriteWords(a, LlrpTagMemoryBank.ElectronicProductCode, 1, [0]));
        Assert.False(store.WriteWords(a, LlrpTagMemoryBank.ElectronicProductCode, 0, [0x1234]));
        Assert.False(store.WriteWords(a, LlrpTagMemoryBank.ElectronicProductCode, 33, [0x1234]));
        Assert.Equal(new ushort[] { 0x0800, 0x1122 }, store.ReadWords(a, LlrpTagMemoryBank.ElectronicProductCode, 1, 2));
        Assert.Equal(2, store.Snapshot().Count);
    }
}
