using LlrpCli.Rendering;
using LlrpNet.Protocol.Parameters;
using LlrpSdk;
using Spectre.Console;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpCli.Commands;

internal sealed class LiveExpertHandler(IAnsiConsole console, LiveSessionContext session)
{
    public const string RoUsage = "rospec list | add --id N [--antennas all|1,2] [--mode N] [--tari N] [--session 0..3] [--population N] --yes | enable|disable|start|stop|delete <id> --yes";
    public const string AccessUsage = "accessspec list | add --id N --rospec N [--bank tid|epc|user|reserved] [--word N] [--count N] --yes | enable|disable|delete <id> --yes";

    public async Task HandleAsync(string[] tokens, CancellationToken cancellationToken)
    {
        var reader = session.Reader;
        if (reader?.IsConnected != true) { throw new CliUsageException("Not connected. Run 'connect <host>' first."); }
        bool ro = tokens[0].Equals("rospec", StringComparison.OrdinalIgnoreCase);
        string usage = ro ? RoUsage : AccessUsage;
        string action = tokens.Length > 1 ? tokens[1].ToLowerInvariant() : "";
        if (action == "list")
        {
            if (tokens.Length != 2) { throw new CliUsageException(usage); }
            var items = await ExpertResourceWorkflow.ReadAsync(reader, ro, cancellationToken);
            RenderResources(console, ro ? "ROSpec" : "AccessSpec", items);
            return;
        }

        if (tokens.Length < 4 || !tokens[^1].Equals("--yes", StringComparison.OrdinalIgnoreCase))
        {
            throw new CliUsageException(usage);
        }
        if (action == "add")
        {
            if (ro)
            {
                var (id, settings) = ExpertResourceWorkflow.ParseRoAdd(tokens[2..^1]);
                WarnManaged(reader, true, id);
                await ExpertResourceWorkflow.AddRoAsync(reader, id, settings, cancellationToken);
                console.MarkupLine($"[green]ROSpec {id} added in Disabled state.[/]");
            }
            else
            {
                var (id, roId, attached) = ExpertResourceWorkflow.ParseAccessAdd(tokens[2..^1]);
                WarnManaged(reader, false, id);
                await ExpertResourceWorkflow.AddAccessAsync(reader, id, roId, attached, cancellationToken);
                console.MarkupLine($"[green]AccessSpec {id} added for ROSpec {roId} in Disabled state (read-only, matches all eligible tags).[/]");
            }
        }
        else
        {
            if (tokens.Length != 4 || !uint.TryParse(tokens[2], out uint id) || id == 0)
            {
                throw new CliUsageException(usage);
            }
            if (action is not ("enable" or "disable" or "delete") && !(ro && action is ("start" or "stop")))
            {
                throw new CliUsageException(usage);
            }
            WarnManaged(reader, ro, id);
            await ExpertResourceWorkflow.ControlAsync(reader, ro, action, id, cancellationToken);
            console.MarkupLine($"[green]{(ro ? "ROSpec" : "AccessSpec")} {id}: {action} acknowledged.[/]");
        }

        if (reader.ObservedState == ReaderObservedState.Stale)
        {
            console.MarkupLine("[yellow]Observed resource state is stale; DesiredState was retained. Run 'sync' to inspect actual resources.[/]");
        }
    }

    internal static void RenderResources(IAnsiConsole console, string name, IReadOnlyList<ILlrpParameter> items)
    {
        console.MarkupLine($"[cyan]{name}: {items.Count} item(s).[/]");
        foreach (var item in items) { FrameRenderer.RenderObjectTree(item, name, console); }
    }

    private void WarnManaged(LlrpReader reader, bool ro, uint id)
    {
        bool managed = ExpertResourceWorkflow.ManagedOrReserved(reader, ro, id);
        if (managed)
        {
            console.MarkupLine("[yellow]Expert mutation targets a managed/reserved resource; SDK authority may be invalidated.[/]");
        }
    }

}
