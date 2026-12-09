using System;
using System.Threading;
using System.Threading.Tasks;
using LlrpNet.Protocol.Messages;

namespace LlrpSdk.Extensions;

/// <summary>
/// Provides a temporary connection for one reader-extension initialization callback.
/// </summary>
/// <remarks>
/// Valid only during the InitializeConnectionAsync callback that received it.
/// Await all transactions before returning; outstanding transactions are cancelled
/// and drained when the callback exits. Do not retain this connection for later use.
/// </remarks>
public interface IReaderConnection
{
    /// <summary>
    /// Encodes and sends a typed request, then decodes and correlates its response type.
    /// </summary>
    public Task<TResponse> TransactAsync<TResponse>(
        ILlrpMessage request,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        where TResponse : class, ILlrpMessage;

    /// <summary>
    /// Generates the next unique message identifier.
    /// </summary>
    public uint NextMessageId();
}
