using LlrpNet.Protocol.Parameters.V1_0_1;
using LlrpNet.Protocol.Enumerations.V1_0_1;

namespace LlrpSdk.Tests;

public sealed class LlrpReaderExceptionContractTests
{
    [Fact]
    public void Conflict_CopiesAndNormalizesResourceIds()
    {
        uint[] ros = [7, 3, 7];
        uint[] accesses = [8, 4];
        var error = new LlrpResourceConflictException(LlrpResourceConflictReason.IdInUse, "Conflict", ros, accesses);
        ros[0] = 99;
        accesses[0] = 99;
        Assert.IsAssignableFrom<InvalidOperationException>(error);
        Assert.Equal(new uint[] { 3, 7 }, error.RoSpecIds);
        Assert.Equal(new uint[] { 4, 8 }, error.AccessSpecIds);
        Assert.Throws<NotSupportedException>(() => ((IList<uint>)error.RoSpecIds)[0] = 0);
        var empty = new LlrpResourceConflictException(LlrpResourceConflictReason.AuthorityChanged, "Unknown IDs");
        Assert.Empty(empty.RoSpecIds);
        Assert.Empty(empty.AccessSpecIds);
    }

    [Fact]
    public void OperationException_WithoutResolvedNamePreservesRawStatus()
    {
        var status = new LLRPStatus(StatusCode.M_FieldError, "Rejected", null, null);
        var error = new LlrpReaderOperationException("TEST", (ushort)StatusCode.M_FieldError, "Rejected", status);
        Assert.Null(error.StatusName);
        Assert.Equal((ushort)StatusCode.M_FieldError, error.StatusCode);
        Assert.Same(status, error.RawStatus);
    }
}
