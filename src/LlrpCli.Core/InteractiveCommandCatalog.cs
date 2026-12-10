using LlrpCli.Commands;

namespace LlrpCli;

internal enum InteractiveOperation
{
    Help, Connect, Disconnect, Reconnect, Status, Capabilities, InventoryGet, InventorySet, InventoryValidate, InventoryPrepare, InventoryStart, InventoryStop, InventoryReset, InventoryClear, InventoryLoad, InventorySave, InventoryRestart, InventoryStatus, InventoryReports, Exit,
}

internal sealed record InteractiveCommandSpec(
    InteractiveOperation Operation, string Id, string Path, string[] Aliases,
    string Usage, string Description, bool RequiresConnection, bool Cancellable,
    bool AcceptsArguments);

/// <summary>Implemented SDK-host operations only; one-shot CLI grammar is independent.</summary>
internal static class InteractiveCommandCatalog
{
    public static IReadOnlyList<InteractiveCommandSpec> Commands { get; } =
    [
        new(InteractiveOperation.Help, "help", "help", [],
            "help", "List supported SDK commands", false, false, false),
        new(InteractiveOperation.Connect, "reader.connect", "reader connect", ["connect"],
            "reader " + LiveCommandParser.ConnectUsage, "Open an LLRP session", false, true, true),
        new(InteractiveOperation.Disconnect, "reader.disconnect", "reader disconnect", ["disconnect"],
            "reader disconnect", "Stop owned inventory and disconnect", false, false, false),
        new(InteractiveOperation.Reconnect, "reader.reconnect", "reader reconnect", ["reconnect"],
            "reader reconnect", "Open a fresh connection; never resume inventory", false, true, false),
        new(InteractiveOperation.Status, "reader.status", "reader status", ["status"],
            "reader status", "Show reader and inventory state", false, false, false),
        new(InteractiveOperation.Capabilities, "reader.capabilities", "reader capabilities", ["caps"],
            "reader capabilities", "Refresh reader capabilities", true, true, false),
        new(InteractiveOperation.InventoryGet, "inventory.get", "inventory get", [],
            "inventory get", "Show current intent and applied inventory", true, true, false),
        new(InteractiveOperation.InventorySet, "inventory.set", "inventory set", [],
            InventoryPatch.Usage, "Edit local intent without deploying", true, false, true),
        new(InteractiveOperation.InventoryValidate, "inventory.validate", "inventory validate", [],
            "inventory validate", "Validate current intent without deploying", true, true, false),
        new(InteractiveOperation.InventoryPrepare, "inventory.prepare", "inventory prepare", [],
            "inventory prepare", "Deploy current intent without starting", true, false, false),
        new(InteractiveOperation.InventoryStart, "inventory.start", "inventory start", ["start"],
            "inventory start", "Start current inventory intent; preserve foreign resources", true, false, false),
        new(InteractiveOperation.InventoryStop, "inventory.stop", "inventory stop", ["stop"],
            "inventory stop", "Stop owned inventory", false, false, false),
        new(InteractiveOperation.InventoryReset, "inventory.reset", "inventory reset", [],
            "inventory reset", "Reset local intent to reader defaults without deploying", true, false, false),
        new(InteractiveOperation.InventoryClear, "inventory.clear", "inventory clear", [],
            "inventory clear --yes", "Clear managed inventory resources; retain local intent", true, false, true),
        new(InteractiveOperation.InventoryLoad, "inventory.load", "inventory load", [],
            "inventory load <file>", "Load and validate local inventory intent without deploying", true, false, true),
        new(InteractiveOperation.InventorySave, "inventory.save", "inventory save", [],
            "inventory save <file>", "Save local inventory intent to a Settings file", true, false, true),
        new(InteractiveOperation.InventoryRestart, "inventory.restart", "inventory restart", [],
            "inventory restart", "Restart owned ordinary inventory with current intent", true, false, false),
        new(InteractiveOperation.InventoryStatus, "inventory.status", "inventory status", [],
            "inventory status [--refresh]", "Show intent, applied claim, runtime and observation freshness", true, true, true),
        new(InteractiveOperation.InventoryReports, "inventory.reports", "inventory reports", [],
            "inventory reports", "Request buffered reports from reader; separate from live telemetry", true, false, false),
        new(InteractiveOperation.Exit, "exit", "exit", [],
            "exit", "Close the session", false, false, false),
    ];

    public static IReadOnlyDictionary<string, string> CreateHints()
    {
        var hints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in Commands)
        {
            foreach (var name in spec.Aliases)
            {
                hints.Add(name, spec.Usage + "; " + spec.Description);
            }
            hints.Add(spec.Path, spec.Usage + "; " + spec.Description);
        }
        return hints;
    }

    public static (InteractiveCommandSpec Spec, string[] Arguments) Resolve(string command)
    {
        var tokens = LiveCommandParser.Tokenize(command);
        foreach (var spec in Commands)
        {
            foreach (string path in spec.Aliases.Prepend(spec.Path))
            {
                var words = path.Split(' ');
                if (tokens.Length < words.Length ||
                    !words.SequenceEqual(tokens.Take(words.Length), StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }
                var arguments = tokens[words.Length..];
                if (!spec.AcceptsArguments && arguments.Length != 0)
                {
                    throw new CliUsageException(spec.Usage);
                }
                return (spec, arguments);
            }
        }
        throw new CliUsageException("Unknown SDK command; use help");
    }
}
