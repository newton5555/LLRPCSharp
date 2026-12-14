using LlrpSdk;
using Spectre.Console;

namespace LlrpCli.Commands;

internal sealed class LiveGpioHandler(IAnsiConsole console, LiveSessionContext session)
{
    public async Task<DeviceCommandResult> HandleAsync(string[] tokens, CancellationToken cancellationToken)
    {
        var reader = session.Reader;
        if (reader?.IsConnected != true)
        {
            throw new CliUsageException("Not connected. Run 'connect <host>' first.");
        }
        bool input = tokens[0].Equals("gpi", StringComparison.OrdinalIgnoreCase);
        string action = tokens.Length > 1 ? tokens[1].ToLowerInvariant() : "";
        if (tokens.Length == 2 && (action == "list" || input && action == "status"))
        {
            var snapshot = await GpioWorkflow.ReadAsync(reader, cancellationToken);
            var table = new Table().Border(TableBorder.Rounded);
            table.AddColumn("Port");
            if (input)
            {
                table.AddColumn("Configured");
                table.AddColumn("State");
                foreach (var item in snapshot.Status.Gpis)
                {
                    table.AddRow(item.GpiPortNumber.ToString(), item.Configured.ToString(), item.State.ToString());
                }
            }
            else
            {
                table.AddColumn("Reported output");
                foreach (var item in snapshot.Configuration.Gpos)
                {
                    table.AddRow(item.GpoPortNumber.ToString(), item.GpoData ? "On" : "Off");
                }
            }
            if (table.Rows.Count == 0)
            {
                console.MarkupLine("[yellow]No corresponding ports were reported; this does not prove that the hardware is absent.[/]");
            }
            else
            {
                console.Write(table);
            }
            return DeviceCommandResult.Ok(input
                ? (object)new { ports = snapshot.Status.Gpis, capturedAtUtc = snapshot.Status.CapturedAtUtc }
                : new { ports = snapshot.Configuration.Gpos, capturedAtUtc = snapshot.Status.CapturedAtUtc });
        }
        if (!input && action == "set" && tokens.Length == 5
            && ushort.TryParse(tokens[2], out ushort port) && port > 0
            && tokens[3].ToLowerInvariant() is "on" or "off"
            && tokens[4].Equals("--yes", StringComparison.OrdinalIgnoreCase))
        {
            await GpioWorkflow.SetPortAsync(reader, port, tokens[3].Equals("on", StringComparison.OrdinalIgnoreCase), cancellationToken);
            console.MarkupLine("[green]GPO write acknowledged by reader.[/]");
            return DeviceCommandResult.Ok(new { port, state = tokens[3].Equals("on", StringComparison.OrdinalIgnoreCase), acknowledged = true });
        }
        throw new CliUsageException(input ? "Usage: gpi list|status" : "Usage: gpo list | set <port> on|off --yes");
    }
}
