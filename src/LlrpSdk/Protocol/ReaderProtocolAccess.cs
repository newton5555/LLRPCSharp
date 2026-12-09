using LlrpNet.Core.Protocol;
using LlrpNet.Core.Session;
using LlrpNet.Core.Transactions;
using LlrpNet.Protocol.Messages;
using LlrpNet.Protocol.Registry;

namespace LlrpSdk;

/// <summary>Owns expert protocol admission, frame encoding, transactions and response validation.</summary>
/// <remarks>Internal session methods are used only by the operation/lifecycle owner or protocol acknowledgements.</remarks>
internal sealed class ReaderProtocolAccess(
    LlrpSession session, LlrpCodecRegistry registry, ConnectionCoordinator connection,
    LlrpMessageIdGenerator messageIds, Func<LlrpProtocolVersion> version,
    Action ensureReady, Action invalidateResources) : IReaderProtocolAccess
{
    public uint NextMessageId() => messageIds.Next();

    internal async Task SendSessionAsync(ILlrpMessage message, CancellationToken cancellationToken) =>
        await session.SendFrameAsync(registry.EncodeMessage(version(), message), cancellationToken).ConfigureAwait(false);

    public async Task<TResponse> TransactAsync<TResponse>(
        ILlrpMessage request,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        where TResponse : class, ILlrpMessage
    {
        ArgumentNullException.ThrowIfNull(request);
        ensureReady();
        await connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        bool invalidate = false;
        try
        {
            ensureReady();
            byte[] frame = registry.EncodeMessage(version(), request);
            cancellationToken.ThrowIfCancellationRequested();
            invalidate = ProtocolResourceEffect.MayChangeResources(ProtocolResourceEffect.ValidateFrame(frame), version());
            return await TransactEncodedAsync<TResponse>(request, frame, timeout, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (invalidate)
            {
                invalidateResources();
            }
            connection.OperationGate.Release();
        }
    }

    internal async Task<TResponse> TransactSessionAsync<TResponse>(
        ILlrpMessage request,
        TimeSpan? timeout,
        CancellationToken cancellationToken,
        LlrpResponseMatcher? responseMatcher = null,
        LlrpProtocolVersion? protocolVersion = null)
        where TResponse : class, ILlrpMessage
    {
        ArgumentNullException.ThrowIfNull(request);

        byte[] requestFrame = registry.EncodeMessage(protocolVersion ?? version(), request);
        return await TransactEncodedAsync<TResponse>(request, requestFrame, timeout, cancellationToken, responseMatcher).ConfigureAwait(false);
    }

    private async Task<TResponse> TransactEncodedAsync<TResponse>(
        ILlrpMessage request, byte[] requestFrame, TimeSpan? timeout, CancellationToken cancellationToken,
        LlrpResponseMatcher? responseMatcher = null)
        where TResponse : class, ILlrpMessage
    {
        ReadOnlyMemory<byte> responseFrame;
        try
        {
            responseFrame = await session
                .TransactAsync(
                    requestFrame,
                    responseMatcher ?? MatchesTypedResponse<TResponse>,
                    timeout,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException exception)
        {
            LlrpMessageHeader requestHeader = LlrpMessageHeader.Decode(requestFrame);
            throw new TimeoutException(
                $"The transaction with message identifier {requestHeader.MessageId} timed out. " +
                $"Request: {request.GetType().Name} (LLRP message type {requestHeader.MessageType}); " +
                $"expected response: {typeof(TResponse).Name}; no matching response frame was received before the timeout.",
                exception);
        }
        ILlrpMessage response = registry.DecodeMessage(responseFrame.Span);
        if (LlrpProtocolMessageFactory.TryCreateOperationException(request.GetType().Name, response, out LlrpReaderOperationException? error))
        {
            throw error!;
        }

        if (response.GetType() != typeof(TResponse))
        {
            throw new LlrpUnexpectedResponseException(
                request.GetType(),
                typeof(TResponse),
                response);
        }

        return (TResponse)response;
    }

    public async Task SendAsync<TMessage>(
        TMessage message,
        CancellationToken cancellationToken = default)
        where TMessage : ILlrpMessage
    {
        ArgumentNullException.ThrowIfNull(message);
        ensureReady();
        await connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        bool invalidate = false;
        try
        {
            ensureReady();
            byte[] frame = registry.EncodeMessage(version(), message);
            cancellationToken.ThrowIfCancellationRequested();
            invalidate = ProtocolResourceEffect.MayChangeResources(ProtocolResourceEffect.ValidateFrame(frame), version());
            await session.SendFrameAsync(frame, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (invalidate)
            {
                invalidateResources();
            }
            connection.OperationGate.Release();
        }
    }

    public async Task<ReadOnlyMemory<byte>> TransactRawAsync(
        ReadOnlyMemory<byte> requestFrame,
        LlrpResponseMatcher responseMatcher,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(responseMatcher);
        // Freeze caller memory so classification and transmission use exactly the same bytes.
        byte[] frame = requestFrame.ToArray();
        var header = ProtocolResourceEffect.ValidateFrame(frame);
        ensureReady();
        await connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        bool invalidate = false;
        try
        {
            ensureReady();
            cancellationToken.ThrowIfCancellationRequested();
            invalidate = ProtocolResourceEffect.MayChangeResources(header, version());
            return await session.TransactAsync(frame, (header, response) =>
            {
                using var callbackScope = connection.EnterExtensionCallback();
                return responseMatcher(header, response);
            }, timeout, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (invalidate)
            {
                invalidateResources();
            }
            connection.OperationGate.Release();
        }
    }

    public async Task SendRawAsync(
        ReadOnlyMemory<byte> frame,
        CancellationToken cancellationToken = default)
    {
        byte[] stableFrame = frame.ToArray();
        var header = ProtocolResourceEffect.ValidateFrame(stableFrame);
        ensureReady();
        await connection.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        bool invalidate = false;
        try
        {
            ensureReady();
            cancellationToken.ThrowIfCancellationRequested();
            invalidate = ProtocolResourceEffect.MayChangeResources(header, version());
            await session.SendFrameAsync(stableFrame, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (invalidate)
            {
                invalidateResources();
            }
            connection.OperationGate.Release();
        }
    }

    private bool MatchesTypedResponse<TResponse>(
        LlrpMessageHeader header,
        ReadOnlyMemory<byte> frame)
        where TResponse : class, ILlrpMessage
    {
        if (header.MessageType == 100)
        {
            return true;
        }

        try
        {
            return registry.DecodeMessage(frame.Span).GetType() == typeof(TResponse);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
