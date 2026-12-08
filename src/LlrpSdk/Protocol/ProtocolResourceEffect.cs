using LlrpNet.Core.Protocol;
using V101Messages = LlrpNet.Protocol.Messages.V1_0_1;
using V11Messages = LlrpNet.Protocol.Messages.V1_1;
using V20Messages = LlrpNet.Protocol.Messages.V2_0;

namespace LlrpSdk;

/// <summary>Classifies the actual standard wire message, not the CLR type name.</summary>
internal static class ProtocolResourceEffect
{
    internal static bool MayChangeResources(LlrpMessageHeader header, LlrpProtocolVersion negotiatedVersion)
    {
        if (header.Version != negotiatedVersion)
        {
            return true;
        }

        // Use generated constants for each version. File names are not wire message numbers.
        // Unknown and vendor messages remain conservative. GET_REPORT and KEEPALIVE affect delivery.
        return header.Version switch
        {
            LlrpProtocolVersion.Version101 => header.MessageType is not (
                V101Messages.GET_READER_CAPABILITIES.MessageType or
                V101Messages.GET_ROSPECS.MessageType or
                V101Messages.GET_ACCESSSPECS.MessageType or
                V101Messages.GET_READER_CONFIG.MessageType or
                V101Messages.GET_REPORT.MessageType or
                V101Messages.KEEPALIVE.MessageType or
                V101Messages.KEEPALIVE_ACK.MessageType),
            LlrpProtocolVersion.Version11 => header.MessageType is not (
                V11Messages.GET_READER_CAPABILITIES.MessageType or
                V11Messages.GET_ROSPECS.MessageType or
                V11Messages.GET_ACCESSSPECS.MessageType or
                V11Messages.GET_READER_CONFIG.MessageType or
                V11Messages.GET_REPORT.MessageType or
                V11Messages.KEEPALIVE.MessageType or
                V11Messages.KEEPALIVE_ACK.MessageType or
                V11Messages.GET_SUPPORTED_VERSION.MessageType),
            LlrpProtocolVersion.Version20 => header.MessageType is not (
                V20Messages.GET_READER_CAPABILITIES.MessageType or
                V20Messages.GET_ROSPECS.MessageType or
                V20Messages.GET_ACCESSSPECS.MessageType or
                V20Messages.GET_READER_CONFIG.MessageType or
                V20Messages.GET_REPORT.MessageType or
                V20Messages.KEEPALIVE.MessageType or
                V20Messages.KEEPALIVE_ACK.MessageType or
                V20Messages.GET_SUPPORTED_VERSION.MessageType),
            _ => true
        };
    }

    internal static LlrpMessageHeader ValidateFrame(ReadOnlyMemory<byte> frame)
    {
        var header = LlrpMessageHeader.Decode(frame.Span);
        if (header.MessageLength != frame.Length)
        {
            throw new LlrpProtocolException(LlrpProtocolErrorCode.InvalidMessageLength,
                "The encoded message length does not match the supplied frame length.");
        }
        return header;
    }
}
