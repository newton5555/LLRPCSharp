using LlrpCli.Rendering;
using LlrpSdk;
using Spectre.Console;

namespace LlrpCli.Commands;

internal sealed class LivePlanHandler(IAnsiConsole console, LiveSessionContext session)
{
    public const string Usage = "plan compile <settings-file> | show | start [--retain] | stop | release --yes | clear --yes";

    public async Task HandleAsync(string[] tokens, CancellationToken cancellationToken)
    {
        var reader = session.Reader;
        if (reader?.IsConnected != true)
        {
            throw new CliUsageException("Not connected. Run 'connect <host>' first.");
        }

        string action = tokens.Length > 1 ? tokens[1].ToLowerInvariant() : "";
        switch (action)
        {
            case "compile" when tokens.Length == 3:
                var settings = ManagedSettingsWorkflow.Load(reader, tokens[2]);
                var inventory = settings.Inventory ?? throw new CliUsageException("Plan source must contain Inventory intent.");
                session.CompiledPlan = await reader.CompileInventoryPlanAsync(inventory, cancellationToken);
                console.MarkupLine("[green]Plan compiled locally; no inventory resources were deployed.[/]");
                break;
            case "show" when tokens.Length == 2:
                var plan = RequirePlan();
                console.MarkupLine($"[cyan]Compiled plan: {plan.ProtocolVersion}; {plan.AccessSpecs.Count} AccessSpec(s).[/]");
                FrameRenderer.RenderObjectTree(plan.RoSpec, "ROSpec", console);
                foreach (var access in plan.AccessSpecs)
                {
                    FrameRenderer.RenderObjectTree(access, "AccessSpec", console);
                }
                break;
            case "start" when tokens.Length == 2 || tokens.Length == 3 && tokens[2].Equals("--retain", StringComparison.OrdinalIgnoreCase):
                var lifetime = tokens.Length == 3 ? InventoryResourceLifetime.RetainOnStop : InventoryResourceLifetime.RemoveOnStop;
                session.InventorySession = await reader.StartInventoryPlanAsync(RequirePlan(), lifetime, cancellationToken);
                console.MarkupLine($"[green]Plan started ({lifetime}). Use 'monitor live' to view reports.[/]");
                break;
            case "stop" when tokens.Length == 2:
                if (reader.AppliedInventory is not { IsCallerAuthored: true })
                {
                    throw new CliUsageException("No confirmed Plan deployment to stop.");
                }
                await reader.StopInventoryAsync(cancellationToken);
                session.InventorySession = null;
                console.MarkupLine("[green]Plan stopped according to its selected resource lifetime.[/]");
                break;
            case "release" when Confirmed(tokens):
                if (reader.OperationState != ReaderOperationState.Idle)
                {
                    throw new CliUsageException("Stop the Plan before releasing local authority.");
                }
                await reader.ReleaseInventoryPlanAsync(cancellationToken);
                session.InventorySession = null;
                console.MarkupLine("[yellow]Local Plan authority released; device resources were not removed. Run 'sync' to inspect them.[/]");
                break;
            case "clear" when Confirmed(tokens):
                if (reader.OperationState != ReaderOperationState.Idle)
                {
                    throw new CliUsageException("Stop inventory before clearing the Plan.");
                }
                await reader.ClearInventoryPlanAsync(cancellationToken);
                session.InventorySession = null;
                session.CompiledPlan = null;
                console.MarkupLine("[green]Plan cleared.[/]");
                break;
            default:
                throw new CliUsageException(Usage);
        }
    }

    private InventoryPlan RequirePlan() => session.CompiledPlan ?? throw new CliUsageException("No compiled Plan. Run 'plan compile <settings-file>' first.");

    private static bool Confirmed(string[] tokens) => tokens.Length == 3 && tokens[2].Equals("--yes", StringComparison.OrdinalIgnoreCase);
}
