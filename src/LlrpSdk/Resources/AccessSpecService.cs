using LlrpNet.Core.Transactions;
using LlrpNet.Protocol.Parameters;

namespace LlrpSdk;

/// <summary>Dispatches protocol-aware AccessSpec resource operations through the negotiated adapter.</summary>
internal sealed class AccessSpecService : IAccessSpecService
{
    private readonly LlrpMessageIdGenerator messageIds;
    private readonly Func<ILlrpProtocolAdapter> protocolAdapter;
    private readonly LlrpReader reader;

    public AccessSpecService(
        LlrpReader reader,
        Func<ILlrpProtocolAdapter> protocolAdapter,
        LlrpMessageIdGenerator messageIds)
    {
        this.reader = reader ?? throw new ArgumentNullException(nameof(reader));
        this.protocolAdapter = protocolAdapter ?? throw new ArgumentNullException(nameof(protocolAdapter));
        this.messageIds = messageIds ?? throw new ArgumentNullException(nameof(messageIds));
    }

    public Task AddAsync(ILlrpParameter accessSpec, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(accessSpec);
        return reader.ExecuteExpertResourceOperationAsync(
            () => AddCoreAsync(accessSpec, cancellationToken), cancellationToken);
    }

    // Internal wire entrypoints require the caller to own the reader operation gate.
    internal Task AddCoreAsync(ILlrpParameter accessSpec, CancellationToken cancellationToken) =>
        protocolAdapter().AddAccessSpecAsync(reader, messageIds.Next(), accessSpec, cancellationToken);

    public Task DeleteAsync(uint accessSpecId, CancellationToken cancellationToken = default)
    {
        if (accessSpecId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(accessSpecId), "Zero selects all resources; use DeleteAllAsync(ResourceTakeoverPolicy.ReplaceAll) explicitly.");
        }

        return reader.ExecuteExpertResourceOperationAsync(
            () => DeleteCoreAsync(accessSpecId, cancellationToken), cancellationToken);
    }

    internal Task DeleteCoreAsync(uint accessSpecId, CancellationToken cancellationToken) =>
        protocolAdapter().DeleteAccessSpecAsync(reader, messageIds.Next(), accessSpecId, cancellationToken);

    public Task DeleteAllAsync(ResourceTakeoverPolicy policy, CancellationToken cancellationToken = default) =>
        reader.DeleteAllAccessSpecsAsync(policy, cancellationToken);

    public Task EnableAsync(uint accessSpecId, CancellationToken cancellationToken = default) =>
        accessSpecId == 0
            ? throw new ArgumentOutOfRangeException(nameof(accessSpecId), "Zero selects all resources; use an explicit takeover policy.")
            :
        reader.ExecuteExpertResourceOperationAsync(
            () => EnableCoreAsync(accessSpecId, cancellationToken), cancellationToken);

    internal Task EnableCoreAsync(uint accessSpecId, CancellationToken cancellationToken) =>
        protocolAdapter().EnableAccessSpecAsync(reader, messageIds.Next(), accessSpecId, cancellationToken);

    public Task DisableAsync(uint accessSpecId, CancellationToken cancellationToken = default) =>
        accessSpecId == 0
            ? throw new ArgumentOutOfRangeException(nameof(accessSpecId), "Zero selects all resources; use an explicit takeover policy.")
            :
        reader.ExecuteExpertResourceOperationAsync(
            () => DisableCoreAsync(accessSpecId, cancellationToken), cancellationToken);

    internal Task DisableCoreAsync(uint accessSpecId, CancellationToken cancellationToken) =>
        protocolAdapter().DisableAccessSpecAsync(reader, messageIds.Next(), accessSpecId, cancellationToken);

    public Task<IReadOnlyList<ILlrpParameter>> GetAllAsync(CancellationToken cancellationToken = default) =>
        reader.ExecuteExpertResourceQueryAsync(
            () => GetAllCoreAsync(cancellationToken), cancellationToken);

    internal Task<IReadOnlyList<ILlrpParameter>> GetAllCoreAsync(CancellationToken cancellationToken) =>
        protocolAdapter().GetAccessSpecsAsync(reader, messageIds.Next(), cancellationToken);
}
