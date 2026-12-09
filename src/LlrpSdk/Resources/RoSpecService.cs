using LlrpNet.Core.Transactions;
using LlrpNet.Protocol.Parameters;

namespace LlrpSdk;

/// <summary>Dispatches protocol-aware ROSpec resource operations through the negotiated adapter.</summary>
internal sealed class RoSpecService : IRoSpecService
{
    private readonly LlrpMessageIdGenerator messageIds;
    private readonly Func<ILlrpProtocolAdapter> protocolAdapter;
    private readonly LlrpReader reader;

    public RoSpecService(
        LlrpReader reader,
        Func<ILlrpProtocolAdapter> protocolAdapter,
        LlrpMessageIdGenerator messageIds)
    {
        this.reader = reader ?? throw new ArgumentNullException(nameof(reader));
        this.protocolAdapter = protocolAdapter ?? throw new ArgumentNullException(nameof(protocolAdapter));
        this.messageIds = messageIds ?? throw new ArgumentNullException(nameof(messageIds));
    }

    public Task AddAsync(ILlrpParameter roSpec, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roSpec);
        return reader.ExecuteExpertResourceOperationAsync(
            () => AddCoreAsync(roSpec, cancellationToken), cancellationToken);
    }

    // Internal wire entrypoints require the caller to own the reader operation gate.
    internal Task AddCoreAsync(ILlrpParameter roSpec, CancellationToken cancellationToken) =>
        protocolAdapter().AddRoSpecAsync(reader, messageIds.Next(), roSpec, cancellationToken);

    public Task AddDefaultAsync(uint roSpecId, InventorySettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (roSpecId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(roSpecId), "The ROSpec identifier must be non-zero.");
        }
        return reader.AddDefaultRoSpecAsync(roSpecId, settings, cancellationToken);
    }

    public Task DeleteAsync(uint roSpecId, CancellationToken cancellationToken = default)
    {
        if (roSpecId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(roSpecId), "Zero selects all resources; use DeleteAllAsync(ResourceTakeoverPolicy.ReplaceAll) explicitly.");
        }

        return reader.ExecuteExpertResourceOperationAsync(
            () => DeleteCoreAsync(roSpecId, cancellationToken), cancellationToken);
    }

    internal Task DeleteCoreAsync(uint roSpecId, CancellationToken cancellationToken) =>
        protocolAdapter().DeleteRoSpecAsync(reader, messageIds.Next(), roSpecId, cancellationToken);

    public Task DeleteAllAsync(ResourceTakeoverPolicy policy, CancellationToken cancellationToken = default) =>
        reader.DeleteAllRoSpecsAsync(policy, cancellationToken);

    public Task EnableAsync(uint roSpecId, CancellationToken cancellationToken = default) =>
        roSpecId == 0
            ? throw new ArgumentOutOfRangeException(nameof(roSpecId), "Zero selects all resources; use an explicit takeover policy.")
            :
        reader.ExecuteExpertResourceOperationAsync(
            () => EnableCoreAsync(roSpecId, cancellationToken), cancellationToken);

    internal Task EnableCoreAsync(uint roSpecId, CancellationToken cancellationToken) =>
        protocolAdapter().EnableRoSpecAsync(reader, messageIds.Next(), roSpecId, cancellationToken);

    public Task DisableAsync(uint roSpecId, CancellationToken cancellationToken = default) =>
        roSpecId == 0
            ? throw new ArgumentOutOfRangeException(nameof(roSpecId), "Zero selects all resources; use an explicit takeover policy.")
            :
        reader.ExecuteExpertResourceOperationAsync(
            () => DisableCoreAsync(roSpecId, cancellationToken), cancellationToken);

    internal Task DisableCoreAsync(uint roSpecId, CancellationToken cancellationToken) =>
        protocolAdapter().DisableRoSpecAsync(reader, messageIds.Next(), roSpecId, cancellationToken);

    public Task StartAsync(uint roSpecId, CancellationToken cancellationToken = default) =>
        reader.ExecuteExpertResourceOperationAsync(
            () => StartCoreAsync(roSpecId, cancellationToken), cancellationToken);

    internal Task StartCoreAsync(uint roSpecId, CancellationToken cancellationToken) =>
        protocolAdapter().StartRoSpecAsync(reader, messageIds.Next(), roSpecId, cancellationToken);

    public Task StopAsync(uint roSpecId, CancellationToken cancellationToken = default) =>
        reader.ExecuteExpertResourceOperationAsync(
            () => StopCoreAsync(roSpecId, cancellationToken), cancellationToken);

    internal Task StopCoreAsync(uint roSpecId, CancellationToken cancellationToken) =>
        protocolAdapter().StopRoSpecAsync(reader, messageIds.Next(), roSpecId, cancellationToken);

    public Task<IReadOnlyList<ILlrpParameter>> GetAllAsync(CancellationToken cancellationToken = default) =>
        reader.ExecuteExpertResourceQueryAsync(
            () => GetAllCoreAsync(cancellationToken), cancellationToken);

    internal Task<IReadOnlyList<ILlrpParameter>> GetAllCoreAsync(CancellationToken cancellationToken) =>
        protocolAdapter().GetRoSpecsAsync(reader, messageIds.Next(), cancellationToken);
}
