using LlrpSdk;
using LlrpCli.Commands;

namespace LlrpCli;

internal sealed record InteractiveParameter(string Name, string Kind, int? Position, bool TakesValue,
    string[] Choices, string? CompletionSource = null, bool Repeatable = false, string? Unit = null, string[]? WhenFirst = null);

/// <summary>Advisory input metadata; the existing parsers and SDK remain authoritative.</summary>
internal static class InteractiveParameterMetadata
{
    private static InteractiveParameter Pos(string name, int index, string kind, string[]? choices = null, string? source = null) =>
        new(name, kind, index, true, choices ?? [], source);
    private static InteractiveParameter Opt(string name, string kind, string[]? choices = null, string? source = null, bool repeat = false) =>
        new(name, kind, null, true, choices ?? [], source, repeat);
    private static InteractiveParameter Flag(string name) => new(name, "flag", null, false, []);

    private static readonly InteractiveParameter[] Inventory = InventoryBasicParameters.Capture(new InventorySettings(), null)
        .Select(p => new InteractiveParameter(p.Option, p.Kind, null, true, p.Choices.ToArray(),
            p.Option == "--antennas" ? "antenna-list" : p.Option == "--mode" ? "rf-mode" : null, Unit: p.Unit))
        .Concat(InventoryAdvancedParameters.Capture(new InventorySettings()).Where(p => p.Vendor is null)
            .Select(p => new InteractiveParameter(p.Option, p.Kind, null, true, p.Choices.ToArray(), Unit: p.Unit))).ToArray();
    private static readonly string[] Banks = ["reserved", "epc", "tid", "user"];
    private static readonly string[] QueryNames = ["get-rospecs", "get-accessspecs", "get-reader-capabilities", "get-reader-config"];
    private static readonly string[] EncodeNames = [.. QueryNames, "keepalive", "keepalive-ack", "start-rospec", "stop-rospec",
        "enable-rospec", "disable-rospec", "delete-rospec"];
    private static readonly InteractiveParameter[] Confirmation = [Opt("--confirm", "confirmation"), Opt("--authorize", "authorization")];

    private static InteractiveParameter When(InteractiveParameter parameter, params string[] first) => parameter with { WhenFirst = first };
    private static InteractiveParameter[] Tag(string action)
    {
        var result = new List<InteractiveParameter> { Pos("selector", 0, "tag-selector", source: "tag-selector"),
            Opt("--antenna", "uint16", ["0"], "antenna-id"), Opt("--timeout", "uint32") };
        if (action is "read" or "write" or "erase")
        {
            result.Add(Opt("--bank", "choice", Banks)); result.Add(Opt("--word", "uint16"));
        }
        if (action is "read" or "read-tid" or "erase") { result.Add(Opt("--count", "uint16")); }
        if (action == "read-tid") { result.Add(Opt("--word", "uint16")); }
        if (action == "write") { result.Add(Opt("--data", "hex")); result.Add(Flag("--dry-run")); }
        if (action == "write-epc") { result.Add(Pos("new-epc", 1, "hex")); }
        if (action == "lock")
        {
            result.Add(Opt("--target", "choice", ["user", "epc", "tid", "access-pwd", "kill-pwd", "all"]));
            result.Add(Opt("--privilege", "choice", ["unlock", "perma-unlock", "lock", "perma-lock", "no-change"]));
        }
        if (action == "kill") { result.Add(Opt("--kill-pwd", "hex")); }
        if (action == "sequence")
        {
            result.AddRange(new[] { "--read", "--write", "--erase", "--lock", "--kill", "--op" }
                .Select(name => Opt(name, "operation-spec", repeat: true)));
        }
        if (action != "kill") { result.Add(Opt("--password", "hex")); }
        if (action is not ("read" or "read-tid")) { result.AddRange(Confirmation); }
        return result.ToArray();
    }

    private static InteractiveParameter[] Configuration(bool write)
    {
        string[] fields = write ? ["keepalive", "hold-events", "event", "antenna", "impinj", "zebra"]
            : ["keepalive", "hold-events", "events", "event", "antenna", "impinj", "zebra"];
        var result = new List<InteractiveParameter>
        {
            Pos("field", 0, "choice", fields),
            When(Pos("event", 1, "choice", ConfigurationPatch.EventNames), "event"),
            When(Pos("antenna", 1, "uint16", source: "antenna-id"), "antenna"),
            When(Pos("vendor-field", 1, "choice", source: "impinj-fields"), "impinj"),
            When(Pos("vendor-field", 1, "choice", source: "zebra-fields"), "zebra"),
        };
        if (write)
        {
            result.AddRange([
                When(Pos("interval", 1, "uint32", ["off"]), "keepalive"),
                When(Pos("state", 1, "choice", ["on", "off"]), "hold-events"),
                When(Pos("state", 2, "choice", ["on", "off"]), "event"),
                When(Opt("--power-index", "uint16", source: "tx-power"), "antenna"),
                When(Opt("--sensitivity-index", "uint16", source: "rx-sensitivity"), "antenna"),
                When(Opt("--hop-table", "uint16", source: "hop-table"), "antenna"),
                When(Opt("--channel", "uint16"), "antenna"), Opt("--confirm", "confirmation"),
            ]);
        }
        return result.ToArray();
    }

    private static InteractiveParameter[] Draft(bool ro) =>
    [
        Pos("action", 0, "choice", ["new", "copy", "show", "tree", "edit", "import", "export", "clear", "add"]),
        When(Pos("id", 1, "uint32", source: ro ? "rospec-id" : "accessspec-id"), "copy"),
        When(Pos("file", 1, "file"), "import", "export"),
        When(Pos("path", 1, "tree-path", source: ro ? "rospec-draft-path" : "accessspec-draft-path"), "tree"),
        When(Pos("edit", 1, "choice", ["set", "replace", "unset", "insert", "remove", "move"]), "edit"),
        When(Opt("--id", "uint32"), "new"),
        .. (ro ? Inventory.Where(p => p.Name is "--antennas" or "--mode" or "--tari" or "--session" or "--population")
            : [Opt("--rospec", "uint32", source: "rospec-id"), Opt("--bank", "choice", Banks), Opt("--word", "uint16"), Opt("--count", "uint16")]).Select(p => When(p, "new")),
        When(Flag("--replace"), "new", "copy", "import"), When(Flag("--overwrite"), "export"),
        .. Confirmation.Select(p => When(p, "add")),
    ];

    public static InteractiveParameter[] For(InteractiveOperation op) => op switch
    {
        InteractiveOperation.Connect => [Pos("host", 0, "host"), Pos("port", 1, "uint16"),
            Opt("--llrp", "choice", ["auto", "1.0.1", "1.1", "2.0"]), Opt("--vendor", "choice", ["auto", "impinj", "zebra", "seuic", "none"])],
        InteractiveOperation.InventorySet => Inventory,
        InteractiveOperation.InventoryLoad or InteractiveOperation.InventorySave or InteractiveOperation.ConfigurationSave or
            InteractiveOperation.ConfigurationValidate => [Pos("file", 0, "file")],
        InteractiveOperation.InventoryStatus => [Flag("--refresh")],
        InteractiveOperation.PlanCompile => [Pos("file", 0, "file"), Flag("--replace")],
        InteractiveOperation.PlanImport => [Pos("file", 0, "file"), Flag("--replace")],
        InteractiveOperation.PlanExport => [Pos("file", 0, "file"), Flag("--overwrite")],
        InteractiveOperation.PlanStart => [Flag("--retain"), .. Confirmation],
        InteractiveOperation.PlanClear or InteractiveOperation.InventoryClear or InteractiveOperation.InventoryStart or InteractiveOperation.InventoryPrepare => [Opt("--confirm", "confirmation")],
        InteractiveOperation.ResourcesDeleteAll => Confirmation,
        InteractiveOperation.ExpertReview or InteractiveOperation.TagReview => [Flag("--yes")],
        InteractiveOperation.RoSpecEnable or InteractiveOperation.RoSpecStart or InteractiveOperation.RoSpecRun =>
            [Pos("id", 0, "uint32", source: "rospec-id"), .. Confirmation],
        InteractiveOperation.RoSpecDisable or InteractiveOperation.RoSpecStop or InteractiveOperation.RoSpecAttach or InteractiveOperation.RoSpecDetach =>
            [Pos("id", 0, "uint32", source: "rospec-id")],
        InteractiveOperation.RoSpecDelete => [Pos("id", 0, "uint32", source: "rospec-id"), Opt("--confirm", "confirmation")],
        InteractiveOperation.RoSpecTree => [Pos("id", 0, "uint32", source: "rospec-id"), Pos("path", 1, "tree-path")],
        InteractiveOperation.AccessSpecEnable => [Pos("id", 0, "uint32", source: "accessspec-id"), .. Confirmation],
        InteractiveOperation.AccessSpecDisable => [Pos("id", 0, "uint32", source: "accessspec-id")],
        InteractiveOperation.AccessSpecDelete => [Pos("id", 0, "uint32", source: "accessspec-id"), Opt("--confirm", "confirmation")],
        InteractiveOperation.AccessSpecTree => [Pos("id", 0, "uint32", source: "accessspec-id"), Pos("path", 1, "tree-path")],
        InteractiveOperation.RoSpecAdd => [Opt("--id", "uint32"), .. Inventory.Where(p => p.Name is "--antennas" or "--mode" or "--tari" or "--session" or "--population"), Flag("--yes")],
        InteractiveOperation.AccessSpecAdd => [Opt("--id", "uint32"), Opt("--rospec", "uint32", source: "rospec-id"),
            Opt("--bank", "choice", Banks), Opt("--word", "uint16"), Opt("--count", "uint16"), Flag("--yes")],
        InteractiveOperation.GpoSet => [Pos("port", 0, "uint16", source: "gpo-port"), Pos("state", 1, "choice", ["on", "off"]), Opt("--confirm", "confirmation")],
        InteractiveOperation.TagRead => Tag("read"),
        InteractiveOperation.TagReadTid => Tag("read-tid"),
        InteractiveOperation.TagWrite => Tag("write"),
        InteractiveOperation.TagWriteEpc => Tag("write-epc"),
        InteractiveOperation.TagLock => Tag("lock"),
        InteractiveOperation.TagKill => Tag("kill"),
        InteractiveOperation.TagErase => Tag("erase"),
        InteractiveOperation.TagSequence => Tag("sequence"),
        InteractiveOperation.ConfigurationGet => Configuration(false),
        InteractiveOperation.ConfigurationSet => Configuration(true),
        InteractiveOperation.ConfigurationApply => [Pos("file", 0, "file"), Opt("--confirm", "confirmation")],
        InteractiveOperation.RoSpecDraft => Draft(true),
        InteractiveOperation.AccessSpecDraft => Draft(false),
        InteractiveOperation.PlanTree => [Pos("path", 0, "tree-path", source: "plan-path")],
        InteractiveOperation.PlanSet => [Pos("path", 0, "tree-path", source: "plan-path"), Pos("value", 1, "value")],
        InteractiveOperation.PlanEdit => [Pos("action", 0, "choice", ["set", "replace", "unset", "insert", "remove", "move"]),
            Pos("path", 1, "tree-path", source: "plan-path"), Flag("--then") with { Repeatable = true }],
        InteractiveOperation.ProtocolTree => [Pos("hex", 0, "hex"), Pos("path", 1, "tree-path")],
        InteractiveOperation.ProtocolEdit => [Pos("hex", 0, "hex"), Pos("action", 1, "choice", ["set", "replace", "unset", "insert", "remove", "move"]),
            Pos("path", 2, "tree-path"), Flag("--then") with { Repeatable = true }],
        InteractiveOperation.ProtocolInspect or InteractiveOperation.ProtocolDecode or InteractiveOperation.ProtocolValidate => [Pos("hex", 0, "hex")],
        InteractiveOperation.ProtocolEncode => [Pos("message", 0, "choice", EncodeNames), Opt("--llrp", "choice", ["1.0.1", "1.1", "2.0"]),
            Opt("--message-id", "uint32"), Opt("--rospec-id", "uint32", source: "rospec-id"), Opt("--requested-data", "enum")],
        InteractiveOperation.ProtocolRequest => [Pos("message", 0, "choice", QueryNames), Opt("--requested-data", "enum"),
            Opt("--antenna", "uint16", ["0"], "antenna-id"), Opt("--gpi", "uint16"), Opt("--gpo", "uint16")],
        InteractiveOperation.ProtocolSend => [Pos("hex", 0, "hex"), .. Confirmation],
        InteractiveOperation.ProtocolTransact => [Pos("hex", 0, "hex"), Opt("--response-type", "uint16"), .. Confirmation],
        _ => [],
    };
}
