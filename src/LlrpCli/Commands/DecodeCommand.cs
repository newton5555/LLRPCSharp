using System.ComponentModel;
using System.Text.Json;
using LlrpCli.Rendering;
using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Messages;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LlrpCli.Commands;

public sealed class DecodeSettings : CommandSettings
{
    [CommandArgument(0, "<HEX_OR_PCAP>")]
    [Description("LLRP frame as hex, or a Wireshark .pcapng file path to decode all captured LLRP frames.")]
    public string Hex { get; init; } = string.Empty;

    [CommandOption("--output <FORMAT>")]
    [Description("Output format: json, text, or summary.")]
    [DefaultValue("json")]
    public string Output { get; init; } = "json";

    [CommandOption("--message-type <UINT16>")]
    [Description("Only decode captured LLRP messages whose message type (command code) equals this number.")]
    public string? MessageTypeRaw { get; init; }
}

public sealed class DecodeCommand : Command<DecodeSettings>
{
    private readonly IAnsiConsole _console;
    private readonly TextWriter _output;

    public DecodeCommand() : this(AnsiConsole.Console, Console.Out) { }

    public DecodeCommand(IAnsiConsole console, TextWriter output)
    {
        _console = console ?? AnsiConsole.Console;
        _output = output ?? TextWriter.Null;
    }

    protected override int Execute(CommandContext context, DecodeSettings settings, CancellationToken cancellationToken)
    {
        string format = settings.Output.Trim().ToLowerInvariant();
        if (format is not ("json" or "text" or "summary"))
        {
            throw new CliUsageException("--output must be json, text, or summary.");
        }
        byte[]? captureBytes = OfflineProtocolTool.TryReadPcapNg(settings.Hex);
        if (captureBytes is not null)
        {
            ushort? messageTypeFilter = settings.MessageTypeRaw is null
                ? null
                : Helpers.ParseUInt16(settings.MessageTypeRaw, "--message-type");
            if (messageTypeFilter > 1023) { throw new CliUsageException("--message-type must be 0..1023."); }
            OfflineProtocolTool.DecodePcap(settings.Hex, captureBytes, format, _console, _output, messageTypeFilter);
            return 0;
        }

        if (settings.MessageTypeRaw is not null)
        {
            throw new CliUsageException("--message-type is supported only for pcapng captures.");
        }
        OfflineProtocolTool.DecodeFrame(settings.Hex, _console, format, _output);

        return 0;
    }
}