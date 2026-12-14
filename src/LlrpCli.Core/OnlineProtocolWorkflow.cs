using LlrpCli;
using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Messages;
using LlrpSdk;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;
using V11 = LlrpNet.Protocol.Messages.V1_1;
using V20 = LlrpNet.Protocol.Messages.V2_0;

namespace LlrpCli.Commands;

internal sealed record OnlineProtocolView(string Action, string Outcome, ProtocolFrameView Request, ProtocolFrameView? Response,
    string? Confirmation, string Observation, bool ReviewRequired, bool ResponseExact, string Message, ProtocolResponseStatus? Status = null, string? Authorization = null, string? Risk = null);
internal sealed record ProtocolResponseStatus(ushort Code, string Name, string Description);

internal sealed class OnlineProtocolWorkflow(OperationConfirmation? ledger = null)
{
    private readonly OperationConfirmation confirmations = ledger ?? new();
    public void Invalidate() => confirmations.Invalidate();

    public async Task<OnlineProtocolView> RequestAsync(LlrpReader reader, string[] args, CancellationToken token)
    {
        Invalidate();
        if (args.Length == 0)
        {
            throw new CliUsageException("protocol request get-rospecs|get-accessspecs|get-reader-capabilities|get-reader-config");
        }
        string name = args[0].ToLowerInvariant();
        if (name is not ("get-rospecs" or "get-accessspecs" or "get-reader-capabilities" or "get-reader-config"))
        {
            throw new CliUsageException("Use a supported typed query; other exact frames use protocol transact.");
        }
        var version = reader.NegotiatedVersion;
        string requestedData = "All";
        ushort antenna = 0, gpi = 0, gpo = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || !seen.Add(args[i]))
            {
                throw new CliUsageException("Missing or duplicate query option.");
            }
            switch (args[i].ToLowerInvariant())
            {
                case "--requested-data" when name is "get-reader-config" or "get-reader-capabilities":
                    requestedData = args[i + 1]; break;
                case "--antenna" when name == "get-reader-config":
                    antenna = ProtocolCodecTools.ParseUInt16(args[i + 1], "--antenna"); break;
                case "--gpi" when name == "get-reader-config":
                    gpi = ProtocolCodecTools.ParseUInt16(args[i + 1], "--gpi"); break;
                case "--gpo" when name == "get-reader-config":
                    gpo = ProtocolCodecTools.ParseUInt16(args[i + 1], "--gpo"); break;
                default: throw new CliUsageException("Option is not supported for this query: " + args[i]);
            }
        }
        requestedData = ProtocolCodecTools.NormalizeRequestedData(name, version, requestedData);
        uint id = reader.Protocol.NextMessageId();
        var request = name == "get-reader-config" ? ProtocolCodecTools.CreateConfigQuery(version, id, requestedData, antenna, gpi, gpo)
            : ProtocolCodecTools.CreateEncodeMessage(name, version, id, null, requestedData);
        var requestView = Describe(reader, reader.Registry.EncodeMessage(version, request));
        ILlrpMessage response = request switch
        {
            V101.GET_ROSPECS => await reader.Protocol.TransactAsync<V101.GET_ROSPECS_RESPONSE>(request, cancellationToken: token),
            V11.GET_ROSPECS => await reader.Protocol.TransactAsync<V11.GET_ROSPECS_RESPONSE>(request, cancellationToken: token),
            V20.GET_ROSPECS => await reader.Protocol.TransactAsync<V20.GET_ROSPECS_RESPONSE>(request, cancellationToken: token),
            V101.GET_READER_CAPABILITIES => await reader.Protocol.TransactAsync<V101.GET_READER_CAPABILITIES_RESPONSE>(request, cancellationToken: token),
            V11.GET_READER_CAPABILITIES => await reader.Protocol.TransactAsync<V11.GET_READER_CAPABILITIES_RESPONSE>(request, cancellationToken: token),
            V20.GET_READER_CAPABILITIES => await reader.Protocol.TransactAsync<V20.GET_READER_CAPABILITIES_RESPONSE>(request, cancellationToken: token),
            V101.GET_ACCESSSPECS => await reader.Protocol.TransactAsync<V101.GET_ACCESSSPECS_RESPONSE>(request, cancellationToken: token),
            V11.GET_ACCESSSPECS => await reader.Protocol.TransactAsync<V11.GET_ACCESSSPECS_RESPONSE>(request, cancellationToken: token),
            V20.GET_ACCESSSPECS => await reader.Protocol.TransactAsync<V20.GET_ACCESSSPECS_RESPONSE>(request, cancellationToken: token),
            V101.GET_READER_CONFIG => await reader.Protocol.TransactAsync<V101.GET_READER_CONFIG_RESPONSE>(request, cancellationToken: token),
            V11.GET_READER_CONFIG => await reader.Protocol.TransactAsync<V11.GET_READER_CONFIG_RESPONSE>(request, cancellationToken: token),
            V20.GET_READER_CONFIG => await reader.Protocol.TransactAsync<V20.GET_READER_CONFIG_RESPONSE>(request, cancellationToken: token),
            _ => throw new CliUsageException("Unsupported typed query."),
        };
        // The SDK typed API returns a decoded response, not its original wire bytes.
        var responseView = Describe(reader, reader.Registry.EncodeMessage(version, response));
        var status = ReadStatus(response);
        string outcome = status is { Code: 0 } ? "response" : "error_response";
        return new("request", outcome, requestView, responseView, null, reader.ObservedState.ToString(), false, false,
            outcome == "response" ? "Typed response matched; LLRPStatus success. Hex is re-encoded, not an exact wire capture."
                : "Typed response rejected or missing LLRPStatus. Hex is re-encoded.", status);
    }

    public async Task<OnlineProtocolView> RawAsync(LlrpReader reader, string action, string[] args,
        ExpertMutationReview review, bool localSession, bool planReview, CancellationToken token)
    {
        var parsed = OperationConfirmation.Parse(args);
        var values = parsed.Values;
        var supplied = parsed.Token;
        bool transact = action == "transact";
        if (values.Length != (transact ? 3 : 1) || transact && values[1] != "--response-type")
        {
            throw new CliUsageException(transact ? "protocol transact <hex> --response-type N [--confirm TOKEN]" :
                "protocol send <hex> [--confirm TOKEN]");
        }
        var frame = OfflineProtocolWorkflow.ParseFrame(values[0]);
        var header = ProtocolCodecTools.DecodeExactHeader(frame);
        if (header.Version != reader.NegotiatedVersion || header.MessageId == 0)
        {
            throw new CliUsageException("Frame version must equal negotiated version and message ID must be nonzero. Bytes are never rewritten.");
        }
        ushort responseType = transact ? ProtocolCodecTools.ParseUInt16(values[2], "--response-type") : (ushort)0;
        if (transact && responseType is 0 or > 1023)
        {
            throw new CliUsageException("Expected response type must be 1..1023.");
        }
        // Classify by registered generated CLR type and matching response type, never by a short model name.
        // A custom parameter on a standard query may have unknown vendor effects.
        var requestView = Describe(reader, frame);
        var decodedRequest = Decode(reader, frame);
        var expectedType = ReadOnlyResponseType(decodedRequest);
        bool readOnly = transact && requestView.ExactRoundtrip == true && expectedType == responseType;
        // Do not let the raw route bypass the not-yet-implemented strong destructive confirmation
        // or the SDK's connection lifecycle owner. Targeted ordinary resource changes remain expert operations.
        if (IsLifecycleOrStrongDestructive(header, decodedRequest))
        {
            throw new CliUsageException("Raw lifecycle or bulk destructive operation is not admitted; use the dedicated workflow.");
        }
        if (!readOnly)
        {
            review.EnsureReady();
            if (localSession || planReview || reader.AppliedInventory is not null || reader.OperationState != ReaderOperationState.Idle)
            {
                throw new InvalidOperationException("End local inventory and release managed resources before uncertain raw protocol operations.");
            }
        }
        if (header.MessageType is V101.ADD_ACCESSSPEC.MessageType or V101.ENABLE_ACCESSSPEC.MessageType or V101.ENABLE_ROSPEC.MessageType)
        {
            throw new CliUsageException("Use the dedicated resource draft/enable workflow to review embedded access effects.");
        }
        if (header.MessageType == V101.START_ROSPEC.MessageType && decodedRequest is null)
        {
            throw new CliUsageException("An undecodable activation frame is not admitted.");
        }
        var linked = header.MessageType == V101.START_ROSPEC.MessageType
            ? await reader.ObserveResourcesAsync(token) : null;
        if (linked is not null && (reader.ObservedState != ReaderObservedState.Synchronized ||
            linked.AccessSpecs.Any(p => EmbeddedAccessConfirmation.Describe(p).Risk != OperationRisk.Direct.ToString())))
        {
            throw new CliUsageException("Use rospec start or run to review embedded access operations.");
        }
        bool knownRoutine = ReadOnlyResponseType(decodedRequest) is not null || decodedRequest is
            V101.START_ROSPEC or V11.START_ROSPEC or V20.START_ROSPEC or
            V101.STOP_ROSPEC or V11.STOP_ROSPEC or V20.STOP_ROSPEC or
            V101.DISABLE_ROSPEC or V11.DISABLE_ROSPEC or V20.DISABLE_ROSPEC or
            V101.DISABLE_ACCESSSPEC or V11.DISABLE_ACCESSSPEC or V20.DISABLE_ACCESSSPEC or
            V101.DELETE_ROSPEC or V11.DELETE_ROSPEC or V20.DELETE_ROSPEC or
            V101.DELETE_ACCESSSPEC or V11.DELETE_ACCESSSPEC or V20.DELETE_ACCESSSPEC;
        var risk = requestView.ExactRoundtrip != true || !knownRoutine ? OperationRisk.Strong : OperationRisk.Review;
        string? phrase = risk == OperationRisk.Strong ? "IRREVERSIBLE PROTOCOL " + header.MessageId : null;
        var binding = new { reader.OperationState, reader.ObservedState,
            Access = linked?.AccessSpecs.OrderBy(p => ExpertResourceDefinition.Identity(reader.NegotiatedVersion, false, p).Id)
                .Select(p => Convert.ToHexString(reader.Registry.EncodeParameter(reader.NegotiatedVersion, p))).ToArray() };
        if (!readOnly && supplied is null)
        {
            var challenge = confirmations.Issue(reader.ConnectionId, "protocol." + action, values, risk, binding, phrase);
            return new(action, "preview", requestView, null, challenge.Token, reader.ObservedState.ToString(), false, false,
                "Raw effect not proven read-only. Review exact bytes and expected response type before confirming. Resource review required after transmission.", Authorization: challenge.Authorization, Risk: risk.ToString());
        }
        if (!readOnly && !confirmations.Consume(reader.ConnectionId, "protocol." + action, values, risk, binding, supplied, parsed.Authorization))
        {
            throw new CliUsageException("Confirmation missing, stale, used or mismatched. Request a new preview.");
        }
        if (readOnly)
        {
            Invalidate();
            if (supplied is not null)
            {
                throw new CliUsageException("Read-only query does not require confirmation.");
            }
        }
        token.ThrowIfCancellationRequested();
        if (!readOnly)
        {
            // Even a successfully sent raw frame cannot establish resulting resource authority.
            review.RequireReview("Protocol", header.MessageId, action);
        }
        ProtocolFrameView? responseView = null;
        ProtocolResponseStatus? status = null;
        if (transact)
        {
            var response = await reader.Protocol.TransactRawAsync(frame,
                (h, _) => h.Version == header.Version && h.MessageId == header.MessageId &&
                    (h.MessageType == responseType || h.MessageType == 100), cancellationToken: token);
            byte[] bytes = response.ToArray();
            responseView = Describe(reader, bytes);
            status = ReadStatus(Decode(reader, bytes));
        }
        else
        {
            await reader.Protocol.SendRawAsync(frame, token);
        }
        bool error = responseView?.MessageType == 100 || status is { Code: not 0 } || readOnly && status is null;
        string outcome = error ? "error_response" : !transact ? "sent" : status is null ? "response_unverified" : "response";
        return new(action, outcome, requestView, responseView, null,
            reader.ObservedState.ToString(), review.NeedsReview, responseView is not null,
            error ? "Reader rejected request or required status unavailable; exact response retained."
                : !transact ? "Exact bytes sent; no response or execution outcome verified."
                : status is null ? "Exact correlated response received; execution status unavailable."
                : "Exact correlated response received; LLRPStatus success does not establish resource ownership.", status);
    }

    internal static ushort? ReadOnlyResponseType(ILlrpMessage? message) => message switch
    {
        V101.GET_ROSPECS => V101.GET_ROSPECS_RESPONSE.MessageType,
        V11.GET_ROSPECS => V11.GET_ROSPECS_RESPONSE.MessageType,
        V20.GET_ROSPECS => V20.GET_ROSPECS_RESPONSE.MessageType,
        V101.GET_ACCESSSPECS => V101.GET_ACCESSSPECS_RESPONSE.MessageType,
        V11.GET_ACCESSSPECS => V11.GET_ACCESSSPECS_RESPONSE.MessageType,
        V20.GET_ACCESSSPECS => V20.GET_ACCESSSPECS_RESPONSE.MessageType,
        V101.GET_READER_CAPABILITIES { CustomItems.Count: 0 } => V101.GET_READER_CAPABILITIES_RESPONSE.MessageType,
        V11.GET_READER_CAPABILITIES { CustomItems.Count: 0 } => V11.GET_READER_CAPABILITIES_RESPONSE.MessageType,
        V20.GET_READER_CAPABILITIES { CustomItems.Count: 0 } => V20.GET_READER_CAPABILITIES_RESPONSE.MessageType,
        V101.GET_READER_CONFIG { CustomItems.Count: 0 } => V101.GET_READER_CONFIG_RESPONSE.MessageType,
        V11.GET_READER_CONFIG { CustomItems.Count: 0 } => V11.GET_READER_CONFIG_RESPONSE.MessageType,
        V20.GET_READER_CONFIG { CustomItems.Count: 0 } => V20.GET_READER_CONFIG_RESPONSE.MessageType,
        _ => null,
    };

    private static bool IsLifecycleOrStrongDestructive(LlrpMessageHeader header, ILlrpMessage? message)
    {
        // The standard wire identities for these requests are stable across the supported versions.
        // Block an undecodable destructive/configuration frame too; never assume benign intent.
        if (header.MessageType is V101.CLOSE_CONNECTION.MessageType or V11.SET_PROTOCOL_VERSION.MessageType)
        {
            return true;
        }
        return message switch
        {
            V101.DELETE_ROSPEC { ROSpecID: 0 } or V11.DELETE_ROSPEC { ROSpecID: 0 } or V20.DELETE_ROSPEC { ROSpecID: 0 }
                or V101.DELETE_ACCESSSPEC { AccessSpecID: 0 } or V11.DELETE_ACCESSSPEC { AccessSpecID: 0 } or V20.DELETE_ACCESSSPEC { AccessSpecID: 0 }
                or V101.SET_READER_CONFIG { ResetToFactoryDefault: true } or V11.SET_READER_CONFIG { ResetToFactoryDefault: true }
                or V20.SET_READER_CONFIG { ResetToFactoryDefault: true } => true,
            null => header.MessageType is V101.DELETE_ROSPEC.MessageType or V101.DELETE_ACCESSSPEC.MessageType or V101.SET_READER_CONFIG.MessageType,
            _ => false,
        };
    }

    private static ILlrpMessage? Decode(LlrpReader reader, byte[] frame)
    {
        try
        {
            return reader.Registry.DecodeMessage(frame);
        }
        catch (Exception ex) when (ex is ArgumentException or LlrpProtocolException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    internal static ProtocolResponseStatus? ReadStatus(ILlrpMessage? message)
    {
        // Generated standard responses expose a direct LLRPStatus record. Do not search nested
        // parameters or interpret arbitrary vendor fields as standard status.
        if (message is null || message.GetType().Namespace is not ("LlrpNet.Protocol.Messages.V1_0_1" or
            "LlrpNet.Protocol.Messages.V1_1" or "LlrpNet.Protocol.Messages.V2_0"))
        {
            return null;
        }
        var status = message.GetType().GetProperty("LLRPStatus")?.GetValue(message);
        return status switch
        {
            P101.LLRPStatus s => new((ushort)s.StatusCode, s.StatusCode.ToString(), Bound(s.ErrorDescription)),
            P11.LLRPStatus s => new((ushort)s.StatusCode, s.StatusCode.ToString(), Bound(s.ErrorDescription)),
            P20.LLRPStatus s => new((ushort)s.StatusCode, s.StatusCode.ToString(), Bound(s.ErrorDescription)),
            _ => null,
        };
        static string Bound(string value) => value.Length <= 2048 ? value : value[..2048];
    }

    private static ProtocolFrameView Describe(LlrpReader reader, byte[] frame)
    {
        try
        {
            return OfflineProtocolWorkflow.Describe(reader.Registry, "decode", frame, null);
        }
        catch (Exception ex) when (ex is ArgumentException or LlrpProtocolException or InvalidOperationException or NotSupportedException)
        {
            return OfflineProtocolWorkflow.Describe(reader.Registry, "inspect", frame, null) with
            {
                Message = "Payload not decoded: " + ex.Message,
            };
        }
    }
}
