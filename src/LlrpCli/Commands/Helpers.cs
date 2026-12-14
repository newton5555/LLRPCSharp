using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Messages;
using LlrpNet.Protocol.Registry;

namespace LlrpCli.Commands;

public static class Helpers
{
    public static byte[] ParseHex(string value) => ProtocolCodecTools.ParseHex(value);
    public static uint ParseUInt32(string value, string option) => ProtocolCodecTools.ParseUInt32(value, option);
    public static ushort ParseUInt16(string value, string option) => ProtocolCodecTools.ParseUInt16(value, option);
    public static LlrpMessageHeader DecodeExactHeader(ReadOnlySpan<byte> frame) => ProtocolCodecTools.DecodeExactHeader(frame);
    public static LlrpCodecRegistry CreateRegistry() => ProtocolCodecTools.CreateRegistry();
    public static bool TryParseLlrpVersion(string? value, out LlrpProtocolVersion version) => ProtocolCodecTools.TryParseLlrpVersion(value, out version);
    public static string ParseRequestedData(LlrpProtocolVersion version, string raw) => ProtocolCodecTools.ParseRequestedData(version, raw);
    public static ILlrpMessage CreateEncodeMessage(string messageName, LlrpProtocolVersion version, uint messageId, uint? roSpecId, string requestedData) =>
        ProtocolCodecTools.CreateEncodeMessage(messageName, version, messageId, roSpecId, requestedData);
}
