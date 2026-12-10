using System.ComponentModel;
using System.Text.Json;
using LlrpSdk;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LlrpCli.Commands;

public sealed class OneShotInventorySettings : CommandSettings
{
    [CommandArgument(0, "<HOST>")]
    [Description("Hostname or IP address of the LLRP Reader.")]
    public string Host { get; init; } = string.Empty;

    [CommandOption("--port <PORT>")]
    [DefaultValue(5084)]
    public int Port { get; init; } = 5084;

    [CommandOption("--settings <FILE>")]
    [Description("ReaderSettings JSON file (Inventory only by default); SDK defaults are used when omitted.")]
    public string? SettingsFile { get; init; }

    [CommandOption("--duration <SECONDS>")]
    [Description("Positive inventory duration in seconds.")]
    [DefaultValue(10)]
    public int DurationSeconds { get; init; } = 10;

    [CommandOption("--output <FORMAT>")]
    [Description("Result format: json or table.")]
    [DefaultValue("json")]
    public string Output { get; init; } = "json";

    [CommandOption("--llrp <VERSION>")]
    [DefaultValue("auto")]
    public string LlrpVersion { get; init; } = "auto";

    [CommandOption("--vendor <VENDOR>")]
    [DefaultValue("auto")]
    public string Vendor { get; init; } = "auto";

    [CommandOption("--yes")]
    [Description("Confirm inventory deployment and any explicitly requested configuration apply.")]
    public bool Confirmed { get; init; }

    [CommandOption("--apply-configuration")]
    [Description("Also apply device configuration from the selected settings source.")]
    public bool ApplyConfiguration { get; init; }

    [CommandOption("--replace-all")]
    [Description("Explicitly replace all standard ROSpec/AccessSpec resources.")]
    public bool ReplaceAll { get; init; }
}

/// <summary>Connects, applies one settings source, inventories tags, and cleans managed resources.</summary>
public sealed class InventoryCommand : AsyncCommand<OneShotInventorySettings>
{
    private readonly IAnsiConsole console;
    private readonly TextWriter writer;

    public InventoryCommand() : this(AnsiConsole.Console, Console.Out) { }

    public InventoryCommand(IAnsiConsole console) : this(console, console.Profile.Out.Writer) { }

    public InventoryCommand(IAnsiConsole console, TextWriter writer)
    {
        this.console = console ?? AnsiConsole.Console;
        this.writer = writer ?? TextWriter.Null;
    }

    protected override async Task<int> ExecuteAsync(
        CommandContext context,
        OneShotInventorySettings settings,
        CancellationToken cancellationToken)
    {
        string output = settings.Output.Trim().ToLowerInvariant();
        if (settings.DurationSeconds is <= 0 or > 4294967)
        {
            if (output == "json") { return DeviceJson.Failure(writer, "inventory", 2, "usage", "--duration must be between 1 and 4294967 whole seconds."); }
            console.MarkupLine("[red]--duration must be between 1 and 4294967 whole seconds.[/]");
            return 2;
        }
        if (output is not ("json" or "table"))
        {
            return DeviceJson.Failure(writer, "inventory", 2, "usage", "--output must be json or table.");
        }
        if (!settings.Confirmed)
        {
            if (output == "json") { return DeviceJson.Failure(writer, "inventory", 2, "usage", "inventory deploys ROSpec/AccessSpec resources. Repeat with --yes."); }
            console.MarkupLine("[red]inventory deploys ROSpec/AccessSpec resources. Repeat with --yes.[/]");
            return 2;
        }
        if (!CliConnectionOptions.TryCreate(
            settings.Host,
            settings.Port,
            settings.LlrpVersion,
            settings.Vendor,
            out CliConnectionOptions options,
            out string error))
        {
            if (output == "json") { return DeviceJson.Failure(writer, "inventory", 2, "usage", error); }
            console.MarkupLine($"[red]{Markup.Escape(error)}[/]");
            return 2;
        }

        try
        {
            await using LlrpReader reader = options.CreateReaderBuilder()
                .WithConnectTimeout(TimeSpan.FromSeconds(5))
                .Build();
            if (output == "table")
            {
                console.MarkupLine($"[grey]Connecting to[/] [cyan1]{Markup.Escape(options.Host)}:{options.Port}[/]...");
            }
            await reader.ConnectAsync(cancellationToken).ConfigureAwait(false);
            ReaderSettings requested;
            string settingsSource;
            if (settings.SettingsFile is null)
            {
                ReaderSettingsDefaults defaults = await reader.GetDefaultSettingsAsync(cancellationToken).ConfigureAwait(false);
                requested = defaults.Settings;
                settingsSource = defaults.ProfileId;
            }
            else
            {
                requested = ManagedSettingsWorkflow.Load(reader, settings.SettingsFile);
                settingsSource = settings.SettingsFile;
            }

            InventorySettings inventory = requested.Inventory ?? throw new CliUsageException(
                "inventory requires Settings with managed Inventory intent.");
            // A one-shot inventory always starts immediately and is bounded by the command duration.
            requested = requested with
            {
                Inventory = inventory with
                {
                    StartTrigger = new InventoryStartTrigger(),
                    StopTrigger = new InventoryStopTrigger(),
                },
            };

            SettingsValidationResult validation = settings.ApplyConfiguration
                ? await reader.ValidateSettingsAsync(requested, cancellationToken).ConfigureAwait(false)
                : await reader.ValidateInventoryAsync(requested.Inventory!, cancellationToken).ConfigureAwait(false);
            if (!validation.IsValid)
            {
                RenderValidationFailure(output, validation);
                return 3;
            }

            ResourceTakeoverPolicy takeoverPolicy = settings.ReplaceAll
                ? ResourceTakeoverPolicy.ReplaceAll
                : ResourceTakeoverPolicy.PreserveForeign;
            var tags = new Dictionary<string, ScanTagAccumulator>(StringComparer.Ordinal);
            InventorySession? inventorySession = null;
            bool prepared = false;
            Exception? operationFailure = null;
            try
            {
                // Configuration is independent; the old combined behavior is explicit opt-in.
                if (settings.ApplyConfiguration)
                {
                    await reader.ApplySettingsAsync(requested, takeoverPolicy, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await reader.PrepareInventoryAsync(requested.Inventory!, takeoverPolicy, cancellationToken).ConfigureAwait(false);
                }
                prepared = true;
                // Start only the just-prepared confirmed graph.
                inventorySession = await reader.StartPreparedInventoryAsync(cancellationToken).ConfigureAwait(false);
                using var duration = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                duration.CancelAfter(TimeSpan.FromSeconds(settings.DurationSeconds));
                try
                {
                    await foreach (TagReport report in inventorySession.ReadReportsAsync(duration.Token).ConfigureAwait(false))
                    {
                        string epc = Convert.ToHexString(report.ElectronicProductCode.Span);
                        if (!tags.TryGetValue(epc, out ScanTagAccumulator? tag))
                        {
                            tag = new ScanTagAccumulator(epc);
                            tags.Add(epc, tag);
                        }
                        tag.Observe(report);
                    }
                }
                catch (OperationCanceledException) when (duration.IsCancellationRequested)
                {
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (!duration.IsCancellationRequested)
                {
                    throw new InvalidOperationException("Inventory report session ended before the requested duration.");
                }
            }
            catch (Exception exception)
            {
                operationFailure = exception;
                throw;
            }
            finally
            {
                // Never delete by reserved ID after losing authority. Clear verifies the confirmed
                // definition and stops/disables/removes only the owned graph.
                if (reader.IsConnected && reader.AppliedInventory is { IsCallerAuthored: false })
                {
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    try
                    {
                        await reader.ClearInventorySettingsAsync(cleanup.Token).ConfigureAwait(false);
                    }
                    catch (Exception exception)
                    {
                        throw new InventoryCleanupException(operationFailure, exception);
                    }
                }
                else if (prepared || ((!reader.IsConnected || reader.DesiredSettings?.Inventory is not null)
                    && operationFailure is not (LlrpResourceConflictException or LlrpResourceCapacityException)))
                {
                    throw new InventoryCleanupException(operationFailure,
                        new InvalidOperationException("Inventory authority or connection was lost; resource cleanup cannot be confirmed."));
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            var identity = reader.Identity;
            long droppedReports = inventorySession?.DroppedReportCount ?? 0;
            await reader.DisconnectAsync(cancellationToken);
            await reader.DisposeAsync();
            RenderResult(settings, output, identity?.ManufacturerId, identity?.ModelId, identity?.FirmwareVersion, settingsSource, tags.Values, droppedReports);
            return 0;
        }
        catch (InventoryCleanupException exception)
        {
            if (output == "json")
            {
                return DeviceJson.Failure(writer, "inventory", 1, "cleanup_unconfirmed", exception.Message,
                    new { managedInventoryCleared = false, operationError = exception.OperationFailure?.Message, cleanupError = exception.InnerException?.Message });
            }
            console.MarkupLine($"[red]{Markup.Escape(exception.Message)}[/]");
            return 1;
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            if (output == "json") { return DeviceJson.Exception(writer, "inventory", exception); }
            console.MarkupLine("[yellow]Inventory cancelled.[/]");
            return 1;
        }
        catch (LlrpResourceConflictException exception)
        {
            if (output == "json")
            {
                return DeviceJson.Exception(writer, "inventory", exception);
            }
            else
            {
                console.MarkupLine($"[bold red]Resource conflict ({exception.Reason}):[/] {Markup.Escape(exception.Message)}");
            }
            return 1;
        }
        catch (LlrpResourceCapacityException exception)
        {
            if (output == "json")
            {
                return DeviceJson.Exception(writer, "inventory", exception);
            }
            else
            {
                console.MarkupLine($"[bold red]Resource capacity failed:[/] {Markup.Escape(exception.Message)}");
                if (exception.TakeoverPolicy == ResourceTakeoverPolicy.PreserveForeign)
                {
                    console.MarkupLine("[yellow]If preserving foreign resources is impossible, retry with --replace-all.[/]");
                }
            }
            return 1;
        }
        catch (Exception exception)
        {
            if (output == "json")
            {
                return DeviceJson.Exception(writer, "inventory", exception);
            }
            else
            {
                console.MarkupLine($"[bold red]Scan failed:[/] {Markup.Escape(exception.Message)}");
            }
            return 1;
        }
    }

    private void RenderValidationFailure(string output, SettingsValidationResult validation)
    {
        if (output == "json")
        {
            DeviceJson.Write(writer, "inventory", DeviceCommandResult.Validation(validation));
        }
        else
        {
            SettingsRenderer.RenderValidation(console, validation);
        }
    }

    private void RenderResult(
        OneShotInventorySettings settings,
        string output,
        uint? manufacturerId,
        uint? modelId,
        string? firmware,
        string settingsSource,
        IEnumerable<ScanTagAccumulator> values,
        long droppedReports)
    {
        ScanTagResult[] tags = values
            .OrderBy(static item => item.Epc, StringComparer.Ordinal)
            .Select(static item => item.ToResult())
            .ToArray();
        if (output == "json")
        {
            DeviceJson.Write(writer, "inventory", DeviceCommandResult.Ok(new
            {
                reader = new
                {
                    host = settings.Host,
                    port = settings.Port,
                    manufacturerId,
                    modelId,
                    firmware,
                },
                settingsSource,
                durationSeconds = settings.DurationSeconds,
                uniqueTagCount = tags.Length,
                droppedReports,
                tags,
                managedInventoryCleared = true,
                readerConfigurationRetained = true,
                readerConfigurationApplied = settings.ApplyConfiguration,
            }));
            return;
        }

        var table = new Table().Border(TableBorder.Rounded);
        table.AddColumn("[bold]EPC[/]");
        table.AddColumn("[bold]Seen[/]");
        table.AddColumn("[bold]Antennas[/]");
        table.AddColumn("[bold]Peak RSSI[/]");
        foreach (ScanTagResult tag in tags)
        {
            table.AddRow(
                Markup.Escape(tag.Epc),
                tag.SeenCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Markup.Escape(string.Join(',', tag.AntennaIds)),
                tag.PeakRssi?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-");
        }
        console.Write(new Panel(table)
            .Header($"[bold deepskyblue1] Scan complete: {tags.Length} unique tags [/]")
            .Border(BoxBorder.Rounded));
        console.MarkupLine(settings.ApplyConfiguration
            ? "[grey]Managed inventory resources were cleared; applied Reader configuration remains.[/]"
            : "[grey]Managed inventory resources were cleared; Reader configuration was not applied.[/]");
    }

    private sealed class InventoryCleanupException(Exception? operationFailure, Exception cleanupFailure)
        : Exception("Inventory resource cleanup could not be confirmed. Inspect reader resources before retrying.", cleanupFailure)
    {
        public Exception? OperationFailure { get; } = operationFailure;
    }

    private sealed class ScanTagAccumulator(string epc)
    {
        private readonly HashSet<ushort> antennas = [];

        public string Epc { get; } = epc;
        public long SeenCount { get; private set; }
        public sbyte? PeakRssi { get; private set; }
        public ushort? ChannelIndex { get; private set; }
        public IReadOnlyDictionary<string, object?>? Extensions { get; private set; }

        public void Observe(TagReport report)
        {
            SeenCount += report.SeenCount ?? 1;
            if (report.AntennaId is ushort antennaId)
            {
                antennas.Add(antennaId);
            }
            if (report.PeakRssi is sbyte rssi && (PeakRssi is null || rssi > PeakRssi))
            {
                PeakRssi = rssi;
            }
            ChannelIndex = report.ChannelIndex ?? ChannelIndex;
            Extensions = report.Extensions ?? Extensions;
        }

        public ScanTagResult ToResult() => new(
            Epc,
            SeenCount,
            antennas.Order().ToArray(),
            PeakRssi,
            ChannelIndex,
            Extensions);
    }

    private sealed record ScanTagResult(
        string Epc,
        long SeenCount,
        IReadOnlyList<ushort> AntennaIds,
        sbyte? PeakRssi,
        ushort? ChannelIndex,
        IReadOnlyDictionary<string, object?>? Extensions);
}
