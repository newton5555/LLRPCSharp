using LlrpCli.Commands;

namespace LlrpCli;

internal enum InteractiveOperation
{
    Help, Connect, Disconnect, Reconnect, Status, Capabilities, InventoryGet, InventorySet, InventoryValidate, InventoryPrepare, InventoryStart, InventoryStop, InventoryReset, InventoryClear, InventoryLoad, InventorySave, InventoryRestart, InventoryStatus, InventoryReports, ConfigurationShow, ConfigurationGet, ConfigurationSet, ConfigurationSave, ConfigurationValidate, ConfigurationApply, GpiList, GpoList, GpoSet, PlanCompile, PlanShow, PlanStart, PlanStop, PlanRelease, PlanClear, PlanImport, PlanExport, PlanValidate, PlanTree, PlanSet, PlanEdit, RoSpecList, RoSpecAdd, RoSpecEnable, RoSpecDisable, RoSpecStart, RoSpecStop, RoSpecDelete, RoSpecRun, RoSpecAttach, RoSpecDetach, RoSpecTree, RoSpecDraft, AccessSpecTree, AccessSpecDraft, AccessSpecList, AccessSpecAdd, AccessSpecEnable, AccessSpecDisable, AccessSpecDelete, ExpertReview, ResourcesDeleteAll, TagTargets, TagRead, TagReadTid, TagWrite, TagWriteEpc, TagLock, TagKill, TagErase, TagSequence, TagReview, ProtocolInspect, ProtocolDecode, ProtocolValidate, ProtocolEncode, ProtocolTree, ProtocolEdit, ProtocolRequest, ProtocolTransact, ProtocolSend, Exit,
}

internal sealed record InteractiveCommandSpec(
    InteractiveOperation Operation, string Id, string Path, string[] Aliases,
    string Usage, string Description, bool RequiresConnection, bool Cancellable,
    bool AcceptsArguments)
{
    public InteractiveParameter[] Parameters => InteractiveParameterMetadata.For(Operation);
    public string RiskPolicy => Operation switch
    {
        InteractiveOperation.TagKill or InteractiveOperation.ResourcesDeleteAll => "strong",
        InteractiveOperation.ConfigurationSet or InteractiveOperation.ConfigurationApply or InteractiveOperation.GpoSet
            or InteractiveOperation.TagWrite or InteractiveOperation.TagWriteEpc or InteractiveOperation.TagErase
            or InteractiveOperation.RoSpecDelete or InteractiveOperation.AccessSpecDelete => "review",
        InteractiveOperation.TagLock or InteractiveOperation.TagSequence or InteractiveOperation.ProtocolTransact
            or InteractiveOperation.ProtocolSend or InteractiveOperation.PlanStart or InteractiveOperation.PlanClear
            or InteractiveOperation.InventoryClear or InteractiveOperation.InventoryStart or InteractiveOperation.InventoryPrepare or InteractiveOperation.RoSpecEnable or InteractiveOperation.RoSpecStart
            or InteractiveOperation.RoSpecRun or InteractiveOperation.AccessSpecEnable
            or InteractiveOperation.RoSpecDraft or InteractiveOperation.AccessSpecDraft => "dynamic",
        _ => "direct",
    };
}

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
            InventoryAdvancedParameters.Usage, "Edit local intent without deploying", true, false, true),
        new(InteractiveOperation.InventoryValidate, "inventory.validate", "inventory validate", [],
            "inventory validate", "Validate current intent without deploying", true, true, false),
        new(InteractiveOperation.InventoryPrepare, "inventory.prepare", "inventory prepare", [],
            "inventory prepare [--confirm TOKEN]", "Deploy current intent; review conflicting default IDs", true, false, true),
        new(InteractiveOperation.InventoryStart, "inventory.start", "inventory start", ["start"],
            "inventory start [--confirm TOKEN]", "Start inventory; review conflicting default IDs", true, false, true),
        new(InteractiveOperation.InventoryStop, "inventory.stop", "inventory stop", ["stop"],
            "inventory stop", "Stop owned inventory", false, false, false),
        new(InteractiveOperation.InventoryReset, "inventory.reset", "inventory reset", [],
            "inventory reset", "Reset local intent to reader defaults without deploying", true, false, false),
        new(InteractiveOperation.InventoryClear, "inventory.clear", "inventory clear", [],
            "inventory clear [--confirm TOKEN]", "Clear managed inventory resources; retain local intent", true, false, true),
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
        new(InteractiveOperation.ConfigurationShow, "configuration.show", "configuration show", [],
            "configuration show", "Read current device configuration and peripheral status", true, true, false),
        new(InteractiveOperation.ConfigurationGet, "configuration.get", "configuration get", [],
            ConfigurationPatch.GetUsage + VendorConfigurationParameters.GetUsage, "Read a configuration field", true, true, true),
        new(InteractiveOperation.ConfigurationSet, "configuration.set", "configuration set", [],
            ConfigurationPatch.SetUsage.Replace("(all set commands require --yes)", "") + VendorConfigurationParameters.SetUsage + " [--confirm TOKEN]", "Preview or confirm a configuration patch", true, false, true),
        new(InteractiveOperation.ConfigurationSave, "configuration.save", "configuration save", [],
            "configuration save <file>", "Export observed configuration only", true, false, true),
        new(InteractiveOperation.ConfigurationValidate, "configuration.validate", "configuration validate", [],
            "configuration validate <file>", "Validate a configuration-only file", true, true, true),
        new(InteractiveOperation.ConfigurationApply, "configuration.apply", "configuration apply", [],
            "configuration apply <file> [--confirm TOKEN]", "Preview or confirm a configuration-only file write", true, false, true),
        new(InteractiveOperation.GpiList, "gpi.list", "gpi list", ["gpi status"],
            "gpi list", "Read observed input port states", true, true, false),
        new(InteractiveOperation.GpoList, "gpo.list", "gpo list", [],
            "gpo list", "Read reported output port states", true, true, false),
        new(InteractiveOperation.GpoSet, "gpo.set", "gpo set", [],
            "gpo set <port> on|off [--confirm TOKEN]", "Preview or confirm one targeted output write", true, false, true),
        new(InteractiveOperation.PlanCompile, "plan.compile", "plan compile", [],
            "plan compile [<settings-file>] [--replace]", "Compile a local Plan without deploying", true, true, true),
        new(InteractiveOperation.PlanShow, "plan.show", "plan show", [],
            "plan show", "Show local definition and deployment claim", true, false, false),
        new(InteractiveOperation.PlanStart, "plan.start", "plan start", [],
            "plan start [--retain] [--authorize PHRASE --confirm TOKEN]", "Start the exact Plan with explicit resource lifetime", true, false, true),
        new(InteractiveOperation.PlanStop, "plan.stop", "plan stop", [],
            "plan stop", "Stop the owned Plan run", true, false, false),
        new(InteractiveOperation.PlanRelease, "plan.release", "plan release", [],
            "plan release", "Release Plan authority without deleting resources", true, false, true),
        new(InteractiveOperation.PlanClear, "plan.clear", "plan clear", [],
            "plan clear [--confirm TOKEN]", "Clear the stopped Plan and local definition", true, false, true),
        new(InteractiveOperation.PlanImport, "plan.import", "plan import", [],
            "plan import <file> [--replace]", "Import exact local Plan definition without deployment", true, false, true),
        new(InteractiveOperation.PlanExport, "plan.export", "plan export", [],
            "plan export <file> [--overwrite]", "Export local Plan definition only", true, false, true),
        new(InteractiveOperation.PlanValidate, "plan.validate", "plan validate", [],
            "plan validate", "Validate local graph and exact codec roundtrip; not device acceptance", true, false, false),
        new(InteractiveOperation.PlanTree, "plan.tree", "plan tree", [],
            "plan tree [<path>]", "Inspect typed local parameters and scalar choices", true, false, true),
        new(InteractiveOperation.PlanSet, "plan.set", "plan set", [],
            "plan set <path> <value>", "Edit an existing local scalar field; no deployment", true, false, true),
        new(InteractiveOperation.PlanEdit, "plan.edit", "plan edit", [],
            "plan edit set|replace PATH VALUE | unset PATH | insert PATH INDEX VALUE | remove PATH INDEX | move PATH FROM TO [--then ...]", "Edit local Plan atomically; parameter source @path or hex:BYTES", true, false, true),
        new(InteractiveOperation.RoSpecList, "rospec.list", "rospec list", [],
            "rospec list", "Read resource list", true, true, false),
        new(InteractiveOperation.RoSpecAdd, "rospec.add", "rospec add", [],
            "rospec add --id N [--antennas all|1,2] [--mode N] [--tari N] [--session 0..3] [--population N] --yes", "Direct SDK resource add; no report session", true, false, true),
        new(InteractiveOperation.RoSpecEnable, "rospec.enable", "rospec enable", [],
            "rospec enable <id> [--authorize PHRASE --confirm TOKEN]", "Direct SDK resource enable; no report session", true, false, true),
        new(InteractiveOperation.RoSpecDisable, "rospec.disable", "rospec disable", [],
            "rospec disable <id>", "Direct SDK resource disable; no report session", true, false, true),
        new(InteractiveOperation.RoSpecStart, "rospec.start", "rospec start", [],
            "rospec start <id> [--authorize PHRASE --confirm TOKEN]", "Direct SDK resource start; no report session", true, false, true),
        new(InteractiveOperation.RoSpecStop, "rospec.stop", "rospec stop", [],
            "rospec stop <id>", "Direct SDK resource stop; no report session", true, false, true),
        new(InteractiveOperation.RoSpecDelete, "rospec.delete", "rospec delete", [],
            "rospec delete <id> [--confirm TOKEN]", "Preview and confirm targeted resource deletion", true, false, true),
        new(InteractiveOperation.AccessSpecList, "accessspec.list", "accessspec list", [],
            "accessspec list", "Read resource list", true, true, false),
        new(InteractiveOperation.AccessSpecAdd, "accessspec.add", "accessspec add", [],
            "accessspec add --id N --rospec N [--bank tid|epc|user|reserved] [--word N] [--count N] --yes", "Direct SDK resource add; no report session", true, false, true),
        new(InteractiveOperation.AccessSpecEnable, "accessspec.enable", "accessspec enable", [],
            "accessspec enable <id> [--authorize PHRASE --confirm TOKEN]", "Direct SDK resource enable; no report session", true, false, true),
        new(InteractiveOperation.AccessSpecDisable, "accessspec.disable", "accessspec disable", [],
            "accessspec disable <id>", "Direct SDK resource disable; no report session", true, false, true),
        new(InteractiveOperation.AccessSpecDelete, "accessspec.delete", "accessspec delete", [],
            "accessspec delete <id> [--confirm TOKEN]", "Preview and confirm targeted resource deletion", true, false, true),
        new(InteractiveOperation.RoSpecRun, "rospec.run", "rospec run", [],
            "rospec run <id> [--authorize PHRASE --confirm TOKEN]", "Control existing ROSpec execution and receive reports", true, false, true),
        new(InteractiveOperation.RoSpecAttach, "rospec.attach", "rospec attach", [],
            "rospec attach <id>", "Observe an already running ROSpec without execution control", true, true, true),
        new(InteractiveOperation.RoSpecDetach, "rospec.detach", "rospec detach", [],
            "rospec detach <id>", "End local observation; leave device execution unchanged", true, false, true),
        new(InteractiveOperation.RoSpecTree, "rospec.tree", "rospec tree", [],
            "rospec tree <id> [<path>]", "Inspect observed ROSpec parameter tree without editing the reader", true, true, true),
        new(InteractiveOperation.AccessSpecTree, "accessspec.tree", "accessspec tree", [],
            "accessspec tree <id> [<path>]", "Inspect observed AccessSpec parameter tree without editing the reader", true, true, true),
        new(InteractiveOperation.RoSpecDraft, "rospec.draft", "rospec draft", [],
            "rospec draft new|copy|show|tree|edit|import|export|clear|add [arguments]", "Edit a local ROSpec definition; add reviews embedded operations", true, false, true),
        new(InteractiveOperation.AccessSpecDraft, "accessspec.draft", "accessspec draft", [],
            "accessspec draft new|copy|show|tree|edit|import|export|clear|add [arguments]", "Edit a local AccessSpec definition; add reviews embedded operations", true, false, true),
        new(InteractiveOperation.ResourcesDeleteAll, "resources.delete-all", "resources delete-all", [],
            "resources delete-all [--authorize PHRASE --confirm TOKEN]", "Strong confirmation to remove all standard resources including foreign definitions", true, false, true),
        new(InteractiveOperation.ExpertReview, "resources.review", "resources review", [],
            "resources review [--yes]", "Refresh both resource lists; explicitly acknowledge uncertain expert mutation", true, true, true),
        new(InteractiveOperation.TagTargets, "tag.targets", "tag targets", [],
            "tag targets", "Show locally observed EPC candidates; no implicit target", true, false, false),
        new(InteractiveOperation.TagRead, "tag.read", "tag read", [],
            "tag read <epc|tid:hex> --bank reserved|epc|tid|user [--word N] --count N [--antenna N] [--timeout N] [--password HEX]", "Read explicitly selected tag memory", true, true, true),
        new(InteractiveOperation.TagReadTid, "tag.read-tid", "tag read-tid", [],
            "tag read-tid <epc|tid:hex> [--word N] [--count N] [--antenna N] [--timeout N] [--password HEX]", "Read TID once from an explicitly selected tag", true, true, true),
        new(InteractiveOperation.TagWrite, "tag.write", "tag write", [],
            "tag write <selector> --bank BANK --word N --data HEX [--dry-run] [--confirm TOKEN]", "Explicit tag write; review before mutation", true, false, true),
        new(InteractiveOperation.TagWriteEpc, "tag.write-epc", "tag write-epc", [],
            "tag write-epc <selector> <new-epc> [--confirm TOKEN]", "Explicit tag write-epc; review before mutation", true, false, true),
        new(InteractiveOperation.TagLock, "tag.lock", "tag lock", [],
            "tag lock <selector> --target TARGET --privilege MODE [--confirm TOKEN]", "Explicit tag lock; review before mutation", true, false, true),
        new(InteractiveOperation.TagKill, "tag.kill", "tag kill", [],
            "tag kill <selector> --kill-pwd HEX [--confirm TOKEN]", "Explicit tag kill; review before mutation", true, false, true),
        new(InteractiveOperation.TagErase, "tag.erase", "tag erase", ["tag block-erase"],
            "tag erase <selector> --bank BANK --word N --count N [--confirm TOKEN]", "Explicit tag erase; review before mutation", true, false, true),
        new(InteractiveOperation.TagSequence, "tag.sequence", "tag sequence", [],
            "tag sequence <selector> --read|--write|--erase|--lock|--kill SPEC [--confirm TOKEN]", "Explicit tag sequence; review before mutation", true, false, true),
        new(InteractiveOperation.TagReview, "tag.review", "tag review", [],
            "tag review [--yes]", "Explicit tag review; review before mutation", true, false, true),
        new(InteractiveOperation.ProtocolInspect, "protocol.inspect", "protocol inspect", ["inspect"],
            "protocol inspect <hex>", "Offline protocol inspect; no reader required", false, false, true),
        new(InteractiveOperation.ProtocolDecode, "protocol.decode", "protocol decode", ["decode"],
            "protocol decode <hex>", "Offline protocol decode; no reader required", false, false, true),
        new(InteractiveOperation.ProtocolValidate, "protocol.validate", "protocol validate", ["validate"],
            "protocol validate <hex>", "Offline protocol validate; no reader required", false, false, true),
        new(InteractiveOperation.ProtocolEncode, "protocol.encode", "protocol encode", ["encode"],
            "protocol encode <message> [--llrp VERSION] [--message-id N] [--rospec-id N] [--requested-data DATA]", "Offline protocol encode; no reader required", false, false, true),
        new(InteractiveOperation.ProtocolTree, "protocol.tree", "protocol tree", [],
            "protocol tree <hex> [message.path]", "Offline protocol tree; no reader required", false, false, true),
        new(InteractiveOperation.ProtocolEdit, "protocol.edit", "protocol edit", [],
            "protocol edit <hex> set|replace|unset|insert|remove|move ... [--then ...]", "Offline protocol edit; no reader required", false, false, true),
        new(InteractiveOperation.ProtocolRequest, "protocol.request", "protocol request", [],
            "protocol request get-rospecs|get-accessspecs|get-reader-capabilities|get-reader-config [--requested-data DATA] [--antenna N] [--gpi N] [--gpo N]", "Typed query on negotiated connection", true, true, true),
        new(InteractiveOperation.ProtocolTransact, "protocol.transact", "protocol transact", [],
            "protocol transact <hex> --response-type N [--authorize PHRASE --confirm TOKEN]", "Exact raw correlated transaction", true, false, true),
        new(InteractiveOperation.ProtocolSend, "protocol.send", "protocol send", [],
            "protocol send <hex> [--authorize PHRASE --confirm TOKEN]", "Send exact frame without waiting for response", true, false, true),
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
