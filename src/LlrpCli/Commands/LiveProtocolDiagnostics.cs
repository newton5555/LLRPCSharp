using LlrpCli.Rendering;
using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Messages;
using Spectre.Console;

namespace LlrpCli.Commands;

/// <summary>
/// Handles protocol-only Live Shell commands that do not require a reader session.
/// </summary>
internal static class LiveProtocolDiagnostics
{
    public static void Inspect(string[] tokens, IAnsiConsole console)
    {
        if (tokens.Length != 2) { throw new CliUsageException("Usage: inspect <hex-frame>"); }

        OfflineProtocolTool.InspectFrame(tokens[1], console);
    }

    public static void Decode(string[] tokens, IAnsiConsole console)
    {
        if (tokens.Length < 2)
        {
            console.MarkupLine("[red]Usage:[/] decode <hex-frame|pcapng-file> [--output text|summary|json] [--message-type NUMBER]");
            return;
        }

        string target = tokens[1];
        string outputFormat = "text";
        ushort? messageTypeFilter = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 2; index < tokens.Length; index++)
        {
            if (!seen.Add(tokens[index])) { throw new CliUsageException("Duplicate decode option."); }
            if (index + 1 < tokens.Length && tokens[index].Equals("--output", StringComparison.OrdinalIgnoreCase))
            {
                outputFormat = tokens[++index];
                continue;
            }

            if (index + 1 < tokens.Length && tokens[index].Equals("--message-type", StringComparison.OrdinalIgnoreCase))
            {
                messageTypeFilter = Helpers.ParseUInt16(tokens[++index], "--message-type");
                continue;
            }

            throw new CliUsageException("Usage: decode <hex-frame|pcapng-file> [--output text|summary|json] [--message-type NUMBER]");
        }

        outputFormat = outputFormat.ToLowerInvariant();
        if (outputFormat is not ("text" or "summary" or "json") || messageTypeFilter > 1023)
        {
            throw new CliUsageException("Invalid decode output or message type (0..1023).");
        }
        byte[]? capture = OfflineProtocolTool.TryReadPcapNg(target);
        if (capture is not null)
        {
            OfflineProtocolTool.DecodePcap(target, capture, outputFormat, console, null, messageTypeFilter);
            return;
        }

        if (messageTypeFilter.HasValue) { throw new CliUsageException("--message-type is supported only for pcapng captures."); }
        OfflineProtocolTool.DecodeFrame(target, console, outputFormat);
    }

    public static void Validate(string[] tokens, IAnsiConsole console)
    {
        if (tokens.Length != 2) { throw new CliUsageException("Usage: validate <hex-frame>"); }

        OfflineProtocolTool.ValidateFrame(tokens[1], console);
    }

    public static void Encode(string[] tokens, IAnsiConsole console)
    {
        if (tokens.Length < 2)
        {
            console.MarkupLine("[red]Usage:[/] encode <message-name> [[--llrp VERSION]] [[--message-id ID]] [[--rospec-id ID]] [[--requested-data DATA]]");
            return;
        }

        string messageName = tokens[1];
        LlrpProtocolVersion version = LlrpProtocolVersion.Version101;
        uint messageId = 1;
        uint? roSpecId = null;
        string requestedData = "All";

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 2; index < tokens.Length; index += 2)
        {
            if (index + 1 >= tokens.Length || !seen.Add(tokens[index]) || tokens[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new CliUsageException("Missing or duplicate encode option.");
            }

            if (tokens[index].Equals("--llrp", StringComparison.OrdinalIgnoreCase))
            {
                if (!Helpers.TryParseLlrpVersion(tokens[index + 1], out version))
                {
                    throw new CliUsageException("LLRP version must be auto, 1.0.1, 1.1, or 2.0.");
                }
            }
            else if (tokens[index].Equals("--message-id", StringComparison.OrdinalIgnoreCase))
            {
                messageId = Helpers.ParseUInt32(tokens[index + 1], "--message-id");
            }
            else if (tokens[index].Equals("--rospec-id", StringComparison.OrdinalIgnoreCase))
            {
                roSpecId = Helpers.ParseUInt32(tokens[index + 1], "--rospec-id");
            }
            else if (tokens[index].Equals("--requested-data", StringComparison.OrdinalIgnoreCase))
            {
                requestedData = tokens[index + 1];
            }
            else { throw new CliUsageException("Unknown encode option."); }
        }

        string normalizedRequestedData = ProtocolCodecTools.NormalizeRequestedData(messageName, version, requestedData);
        ILlrpMessage message = Helpers.CreateEncodeMessage(messageName, version, messageId, roSpecId, normalizedRequestedData);
        byte[] frame = Helpers.CreateRegistry().EncodeMessage(version, message);
        FrameRenderer.RenderEncodedHex(messageName, messageId, frame, console);
    }
}
