using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Messages;
using LlrpNet.Protocol.Registry;

namespace LlrpCli.Commands;

internal sealed record ProtocolFrameView(string Action, string ProtocolVersion, ushort MessageType, uint MessageId,
    uint MessageLength, string? Model, string RawHex, bool? ExactRoundtrip, PlanTreeField[] Fields, bool Truncated, string Message);

internal static class OfflineProtocolWorkflow
{
    private const int MaxFrameBytes = 128 * 1024;
    public static byte[] ParseFrame(string hex)
    {
        if (hex.Length > MaxFrameBytes * 3)
        {
            throw new CliUsageException("Frame input exceeds the interactive size limit.");
        }
        var bytes = ProtocolCodecTools.ParseHex(hex);
        if (bytes.Length > MaxFrameBytes)
        {
            throw new CliUsageException("Frame exceeds the interactive size limit.");
        }
        ProtocolCodecTools.DecodeExactHeader(bytes);
        return bytes;
    }

    public static ProtocolFrameView Run(string action, string[] args)
    {
        if (args.Length == 0)
        {
            throw new CliUsageException("A frame or supported message name is required.");
        }
        var registry = ProtocolCodecTools.CreateRegistry();
        if (action == "encode")
        {
            var frame = Encode(registry, args);
            return Describe(registry, "encode", frame, null);
        }
        var input = ParseFrame(args[0]);
        if (action == "edit")
        {
            if (args.Length < 2)
            {
                throw new CliUsageException("Supply a typed edit transaction.");
            }
            var header = ProtocolCodecTools.DecodeExactHeader(input);
            var message = registry.DecodeMessage(input);
            if (message is UnknownMessage or RawCustomMessage || !input.AsSpan().SequenceEqual(registry.EncodeMessage(header.Version, message)))
            {
                throw new CliUsageException("Only exactly round-trippable known frames can be edited; original raw bytes are not rewritten.");
            }
            var next = PlanParameterTree.EditMessage(registry, header.Version, message, args[1..]);
            return Describe(registry, action, registry.EncodeMessage(header.Version, next), null);
        }
        if (args.Length != 1 && !(action == "tree" && args.Length == 2))
        {
            throw new CliUsageException("Unexpected protocol arguments.");
        }
        return Describe(registry, action, input, args.Length == 2 ? args[1] : null);
    }

    internal static ProtocolFrameView Describe(ILlrpCodecRegistryReader registry, string action, byte[] frame, string? path)
    {
        if (frame.Length > MaxFrameBytes)
        {
            throw new CliUsageException("Frame exceeds the interactive size limit.");
        }
        var header = ProtocolCodecTools.DecodeExactHeader(frame);
        string hex = Convert.ToHexString(frame);
        if (action == "inspect")
        {
            return new(action, header.Version.ToString(), header.MessageType, header.MessageId, header.MessageLength, null, hex, null, [], false,
                "Exact header and length; payload not decoded.");
        }
        var message = registry.DecodeMessage(frame);
        bool? exact = null;
        try
        {
            exact = frame.AsSpan().SequenceEqual(registry.EncodeMessage(header.Version, message));
        }
        catch (Exception ex) when (ex is ArgumentException or LlrpProtocolException or InvalidOperationException or NotSupportedException)
        {
            exact = false;
        }
        var tree = action is "tree" or "decode" or "edit" ? PlanParameterTree.ProjectMessage(header.Version, message, path) : new PlanTreeView([], false);
        bool known = message is not (UnknownMessage or RawCustomMessage);
        return new(action, header.Version.ToString(), header.MessageType, header.MessageId, header.MessageLength, message.GetType().Name, hex, exact,
            tree.Fields.Select(f => f with { Editable = f.Editable && known && exact == true }).ToArray(), tree.Truncated,
            !known ? "Unknown message; original bytes preserved, no semantic validation."
                : action == "edit" ? "New typed frame encoded locally; original input unchanged."
                : "Decoded locally; no device acceptance check.");
    }

    internal static byte[] Encode(ILlrpCodecRegistryReader registry, string[] args)
    {
        var version = LlrpProtocolVersion.Version101;
        uint messageId = 1;
        uint? roSpecId = null;
        string requestedData = "All";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || !seen.Add(args[i]) || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new CliUsageException("Missing or duplicate encode option.");
            }
            string value = args[i + 1];
            switch (args[i].ToLowerInvariant())
            {
                case "--llrp":
                    if (!ProtocolCodecTools.TryParseLlrpVersion(value, out version))
                    {
                        throw new CliUsageException("Invalid LLRP version.");
                    }
                    break;
                case "--message-id": messageId = ProtocolCodecTools.ParseUInt32(value, "--message-id"); break;
                case "--rospec-id": roSpecId = ProtocolCodecTools.ParseUInt32(value, "--rospec-id"); break;
                case "--requested-data": requestedData = value; break;
                default: throw new CliUsageException("Unknown encode option.");
            }
        }
        return registry.EncodeMessage(version, ProtocolCodecTools.CreateEncodeMessage(args[0], version, messageId, roSpecId,
            ProtocolCodecTools.NormalizeRequestedData(args[0], version, requestedData)));
    }
}
