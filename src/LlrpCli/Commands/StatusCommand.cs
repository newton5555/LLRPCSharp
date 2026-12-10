using System.ComponentModel;
using System.Text.Json;
using LlrpSdk;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LlrpCli.Commands;

public sealed class StatusCommandSettings : CommandSettings
{
    [CommandArgument(0, "<HOST>")]
    [Description("Hostname or IP address of the LLRP Reader.")]
    public string Host { get; init; } = string.Empty;

    [CommandOption("--port <PORT>")]
    [DefaultValue(5084)]
    public int Port { get; init; } = 5084;

    [CommandOption("--llrp <VERSION>")]
    [DefaultValue("auto")]
    public string LlrpVersion { get; init; } = "auto";

    [CommandOption("--vendor <VENDOR>")]
    [DefaultValue("auto")]
    public string Vendor { get; init; } = "auto";

    [CommandOption("--output <FORMAT>")]
    [Description("Result format: json or table.")]
    [DefaultValue("json")]
    public string Output { get; init; } = "json";
}

/// <summary>Connects, reports negotiated identity/version/extension status, then disconnects.</summary>
public sealed class StatusCommand : AsyncCommand<StatusCommandSettings>
{
    private readonly IAnsiConsole console;
    private readonly TextWriter writer;

    public StatusCommand() : this(AnsiConsole.Console, Console.Out) { }

    public StatusCommand(IAnsiConsole console) : this(console, console.Profile.Out.Writer) { }

    public StatusCommand(IAnsiConsole console, TextWriter writer)
    {
        this.console = console ?? AnsiConsole.Console;
        this.writer = writer ?? TextWriter.Null;
    }

    protected override async Task<int> ExecuteAsync(
        CommandContext context,
        StatusCommandSettings settings,
        CancellationToken cancellationToken)
    {
        string output = settings.Output.Trim().ToLowerInvariant();
        if (output is not ("json" or "table"))
        {
            return DeviceJson.Failure(writer, "status", 2, "usage", "--output must be json or table.");
        }
        if (!CliConnectionOptions.TryCreate(
            settings.Host,
            settings.Port,
            settings.LlrpVersion,
            settings.Vendor,
            out CliConnectionOptions options,
            out string error))
        {
            if (output == "json") { return DeviceJson.Failure(writer, "status", 2, "usage", error); }
            console.MarkupLine($"[red]{Markup.Escape(error)}[/]");
            return 2;
        }

        try
        {
            await using LlrpReader reader = options.CreateReaderBuilder()
                .WithConnectTimeout(TimeSpan.FromSeconds(5))
                .Build();
            await reader.ConnectAsync(cancellationToken).ConfigureAwait(false);
            var observed = reader.ResourceObservation;
            var runtime = reader.RuntimeState;
            var result = new
            {
                host = settings.Host,
                port = settings.Port,
                connectionState = reader.ConnectionState.ToString(),
                connectionId = reader.ConnectionId,
                negotiatedVersion = reader.NegotiatedVersion.ToString(),
                operationState = runtime.Operation.ToString(),
                resourceMode = runtime.ResourceMode.ToString(),
                observedState = observed.State.ToString(),
                appliedRoSpecId = reader.AppliedInventory?.RoSpecId,
                accessStateMismatch = observed.State == ReaderObservedState.Synchronized && observed.Snapshot is { HasManagedInventory: true } snapshot
                    ? (bool?)snapshot.HasManagedAccessStateMismatch : null,
                hasForeignResources = observed.HasForeignResources,
                manufacturerId = reader.Identity?.ManufacturerId,
                modelId = reader.Identity?.ModelId,
                firmware = reader.Identity?.FirmwareVersion,
                activeExtensions = reader.Extensions.Select(static ext => ext.Id).ToArray(),
            };
            if (output == "json")
            {
                await reader.DisconnectAsync(cancellationToken);
                await reader.DisposeAsync();
                return DeviceJson.Write(writer, "status", DeviceCommandResult.Ok(result));
            }
            else
            {
                var table = new Table().Border(TableBorder.Rounded);
                table.AddColumn("[bold]Property[/]");
                table.AddColumn("[bold]Value[/]");
                table.AddRow("Host", Markup.Escape($"{settings.Host}:{settings.Port}"));
                table.AddRow("LLRP Version", reader.NegotiatedVersion.ToString());
                table.AddRow("Manufacturer", reader.Identity?.ManufacturerId.ToString() ?? "-");
                table.AddRow("Model", reader.Identity?.ModelId.ToString() ?? "-");
                table.AddRow("Firmware", Markup.Escape(reader.Identity?.FirmwareVersion ?? "-"));
                table.AddRow("Extensions", Markup.Escape(string.Join(", ", reader.Extensions.Select(static ext => ext.Id))));
                table.AddRow("Observed Resources", observed.State.ToString());
                table.AddRow("Foreign Resources", observed.HasForeignResources switch { true => "yes", false => "no", null => "unknown" });
                console.Write(table);
            }
            return 0;
        }
        catch (Exception exception)
        {
            if (output == "json")
            {
                return DeviceJson.Exception(writer, "status", exception);
            }
            else
            {
                console.MarkupLine($"[bold red]Status failed:[/] {Markup.Escape(exception.Message)}");
            }
            return 1;
        }
    }
}
