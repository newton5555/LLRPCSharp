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
            var items = ro ? await reader.RoSpecs.GetAllAsync(cancellationToken) : await reader.AccessSpecs.GetAllAsync(cancellationToken);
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
                var (id, settings) = ParseRoAdd(tokens[2..^1]);
                WarnManaged(reader, true, id);
                await reader.RoSpecs.AddDefaultAsync(id, settings, cancellationToken);
                console.MarkupLine($"[green]ROSpec {id} added in Disabled state.[/]");
            }
            else
            {
                var (id, roId, attached) = ParseAccessAdd(tokens[2..^1]);
                // Reuse the SDK compiler for the negotiated wire format; no CLI-built protocol graph.
                var plan = await reader.CompileInventoryPlanAsync(new InventorySettings { AttachedData = attached }, cancellationToken);
                ILlrpParameter parameter = Retarget(plan.AccessSpecs.Single(), id, roId);
                WarnManaged(reader, false, id);
                await reader.AccessSpecs.AddAsync(parameter, cancellationToken);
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
            if (ro)
            {
                await (action switch
                {
                    "enable" => reader.RoSpecs.EnableAsync(id, cancellationToken),
                    "disable" => reader.RoSpecs.DisableAsync(id, cancellationToken),
                    "start" => reader.RoSpecs.StartAsync(id, cancellationToken),
                    "stop" => reader.RoSpecs.StopAsync(id, cancellationToken),
                    _ => reader.RoSpecs.DeleteAsync(id, cancellationToken),
                });
            }
            else
            {
                await (action switch
                {
                    "enable" => reader.AccessSpecs.EnableAsync(id, cancellationToken),
                    "disable" => reader.AccessSpecs.DisableAsync(id, cancellationToken),
                    _ => reader.AccessSpecs.DeleteAsync(id, cancellationToken),
                });
            }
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
        bool managed = ro
            ? id == LlrpReader.ManagedInventoryRoSpecId || reader.AppliedInventory?.RoSpecId == id
            : id == LlrpReader.ManagedInventoryAttachedDataAccessSpecId || reader.AppliedInventory?.AccessSpecIds.Contains(id) == true;
        if (managed)
        {
            console.MarkupLine("[yellow]Expert mutation targets a managed/reserved resource; SDK authority may be invalidated.[/]");
        }
    }

    internal static (uint Id, InventorySettings Settings) ParseRoAdd(string[] args)
    {
        var options = ParsePairs(args, "--id", "--antennas", "--mode", "--tari", "--session", "--population");
        uint id = RequiredId(options, "--id");
        var patch = args.Chunk(2).Where(pair => !pair[0].Equals("--id", StringComparison.OrdinalIgnoreCase)).SelectMany(pair => pair).ToArray();
        return (id, patch.Length == 0 ? new InventorySettings() : InventoryPatch.Parse(patch)(new InventorySettings()));
    }

    internal static (uint Id, uint RoId, AttachedDataOptions Settings) ParseAccessAdd(string[] args)
    {
        var options = ParsePairs(args, "--id", "--rospec", "--bank", "--word", "--count");
        uint id = RequiredId(options, "--id");
        uint roId = RequiredId(options, "--rospec");
        ushort word = options.TryGetValue("--word", out string? pointer) ? Helpers.ParseUInt16(pointer, "--word") : (ushort)0;
        ushort count = options.TryGetValue("--count", out string? words) ? Helpers.ParseUInt16(words, "--count") : (ushort)6;
        if (count == 0) { throw new CliUsageException("--count must be greater than zero."); }
        return (id, roId, new AttachedDataOptions
        {
            Enabled = true,
            MemoryBank = (ushort)TagAccessCliRequest.ParseBank(options.GetValueOrDefault("--bank", "tid")),
            WordPointer = word,
            WordCount = count,
        });
    }

    internal static ILlrpParameter Retarget(ILlrpParameter parameter, uint id, uint roId) => parameter switch
    {
        P101.AccessSpec p => p with { AccessSpecID = id, ROSpecID = roId },
        P11.AccessSpec p => p with { AccessSpecID = id, ROSpecID = roId },
        P20.AccessSpec p => p with { AccessSpecID = id, ROSpecID = roId },
        _ => throw new InvalidOperationException("Unexpected AccessSpec protocol type."),
    };

    private static Dictionary<string, string> ParsePairs(string[] args, params string[] allowed)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || !allowed.Contains(args[i], StringComparer.OrdinalIgnoreCase)
                || args[i + 1].StartsWith("--", StringComparison.Ordinal) || !result.TryAdd(args[i], args[i + 1]))
            {
                throw new CliUsageException("Unknown, missing or duplicate resource option.");
            }
        }
        return result;
    }

    private static uint RequiredId(Dictionary<string, string> options, string name) =>
        options.TryGetValue(name, out string? value) && uint.TryParse(value, out uint id) && id > 0
            ? id : throw new CliUsageException($"{name} requires an explicit non-zero resource ID.");
}
