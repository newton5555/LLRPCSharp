using System.ComponentModel;
using System.Text.Json;
using LlrpCli.Rendering;
using LlrpCli.Terminal;
using LlrpNet.Core.Diagnostics;
using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Enumerations.V1_0_1;
using LlrpNet.Protocol.Messages;
using LlrpNet.Protocol.Messages.V1_0_1;
using LlrpNet.Protocol.Parameters.V1_0_1;
using LlrpSdk;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LlrpCli.Commands;

public sealed class LiveSettings : CommandSettings
{
    [CommandOption("--host <HOST>")]
    [Description("Optional LLRP Reader host to connect automatically on startup.")]
    public string? Host { get; init; }

    [CommandOption("--port <PORT>")]
    [Description("Optional TCP port for automatic connection.")]
    [DefaultValue(5084)]
    public int Port { get; init; } = 5084;

    [CommandOption("--llrp <VERSION>")]
    [Description("Protocol version policy for automatic connection: auto, 1.0.1, 1.1, or 2.0.")]
    [DefaultValue("auto")]
    public string LlrpVersion { get; init; } = "auto";

    [CommandOption("--vendor <VENDOR>")]
    [Description("Vendor extensions mode for automatic connection: auto, impinj, seuic, zebra, or none.")]
    [DefaultValue("auto")]
    public string Vendor { get; init; } = "auto";
}

public sealed class LiveCommand : AsyncCommand<LiveSettings>
{
    private readonly IAnsiConsole _console;
    private readonly LiveSessionContext _session = new();
    private readonly LiveInventoryHandler _inventoryHandler;
    private readonly LiveMonitorHandler _monitorHandler;
    private readonly LiveConnectionHandler _connectionHandler;
    private readonly LiveTagAccessHandler _tagAccessHandler;
    private readonly LiveSettingsHandler _settingsHandler;

    public LiveCommand() : this(AnsiConsole.Console) { }

    public LiveCommand(IAnsiConsole console)
    {
        _console = console ?? AnsiConsole.Console;
        _monitorHandler = new LiveMonitorHandler(_console, _session);
        _inventoryHandler = new LiveInventoryHandler(_console, _session, _monitorHandler);
        _connectionHandler = new LiveConnectionHandler(_console, _session, _inventoryHandler);
        _tagAccessHandler = new LiveTagAccessHandler(_console, _session);
        _settingsHandler = new LiveSettingsHandler(_console, _session);
    }

    protected override async Task<int> ExecuteAsync(CommandContext context, LiveSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            RenderBanner();

            if (!string.IsNullOrWhiteSpace(settings.Host))
            {
                if (!CliConnectionOptions.TryCreate(
                    settings.Host,
                    settings.Port,
                    settings.LlrpVersion,
                    settings.Vendor,
                    out CliConnectionOptions options,
                    out string error))
                {
                    _console.MarkupLine($"[bold red]✖ Invalid connection option:[/] {Markup.Escape(error)}");
                }
                else
                {
                    await ConnectToReaderAsync(options, cancellationToken);
                }
            }

            using var editor = new TerminalLineEditor();

            while (!cancellationToken.IsCancellationRequested)
            {
                bool isConnected = _session.Reader?.IsConnected == true;
                string promptState = isConnected
                    ? $"[deepskyblue1 bold]📡 llrp[/] [springgreen2]({Markup.Escape(_session.Host ?? "")}:{_session.Port})[/] [bold cyan]>[/]"
                    : "[deepskyblue1 bold]📡 llrp[/] [grey](disconnected)[/] [bold cyan]>[/]";

                LineReadResult readResult = editor.ReadLine(
                    promptState,
                    (text, cursor) => CommandCatalog.Assist(text, cursor, isConnected));

                if (readResult.Text is null)
                {
                    break;
                }

                if (readResult.Cancelled || string.IsNullOrWhiteSpace(readResult.Text))
                {
                    continue;
                }

                string line = readResult.Text.Trim();
                try
                {
                    string[] tokens = LiveCommandParser.Tokenize(line);
                    if (tokens.Length == 0)
                    {
                        continue;
                    }

                    CommandSpec? command = CommandCatalog.Find(tokens[0]);
                    if (command?.Route == LiveCommandRoute.Exit)
                    {
                        if (tokens.Length != 1) { throw new CliUsageException("Usage: exit"); }
                        _console.MarkupLine("[grey]Exiting live mode... Bye![/]");
                        break;
                    }

                    if (command?.RequiresConnection == true && !_session.IsConnected)
                    {
                        throw new CliUsageException("Not connected. Run 'connect <host>' first.");
                    }
                    if (command is null)
                    {
                        await HandleUnknownInputAsync(tokens, cancellationToken);
                    }
                    else
                    {
                        switch (command.Route)
                        {
                            case LiveCommandRoute.Connect:
                                await HandleConnectAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.Disconnect:
                                if (tokens.Length != 1) { throw new CliUsageException("Usage: disconnect"); }
                                await _connectionHandler.DisconnectAsync(cancellationToken);
                                break;
                            case LiveCommandRoute.Reconnect:
                                if (tokens.Length != 1)
                                {
                                    throw new CliUsageException("Usage: reconnect");
                                }
                                if (await _connectionHandler.ReconnectAsync(cancellationToken))
                                {
                                    await HandleStatusAsync(["status"], cancellationToken);
                                }
                                break;
                            case LiveCommandRoute.Status:
                                await HandleStatusAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.Capabilities:
                                await HandleCapsAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.Inventory:
                                await _inventoryHandler.HandleAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.Plan:
                                await new LivePlanHandler(_console, _session).HandleAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.Monitor:
                                await _monitorHandler.HandleAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.Frames:
                                HandleFrames(tokens);
                                break;
                            case LiveCommandRoute.RoSpec:
                                await new LiveExpertHandler(_console, _session).HandleAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.AccessSpec:
                                await new LiveExpertHandler(_console, _session).HandleAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.Settings:
                                await _settingsHandler.HandleAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.Configuration:
                                await new LiveConfigurationHandler(_console, _session).HandleAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.Gpio:
                                await new LiveGpioHandler(_console, _session).HandleAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.TagAccess:
                                await _tagAccessHandler.HandleAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.Raw:
                                await HandleRawAsync(tokens, cancellationToken);
                                break;
                            case LiveCommandRoute.Synchronize:
                                if (tokens.Length != 1) { throw new CliUsageException("Usage: sync"); }
                                await HandleObserveResourcesAsync(cancellationToken);
                                break;
                            case LiveCommandRoute.Inspect:
                                LiveProtocolDiagnostics.Inspect(tokens, _console);
                                break;
                            case LiveCommandRoute.Decode:
                                LiveProtocolDiagnostics.Decode(tokens, _console);
                                break;
                            case LiveCommandRoute.Validate:
                                LiveProtocolDiagnostics.Validate(tokens, _console);
                                break;
                            case LiveCommandRoute.Encode:
                                LiveProtocolDiagnostics.Encode(tokens, _console);
                                break;
                            case LiveCommandRoute.Clear:
                                if (tokens.Length != 1) { throw new CliUsageException("Usage: clear"); }
                                _console.Clear();
                                RenderBanner();
                                break;
                            case LiveCommandRoute.Help:
                                if (tokens.Length > 2) { throw new CliUsageException("Usage: help [command]"); }
                                if (tokens.Length > 1)
                                {
                                    RenderCommandHelp(tokens[1]);
                                }
                                else
                                {
                                    RenderHelp();
                                }
                                break;
                            default:
                                throw new InvalidOperationException($"Unsupported live command route '{command.Route}'.");
                        }
                    }
                }
                catch (LlrpResourceConflictException exception)
                {
                    _console.MarkupLine($"[bold red]Resource conflict ({exception.Reason}):[/] {Markup.Escape(exception.Message)}");
                    _console.MarkupLine($"ROSpec IDs: {string.Join(',', exception.RoSpecIds)}; AccessSpec IDs: {string.Join(',', exception.AccessSpecIds)}");
                    _console.MarkupLine("[yellow]Inspect actual resources with sync before resolving the conflict.[/]");
                }
                catch (LlrpResourceCapacityException exception)
                {
                    _console.MarkupLine($"[bold red]Resource capacity failed:[/] {Markup.Escape(exception.Message)}");
                    if (exception.TakeoverPolicy == ResourceTakeoverPolicy.PreserveForeign)
                    {
                        _console.MarkupLine("[yellow]Retry the managed command with --replace-all when replacing foreign resources is intended.[/]");
                    }
                }
                catch (Exception ex)
                {
                    _console.MarkupLine($"[red]Error:[/] {Markup.Escape(ex.Message)}");
                }

                _console.WriteLine();
            }

            return 0;
        }
        finally
        {
            await _connectionHandler.DisposeAsync();
        }
    }

    private async Task HandleUnknownInputAsync(string[] tokens, CancellationToken cancellationToken)
    {
        string verb = tokens[0].ToLowerInvariant();
        if (tokens.Length == 1 && (verb.Contains('.') || verb == "localhost" || verb == "127.0.0.1"))
        {
            await ConnectToReaderAsync(
                new CliConnectionOptions(
                    tokens[0],
                    5084,
                    LlrpProtocolVersionPolicy.Auto,
                    VendorExtensionMode.Auto),
                cancellationToken);
            return;
        }

        _console.MarkupLine($"[red]Unknown command '{Markup.Escape(tokens[0])}'.[/] Type [cyan1]help[/] for available commands.");
    }

    private async Task HandleConnectAsync(string[] tokens, CancellationToken cancellationToken)
    {
        if (tokens.Length < 2)
        {
            string host = _console.Prompt(
                new TextPrompt<string>("[grey]Enter Reader Host/IP:[/]")
                    .DefaultValue("127.0.0.1"));
            await ConnectToReaderAsync(
                new CliConnectionOptions(
                    host,
                    5084,
                    LlrpProtocolVersionPolicy.Auto,
                    VendorExtensionMode.Auto),
                cancellationToken);
            return;
        }

        await ConnectToReaderAsync(LiveCommandParser.ParseConnect(tokens), cancellationToken);
    }

    private async Task ConnectToReaderAsync(
        CliConnectionOptions options,
        CancellationToken cancellationToken)
    {
        if (await _connectionHandler.ConnectAsync(options, cancellationToken))
        {
            await HandleStatusAsync(["status"], cancellationToken);
        }
    }

    private async Task HandleStatusAsync(string[] tokens, CancellationToken cancellationToken)
    {
        bool full = tokens.Length == 2 && tokens[1].Equals("--full", StringComparison.OrdinalIgnoreCase);
        if (tokens.Length > 2 || (tokens.Length == 2 && !full))
        {
            throw new CliUsageException("Usage: status [--full]");
        }

        if (_session.Reader is null || !_session.Reader.IsConnected)
        {
            _console.MarkupLine("[yellow]Status:[/] [red]Disconnected[/]");
            return;
        }

        var table = new Table();
        table.AddColumn("[bold grey70]Property[/]");
        table.AddColumn("[bold grey70]Value[/]");

        table.AddRow("Host", $"[cyan1]{Markup.Escape(_session.Host ?? "")}:{_session.Port}[/]");
        table.AddRow("Connection State", $"[springgreen2]{_session.Reader.ConnectionState}[/]");
        table.AddRow("Connection ID", $"[white]{_session.Reader.ConnectionId}[/]");
        table.AddRow("LLRP Version", $"[white]{_session.Reader.NegotiatedVersion}[/]");
        var runtime = _session.Reader.RuntimeState;
        var observed = _session.Reader.ResourceObservation;
        table.AddRow("Operation State", $"[white]{runtime.Operation}[/]");
        table.AddRow("Resource Mode", $"[white]{runtime.ResourceMode}[/]");
        table.AddRow("Observed Resources", $"[white]{observed.State}[/]");
        table.AddRow("Foreign Resources", observed.HasForeignResources switch { true => "yes", false => "no", null => "unknown" });
        table.AddRow("Confirmed Deployment", _session.Reader.AppliedInventory?.RoSpecId.ToString() ?? "none");
        table.AddRow("Access Enablement Mismatch", observed.State == ReaderObservedState.Synchronized && observed.Snapshot is { HasManagedInventory: true } observedGraph
            ? (observedGraph.HasManagedAccessStateMismatch ? "yes" : "no") : "unknown");

        if (_session.Reader.Identity is { } identity)
        {
            table.AddRow("Manufacturer ID", $"[cyan1]{identity.ManufacturerId}[/]");
            table.AddRow("Model ID", $"[springgreen2]{identity.ModelId}[/]");
            table.AddRow("Firmware Version", $"[yellow]{Markup.Escape(identity.FirmwareVersion)}[/]");
        }

        string extensionsText = _session.Reader.Extensions.Count == 0
            ? "[yellow]None (Standard LLRP)[/]"
            : $"[springgreen2]{string.Join(", ", _session.Reader.Extensions.Select(static ext => ext.Id))}[/]";
        table.AddRow("Active Extensions", extensionsText);

        if (_session.FrameObserver != null)
        {
            table.AddRow("Total Captured Frames", $"[deepskyblue1]{_session.FrameObserver.CapturedFrames.Count}[/]");
        }

        var panel = new Panel(table)
            .Header("[bold deepskyblue1] ACTIVE SESSION STATUS [/]")
            .Border(BoxBorder.Rounded);

        _console.Write(panel);
        if (full)
        {
            ReaderSettingsSnapshot snapshot = await _session.Reader.QuerySettingsAsync(cancellationToken).ConfigureAwait(false);
            SettingsRenderer.RenderSummary(_console, "FULL READER CONFIGURATION", snapshot.Settings, snapshot.Resources.ManagedRoSpecState);
            SettingsRenderer.RenderResources(_console, snapshot);
        }
    }

    private async Task HandleCapsAsync(string[] tokens, CancellationToken cancellationToken)
    {
        bool raw = tokens.Length == 2 && tokens[1].Equals("--raw", StringComparison.OrdinalIgnoreCase);
        bool json = tokens.Length == 2 && tokens[1].Equals("--json", StringComparison.OrdinalIgnoreCase);
        if (tokens.Length > 2 || (tokens.Length == 2 && !raw && !json))
        {
            throw new CliUsageException("Usage: caps [--raw|--json]");
        }
        if (_session.Reader is null || !_session.Reader.IsConnected)
        {
            _console.MarkupLine("[yellow]Not connected. Run 'connect <host>' first.[/]");
            return;
        }

        ReaderCapabilities capabilities = await _session.Reader.RefreshCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
        if (json && capabilities is not null)
        {
            _console.WriteLine(JsonSerializer.Serialize(new
            {
                capabilities.MaxNumberOfAntennas,
                capabilities.CanSetAntennaProperties,
                capabilities.HasUtcClockCapability,
                capabilities.MaximumReceiveSensitivityDbm,
                capabilities.TxPowers,
                capabilities.RxSensitivities,
                capabilities.TxFrequencies,
                capabilities.RfModes,
                ResourceLimits = capabilities.ResourceLimits,
                AdditionalParameterCount = capabilities.AdditionalParameters.Count,
            }, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }
        if (capabilities is not null)
        {
            var table = new Table();
            table.AddColumn("[bold grey70]Capability[/]");
            table.AddColumn("[bold grey70]Value[/]");

            table.AddRow("Max Antennas", $"[white]{capabilities.MaxNumberOfAntennas}[/]");
            table.AddRow("Set Antenna Props", capabilities.CanSetAntennaProperties ? "[green]Yes[/]" : "[grey]No[/]");
            table.AddRow("UTC Clock", capabilities.HasUtcClockCapability ? "[green]Yes[/]" : "[grey]No[/]");
            table.AddRow("Tx power entries", capabilities.TxPowers.Count.ToString());
            table.AddRow("Rx sensitivity entries", capabilities.RxSensitivities.Count.ToString());
            if (capabilities.MaximumReceiveSensitivityDbm is { } maxRxSensitivity)
            {
                table.AddRow("Max Rx sensitivity (dBm)", $"[white]{maxRxSensitivity}[/]");
            }
            table.AddRow("Transmit frequencies", capabilities.TxFrequencies.Count.ToString());
            table.AddRow("RF mode entries", capabilities.RfModes.Count.ToString());
            table.AddRow("Max ROSpecs", capabilities.ResourceLimits.MaxNumROSpecs?.ToString() ?? "unknown");
            table.AddRow("Max AccessSpecs", capabilities.ResourceLimits.MaxNumAccessSpecs?.ToString() ?? "unknown");
            table.AddRow("Max OpSpecs/AccessSpec", capabilities.ResourceLimits.MaxNumOpSpecsPerAccessSpec?.ToString() ?? "unknown");
            table.AddRow("Max Select Filters", capabilities.ResourceLimits.MaxNumSelectFiltersPerQuery?.ToString() ?? "unknown");
            table.AddRow("Additional Parameters", $"[cyan1]{capabilities.AdditionalParameters.Count}[/]");

            var panel = new Panel(table)
                .Header("[bold springgreen2] READER CAPABILITIES [/]")
                .Border(BoxBorder.Rounded);

            _console.Write(panel);

            if (capabilities.TxPowers.Count > 0)
            {
                var txTable = new Table().Border(TableBorder.Rounded);
                txTable.AddColumn("[bold grey70]Tx index[/]");
                txTable.AddColumn("[bold grey70]dBm[/]");
                foreach (TxPowerEntry power in capabilities.TxPowers)
                {
                    txTable.AddRow(power.Index.ToString(), power.TransmitPowerDbm.ToString("F2"));
                }
                _console.Write(new Panel(txTable)
                    .Header("[bold yellow] TRANSMIT POWER TABLE — use index with config apply --tx-power [/]")
                    .Border(BoxBorder.Rounded));
            }

            if (capabilities.RxSensitivities.Count > 0)
            {
                var rxTable = new Table().Border(TableBorder.Rounded);
                rxTable.AddColumn("[bold grey70]Rx index[/]");
                rxTable.AddColumn("[bold grey70]dB offset[/]");
                foreach (RxSensitivityEntry sensitivity in capabilities.RxSensitivities)
                {
                    rxTable.AddRow(sensitivity.Index.ToString(), sensitivity.ReceiveSensitivityDb.ToString());
                }
                _console.Write(new Panel(rxTable)
                    .Header("[bold yellow] RECEIVE SENSITIVITY TABLE — dB offset from max sensitivity; use index with config apply --rx-sens [/]")
                    .Border(BoxBorder.Rounded));
            }

            if (capabilities.TxFrequencies.Count > 0)
            {
                var frequencyTable = new Table().Border(TableBorder.Rounded);
                frequencyTable.AddColumn("[bold grey70]Channel index[/]");
                frequencyTable.AddColumn("[bold grey70]Frequency (MHz)[/]");
                for (int index = 0; index < capabilities.TxFrequencies.Count; index++)
                {
                    frequencyTable.AddRow((index + 1).ToString(), (capabilities.TxFrequencies[index] / 1000.0).ToString("F3"));
                }
                _console.Write(new Panel(frequencyTable)
                    .Header("[bold yellow] FIXED FREQUENCY TABLE — channel index is reader-specific [/]")
                    .Border(BoxBorder.Rounded));
            }

            if (capabilities.RfModes.Count > 0)
            {
                var rfModeTable = new Table().Border(TableBorder.Rounded);
                rfModeTable.AddColumn("[bold grey70]Mode ID[/]");
                rfModeTable.AddColumn("[bold grey70]DR[/]");
                rfModeTable.AddColumn("[bold grey70]M[/]");
                rfModeTable.AddColumn("[bold grey70]Modulation[/]");
                rfModeTable.AddColumn("[bold grey70]Spectral mask[/]");
                rfModeTable.AddColumn("[bold grey70]BDR[/]");
                rfModeTable.AddColumn("[bold grey70]PIE[/]");
                rfModeTable.AddColumn("[bold grey70]Min Tari[/]");
                rfModeTable.AddColumn("[bold grey70]Max Tari[/]");
                rfModeTable.AddColumn("[bold grey70]Step Tari[/]");
                rfModeTable.AddColumn("[bold grey70]HAG-TC[/]");

                foreach (C1G2RfModeEntry mode in capabilities.RfModes)
                {
                    rfModeTable.AddRow(
                        mode.ModeIdentifier.ToString(),
                        mode.DrValue,
                        FormatC1G2MValue(mode.MValue),
                        mode.ForwardLinkModulation,
                        mode.SpectralMaskIndicator,
                        mode.BdrValue.ToString(),
                        mode.PieValue.ToString(),
                        mode.MinTariValue.ToString(),
                        mode.MaxTariValue.ToString(),
                        mode.StepTariValue.ToString(),
                        mode.EpchagtcConformance ? "Yes" : "No");
                }

                _console.Write(new Panel(rfModeTable)
                    .Header("[bold yellow] C1G2 RF MODE TABLE — use Mode ID when configuring inventory [/]")
                    .Border(BoxBorder.Rounded));
            }
        }
        else
        {
            _console.MarkupLine("[yellow]No capability metadata retrieved from reader.[/]");
        }

        if (raw && capabilities?.RawResponse is not null)
        {
            FrameRenderer.RenderObjectTree(capabilities.RawResponse, "GET_READER_CAPABILITIES_RESPONSE (ALL)", _console);
        }
    }

    private void HandleFrames(string[] tokens)
    {
        if (tokens.Length > 2 || (tokens.Length == 2 && (!int.TryParse(tokens[1], out int requestedCount) || requestedCount <= 0)))
        {
            throw new CliUsageException("Usage: frames [positive-count]");
        }
        if (_session.FrameObserver is null || _session.FrameObserver.CapturedFrames.Count == 0)
        {
            _console.MarkupLine("[yellow]No frames captured yet.[/]");
            return;
        }

        int count = 10;
        if (tokens.Length == 2)
        {
            count = int.Parse(tokens[1], System.Globalization.CultureInfo.InvariantCulture);
        }

        IReadOnlyList<CapturedFrame> frames = _session.FrameObserver.CapturedFrames;
        var recent = frames.TakeLast(count).ToList();
        if (_session.FrameObserver.DroppedHistoryFrames > 0)
        {
            _console.MarkupLine($"[yellow]Earlier captured frames evicted: {_session.FrameObserver.DroppedHistoryFrames} (bounded history).[/]");
        }

        var rule = new Rule($"[bold cyan1]Recent {recent.Count} LLRP Message Frames[/]");
        _console.Write(rule);

        foreach (CapturedFrame frame in recent)
        {
            FrameRenderer.RenderObservedFrame(frame, _console, includeHexDump: true);
            _console.WriteLine();
        }
    }

    private async Task HandleRawAsync(string[] tokens, CancellationToken cancellationToken)
    {
        if (_session.Reader is null || !_session.Reader.IsConnected)
        {
            _console.MarkupLine("[yellow]Not connected. Run 'connect <host>' first.[/]");
            return;
        }

        if (tokens.Length < 4)
        {
            throw new CliUsageException(
                "Usage: raw send|transact <hex-frame> [--response-type <type>] --yes");
        }

        string operation = tokens[1].ToLowerInvariant();
        byte[] requestFrame = Helpers.ParseHex(tokens[2]);
        LlrpMessageHeader requestHeader = Helpers.DecodeExactHeader(requestFrame);
        bool confirmed = tokens.Skip(3).Count(static token => token.Equals("--yes", StringComparison.OrdinalIgnoreCase)) == 1;
        if (!confirmed)
        {
            throw new CliUsageException(
                "Raw protocol access can change reader state. Repeat the command with --yes to send it.");
        }

        switch (operation)
        {
            case "send":
                if (tokens.Length != 4 || !tokens[3].Equals("--yes", StringComparison.OrdinalIgnoreCase))
                {
                    throw new CliUsageException("Usage: raw send <hex-frame> --yes");
                }

                await _session.Reader.Protocol.SendRawAsync(requestFrame, cancellationToken);
                _console.MarkupLine("[bold springgreen2]✔ Raw frame sent.[/]");
                break;

            case "transact":
                if (requestHeader.MessageId == 0)
                {
                    throw new CliUsageException("A raw transaction requires a non-zero message identifier.");
                }

                ushort? responseType = ParseRawResponseType(tokens.Skip(3).ToArray());
                ReadOnlyMemory<byte> response = await _session.Reader.Protocol.TransactRawAsync(
                    requestFrame,
                    (header, _) => header.MessageId == requestHeader.MessageId &&
                        (!responseType.HasValue || (ushort)header.MessageType == responseType.Value),
                    cancellationToken: cancellationToken);
                _console.MarkupLine("[bold springgreen2]✔ Raw transaction completed.[/]");
                FrameRenderer.RenderFrameData(LlrpFrameDirection.Receive, DateTimeOffset.Now, response.ToArray(), _console, includeHexDump: true);
                break;

            default:
                throw new CliUsageException("Usage: raw send|transact <hex-frame> [--response-type <type>] --yes");
        }

        if (_session.Reader.ObservedState == ReaderObservedState.Stale)
        {
            _console.MarkupLine(
                "[yellow]Observed resource state is stale; DesiredState was retained. Run [cyan1]sync[/] to inspect " +
                "the device snapshot, or continue with a high-level API to reconcile SDK-owned resources.[/]");
        }
    }

    private async Task HandleObserveResourcesAsync(CancellationToken cancellationToken)
    {
        if (_session.Reader is null || !_session.Reader.IsConnected)
        {
            _console.MarkupLine("[yellow]Not connected. Run 'connect <host>' first.[/]");
            return;
        }

        _console.MarkupLine("[grey]Observing device ROSpec and AccessSpec definitions...[/]");
        var snapshot = await _session.Reader.ObserveResourcesAsync(cancellationToken);
        LiveExpertHandler.RenderResources(_console, "ROSpec", snapshot.RoSpecs);
        LiveExpertHandler.RenderResources(_console, "AccessSpec", snapshot.AccessSpecs);
        _console.MarkupLine("[green]Device resource snapshot refreshed; DesiredState was preserved.[/]");
    }

    private static ushort? ParseRawResponseType(string[] options)
    {
        ushort? responseType = null;
        for (int index = 0; index < options.Length; index++)
        {
            string option = options[index];
            if (option.Equals("--yes", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!option.Equals("--response-type", StringComparison.OrdinalIgnoreCase) || index + 1 >= options.Length)
            {
                throw new CliUsageException("Usage: raw transact <hex-frame> [--response-type <type>] --yes");
            }

            uint parsed = Helpers.ParseUInt32(options[++index], "--response-type");
            if (parsed > 1023 || responseType.HasValue)
            {
                throw new CliUsageException("--response-type must be specified once as a 10-bit LLRP message type (0..1023).");
            }

            responseType = (ushort)parsed;
        }

        return responseType;
    }

    private static void UpdateWindowTitle(string status)
    {
        try
        {
            Console.Title = $"LLRPCSharp Studio · {status}";
        }
        catch
        {
            // Ignore restricted terminals
        }
    }

    private void RenderBanner()
    {
        UpdateWindowTitle(_session.Reader?.IsConnected == true ? $"{Markup.Escape(_session.Host ?? "")}:{_session.Port}" : "offline");

        _console.Write(
            new FigletText("LLRPCSharp")
                .LeftJustified()
                .Color(Color.DeepSkyBlue1));

        var grid = new Grid();
        grid.AddColumn(new GridColumn().NoWrap().PadRight(2));
        grid.AddColumn(new GridColumn());

        grid.AddRow(
            "[bold springgreen2]📡 连接与通信[/]",
            "[grey][cyan1]connect <host> [[port]][/] 连接读写器 (如 [cyan1]connect 192.0.2.10[/])[/]");
        grid.AddRow(
            "[bold deepskyblue1]⚙️ ROSpec 与配置[/]",
            "[grey][cyan1]configuration get|set|edit[/] / [cyan1]caps[/] / [cyan1]status[/][/]");
        grid.AddRow(
            "[bold yellow1]🏷️ 托管盘点流[/]",
            "[grey][cyan1]inventory set[/] 修改草稿；[cyan1]inventory prepare[/] 部署；[cyan1]inventory start|stop[/] 控制盘点[/]");
        grid.AddRow(
            "[bold cyan1]📡 被动推流监听[/]",
            "[grey][cyan1]monitor live 10[/] 显示标签；[cyan1]monitor frames 10[/] 查看协议帧；Ctrl+C 退出监控[/]");
        grid.AddRow(
            "[bold magenta1]🔍 协议诊断工具[/]",
            "[grey][cyan1]inspect <hex>[/] / [cyan1]decode <hex>[/] / [cyan1]frames[/] / [cyan1]help[/][/]");

        var panel = new Panel(grid)
        {
            Header = new PanelHeader($"[bold white on deepskyblue1] 📡 LLRP C# SDK Terminal Studio [/] [grey70]build {CliVersion.Display}[/]", Justify.Center),
            Border = BoxBorder.Rounded,
            BorderStyle = new Style(Color.DeepSkyBlue1),
            Padding = new Padding(1, 0, 1, 0)
        };

        _console.Write(panel);
        _console.WriteLine();
    }

    private void RenderHelp()
    {
        var table = new Table
        {
            Border = TableBorder.Rounded,
            BorderStyle = new Style(Color.DeepSkyBlue1)
        };
        table.AddColumn("[bold deepskyblue1]📌 指令 (Command)[/]");
        table.AddColumn("[bold grey70]📝 说明 (Description)[/]");

        // 分组 1: 连接与会话状态
        table.AddRow("[bold yellow1]─── 🌐 连接与会话状态 (Connection & Status) ───[/]", "");
        table.AddRow("  [cyan1]connect <host> [[port]] [[--llrp auto|1.0.1|1.1|2.0]] [[--vendor auto|impinj|seuic|zebra|none]][/]", "连接读写器并完成版本协商/厂商扩展选择");
        table.AddRow("  [cyan1]disconnect[/]", "断开当前读写器 TCP 会话");
        table.AddRow("  [cyan1]status[/]", "显示当前连接状态、协商版本与读写器元数据");
        table.AddRow("  [cyan1]caps[/]", "显示读写器硬件能力参数 (Capabilities)");
        table.AddRow("  [cyan1]settings show|edit|validate|apply|save[/]", "查看、编辑、校验和应用 ReaderSettings；应用必须显式确认");

        // 分组 2: 高层托管盘点 (Managed Inventory)
        table.AddRow("[bold yellow1]─── 🚀 高层托管盘点 (Managed Inventory API) ───[/]", "");
        table.AddRow("  [cyan1]inventory start [[--monitor live|frames|none]] [[--monitor-duration seconds]] | stop | status[/]", "启动、停止或查看 Reader 上已部署的高层 Inventory；Ctrl+C 或监控时间到都只退出监控");

        // 分组 3: 纯被动推流监听 (Passive Monitoring)
        table.AddRow("[bold yellow1]─── 📡 纯被动推流监听 (Passive Monitoring) ───[/]", "");
        table.AddRow("  [cyan1]monitor [[live|frames]] [[seconds]][/]", "前台监控：Live 标签汇总或原始报文；Ctrl+C 返回 Prompt");
        table.AddRow("  [cyan1]frames [[count]][/]", "展示最近捕获的原始收发 LLRP 帧日志");

        // 分组 4: 进阶底层资源操控 (Advanced Resource API)
        table.AddRow("[bold yellow1]─── ⚙️ 进阶底层资源操控 (Advanced Resource API) ───[/]", "");
        table.AddRow("  [cyan1]rospec add|list|enable|disable|start|stop|delete [[id]][/]", "专家 ROSpec 资源；连接 Ready 后可直接操作，写入会使 ObservedState stale");
        table.AddRow("  [cyan1]accessspec list|enable|disable|delete [[id]][/]", "专家 AccessSpec 资源；连接 Ready 后可直接操作");
        table.AddRow("  [cyan1]raw send|transact <hex> [[--response-type type]] --yes[/]", "精准发送或收发原始二进制 Hex 报文");
        table.AddRow("  [cyan1]sync[/]", "刷新设备资源快照并保留 DesiredState；专家写入后可检查 stale 状态");

        // 分组 5: 报文工具与终端
        table.AddRow("[bold yellow1]─── 🛠️ 报文工具与终端 (Codec & Utilities) ───[/]", "");
        table.AddRow("  [cyan1]inspect <hex>[/]", "检查单个 Hex 报文的 Header 结构");
        table.AddRow("  [cyan1]decode <hex>[/]", "将 Hex 报文解码为树状结构或 JSON");
        table.AddRow("  [cyan1]validate <hex>[/]", "校验 LLRP 报文结构完整性与长度");
        table.AddRow("  [cyan1]encode <msg>[/]", "将标准 LLRP 消息编码为 Hex 二进制");
        table.AddRow("  [cyan1]clear | cls[/]", "清空终端屏幕");
        table.AddRow("  [cyan1]exit | quit[/]", "退出交互式 Live Shell 终端");

        _console.Write(table);
    }

    private void RenderCommandHelp(string commandName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        CommandSpec? command = CommandCatalog.Find(commandName);
        if (command is null)
        {
            _console.MarkupLine($"[red]Unknown command '{Markup.Escape(commandName)}'.[/]");
            return;
        }

        var table = new Table().Border(TableBorder.Rounded);
        table.AddColumn("[bold grey70]Field[/]");
        table.AddColumn("[bold grey70]Value[/]");
        table.AddRow("Usage", $"[cyan1]{Markup.Escape(command.Usage)}[/]");
        table.AddRow("Description", Markup.Escape(command.Description));
        table.AddRow("Connection", command.RequiresConnection ? "[yellow]Required[/]" : "[grey]Not required[/]");
        if (command.Aliases.Length > 0)
        {
            table.AddRow("Aliases", Markup.Escape(string.Join(", ", command.Aliases)));
        }

        _console.Write(new Panel(table)
            .Header($"[bold deepskyblue1] HELP: {Markup.Escape(command.Name)} [/]")
            .Border(BoxBorder.Rounded));

        if (command.Name.Equals("settings", StringComparison.OrdinalIgnoreCase))
        {
            var optionsTable = new Table().Border(TableBorder.Rounded);
            optionsTable.AddColumn("[bold cyan1]Option[/]");
            optionsTable.AddColumn("[bold grey70]Type / Format[/]");
            optionsTable.AddColumn("[bold grey70]Description[/]");

            optionsTable.AddRow(Markup.Escape("show [--json|--raw]"), "Command", "Read the connected reader settings");
            optionsTable.AddRow(Markup.Escape("edit [--from reader|defaults|<file>]"), "Command", "Interactively edit and optionally apply settings");
            optionsTable.AddRow(Markup.Escape("validate <file>"), "Command", "Validate a settings file against the connected reader");
            optionsTable.AddRow(Markup.Escape("apply --defaults|<file> --yes [--replace-all] [--json]"), "Command", "Validate and apply reader settings; --replace-all explicitly replaces foreign resources");
            optionsTable.AddRow(Markup.Escape("save <file>"), "Command", "Save the current reader settings to a JSON file");

            _console.Write(new Panel(optionsTable)
                .Header("[bold yellow] settings [/]")
                .Border(BoxBorder.Rounded));
        }
    }

    private static string FormatC1G2MValue(byte value) => value switch
    {
        0 => "MV_FM0",
        1 => "MV_2",
        2 => "MV_4",
        3 => "MV_8",
        _ => value.ToString(),
    };

}
