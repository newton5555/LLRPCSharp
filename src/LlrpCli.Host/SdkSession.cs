using System.Diagnostics;
using System.Text.Json;
using LlrpSdk;
using LlrpCli.Commands;

namespace LlrpCli.Host;

/// <summary>Experimental SDK-backed TUI transport. Uses only the frozen public SDK API.</summary>
internal sealed class SdkSession : IAsyncDisposable
{
    private const int MaxDistinctTags = 10000;
    private readonly HostProtocol protocol = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly object outputGate = new();
    private readonly object tagsGate = new();
    private readonly Dictionary<string, Observation> tags = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource shutdown = new();
    private readonly ReaderConnectionSession connection = new();
    private LlrpReader? reader => connection.Reader;
    private InventorySession? inventory;
    private readonly InventoryIntentSession intent = new();
    private readonly InventoryPlanSession plan = new();
    private readonly ExpertMutationReview expertReview = new();
    private readonly TagMutationSession tagMutation = new();
    private readonly ExpertDefinitionSession roDraft = new(true);
    private readonly ExpertDefinitionSession accessDraft = new(false);
    private CancellationTokenSource? reportCancellation;
    private Task? reportTask;
    private long total;
    private long untracked;
    private long lastTotal;
    private long lastTick = Stopwatch.GetTimestamp();
    private string endpoint => reader is { } current ? $"{current.Options.Host}:{current.Options.Port}" : "";
    private bool running;

    private sealed record Observation(ushort? Antenna, long Reads, sbyte? Rssi);

    private static readonly IReadOnlyDictionary<string, string> Hints = InteractiveCommandCatalog.CreateHints();

    private void Send(object value)
    {
        lock (outputGate)
        {
            Console.WriteLine(JsonSerializer.Serialize(value, JsonOptions));
            Console.Out.Flush();
        }
    }

    private void Snapshot()
    {
        lock (tagsGate)
        {
            long now = Stopwatch.GetTimestamp();
            double elapsed = Stopwatch.GetElapsedTime(lastTick, now).TotalSeconds;
            long rate = running && elapsed > 0 ? (long)Math.Round((total - lastTotal) / elapsed) : 0;
            lastTotal = total;
            lastTick = now;
            var sample = tags.OrderByDescending(pair => pair.Value.Reads).ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .Take(5).Select(pair => new { epc = pair.Key, antenna = pair.Value.Antenna, reads = pair.Value.Reads, rssi = pair.Value.Rssi }).ToArray();
            Send(new { type = "inventory", running, total, unique = tags.Count, rate, tags = sample, untracked, dropped = inventory?.DroppedReportCount ?? 0 });
        }
    }

    private async Task PumpAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
        try
        {
            while (await timer.WaitForNextTickAsync(shutdown.Token))
            {
                if (Volatile.Read(ref running))
                {
                    Snapshot();
                }
            }
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
    }

    private async Task ReadReportsAsync(InventorySession session, CancellationToken token)
    {
        try
        {
            await foreach (var report in session.ReadReportsAsync(token))
            {
                lock (tagsGate)
                {
                    long reads = report.SeenCount is > 0 ? report.SeenCount.Value : 1;
                    total += reads;
                    string epc = report.EpcHex;
                    if (epc.Length == 0 || (!tags.ContainsKey(epc) && tags.Count >= MaxDistinctTags))
                    {
                        untracked += reads;
                        continue;
                    }
                    tags.TryGetValue(epc, out var previous);
                    tags[epc] = new(report.AntennaId, (previous?.Reads ?? 0) + reads, report.PeakRssi);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Send(new { type = "error", text = "Report stream failed: " + ex.Message });
        }
        finally
        {
            Volatile.Write(ref running, false);
            Snapshot();
        }
    }

    private async Task StopAsync(CancellationToken token)
    {
        var session = inventory;
        if (session is null)
        {
            return;
        }
        // Stop only the SDK-managed session we own. Never use ReplaceAll or raw delete-all.
        await session.StopAsync(token);
        await ReleaseReportsAsync();
    }

    private async Task ReleaseReportsAsync()
    {
        if (reportCancellation is not null)
        {
            await reportCancellation.CancelAsync();
        }
        if (reportTask is not null)
        {
            await reportTask;
        }
        reportCancellation?.Dispose();
        reportCancellation = null;
        reportTask = null;
        Volatile.Write(ref running, false);
        Snapshot();
        inventory = null;
    }

    private async Task DisconnectAsync(CancellationToken token)
    {
        if (reader is null)
        {
            return;
        }
        try
        {
            await connection.CloseAsync(async (current, cancellationToken) =>
            {
                if (expertReview.NeedsReview && inventory is { Mode: InventorySessionMode.AttachedControl })
                {
                    throw new InvalidOperationException("Expert control transition unconfirmed; closing without another explicit stop. Inspect resources after reconnecting.");
                }
                if (plan.NeedsReview && inventory is not null)
                {
                    throw new InvalidOperationException("Previous Plan transition unconfirmed; closing without another explicit stop. Inspect remote resources after reconnecting.");
                }
                if (current.IsConnected)
                {
                    await StopAsync(cancellationToken);
                }
                else if (inventory is not null && inventory.Mode != InventorySessionMode.ObservationOnly)
                {
                    throw new InvalidOperationException("Reader offline; remote inventory stop cannot be confirmed. Inspect resources after reconnecting.");
                }
            }, token);
        }
        finally
        {
            if (inventory is not null || reportTask is not null)
            {
                await ReleaseReportsAsync();
            }
            lock (tagsGate)
            {
                tags.Clear();
                total = 0;
                untracked = 0;
                lastTotal = 0;
                lastTick = Stopwatch.GetTimestamp();
                Snapshot();
            }
            intent.Reset();
            plan.Reset();
            expertReview.Reset();
            tagMutation.Reset();
            roDraft.Reset();
            accessDraft.Reset();
            Send(new { type = "connection", connected = false, endpoint });
        }
    }

    private async Task<string> ConnectAsync(CliConnectionOptions options, bool reconnect, CancellationToken token)
    {
        if (!reconnect && connection.MatchesConnected(options))
        {
            return $"SDK connected: {endpoint}; already connected";
        }
        if (reader is not null)
        {
            // Until confirmation cards are wired, require an explicit stop/disconnect
            // for any replacement that could interrupt inventory.
            if (inventory is not null || reader.OperationState != ReaderOperationState.Idle)
            {
                throw new InvalidOperationException("Connection replacement requires stopping or explicitly releasing the current inventory first.");
            }
            if (tagMutation.NeedsReview)
            {
                throw new InvalidOperationException("Inspect the uncertain tag mutation or explicitly disconnect first.");
            }
            if (expertReview.NeedsReview)
            {
                throw new InvalidOperationException("Review uncertain expert mutation or explicitly disconnect before replacing the connection.");
            }
            if (roDraft.HasDefinition || accessDraft.HasDefinition)
            {
                throw new InvalidOperationException("Local resource definition exists. Clear it or explicitly disconnect to discard it.");
            }
            if (plan.HasDefinition)
            {
                throw new InvalidOperationException("Local Plan exists. Clear it or explicitly disconnect to discard it.");
            }
            if (intent.HasPendingChanges)
            {
                throw new InvalidOperationException("Unapplied inventory intent. Apply it or explicitly disconnect to discard it.");
            }
            await DisconnectAsync(token);
        }

        await connection.OpenAsync(options, token, builder => builder.WithRequestTimeout(TimeSpan.FromSeconds(5)));
        Send(new { type = "connection", connected = true, endpoint });
        return $"SDK connected: {endpoint}; LLRP {reader!.NegotiatedVersion}";
    }

    private async Task<string> ExecuteAsync(InteractiveCommandSpec spec, string[] arguments, CancellationToken token)
    {
        switch (spec.Operation)
        {
            case InteractiveOperation.Connect:
                return await ConnectAsync(LiveCommandParser.ParseConnect(["connect", .. arguments]), false, token);
            case InteractiveOperation.Help:
                return string.Join("\n", Hints.Select(pair => $"{pair.Key} - {pair.Value}"));
            case InteractiveOperation.Status:
                return reader is null ? "SDK disconnected" : $"SDK connected={reader.IsConnected}; endpoint={endpoint}; inventory={reader.OperationState}";
            case InteractiveOperation.Reconnect:
                return await ConnectAsync(connection.LastOptions ?? throw new InvalidOperationException("No previous reader. Run connect first."), true, token);
            case InteractiveOperation.Disconnect:
                await DisconnectAsync(token);
                return "SDK disconnected";
            case InteractiveOperation.InventoryStop:
                if (inventory is { Mode: not InventorySessionMode.Managed })
                {
                    throw new InvalidOperationException("Use rospec stop <id> --yes for controlled execution or rospec detach <id> for observation.");
                }
                if (reader?.AppliedInventory is { IsCallerAuthored: true })
                {
                    throw new InvalidOperationException("Use plan stop for caller-authored inventory.");
                }
                await StopAsync(token);
                return "SDK inventory stopped";
            case InteractiveOperation.Exit:
                await DisconnectAsync(token);
                return "SDK session closed";
            default:
                throw new ArgumentException("Unknown SDK command; use help");
        }
    }

    private async Task<(string Text, SettingsValidationResult Validation)> StartInventoryAsync(bool restart, CancellationToken token)
    {
        if (reader is null || !reader.IsConnected)
        {
            throw new InvalidOperationException("Connect a reader first.");
        }
        if (restart)
        {
            if (inventory is { Mode: not InventorySessionMode.Managed })
            {
                throw new InvalidOperationException("End the expert session before restarting ordinary inventory.");
            }
            await intent.ValidateRestartAsync(reader, inventory, token);
            await StopAsync(token);
        }
        else if (inventory is not null)
        {
            throw new InvalidOperationException("Stop the existing inventory session first.");
        }
        var (session, validation) = await intent.StartWithValidationAsync(reader, token);
        BeginReports(session);
        return (restart ? "SDK inventory restarted" : "SDK inventory started", validation);
    }

    private void BeginReports(InventorySession session)
    {
        lock (tagsGate)
        {
            tags.Clear();
            total = 0;
            untracked = 0;
            lastTotal = 0;
            lastTick = Stopwatch.GetTimestamp();
            inventory = session;
            Volatile.Write(ref running, true);
        }
        reportCancellation = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
        reportTask = ReadReportsAsync(session, reportCancellation.Token);
    }

    private sealed record OperationResult(long Id, string Code, string Text, object? Data = null);

    private static OperationResult ExpertSessionResult(long id, string action, InventorySession session, string message) =>
        new(id, "ok", message, new { kind = "expert_session", action, mode = session.Mode.ToString(),
            roSpecId = session.RoSpecId, state = session.State.ToString(), completed = session.IsCompleted, message });

    private async Task<OperationResult> RunExpertDraftAsync(long id, LlrpReader reader, bool ro, string[] arguments, CancellationToken token)
    {
        if (arguments.Length == 0)
        {
            throw new CliUsageException("draft new|copy|show|tree|edit|import|export|clear|add [arguments]");
        }
        var draft = ro ? roDraft : accessDraft;
        string action = arguments[0].ToLowerInvariant();
        var args = arguments[1..];
        bool replace = args.LastOrDefault()?.Equals("--replace", StringComparison.OrdinalIgnoreCase) == true;
        bool overwrite = args.LastOrDefault()?.Equals("--overwrite", StringComparison.OrdinalIgnoreCase) == true;
        var source = replace ? args[..^1] : args;
        string message;
        switch (action)
        {
            case "new":
                await draft.NewAsync(reader, source, replace, token);
                message = "Resource definition compiled locally";
                break;
            case "copy":
                uint target = ExpertResourceWorkflow.ParseSessionTarget(source, false);
                await draft.CopyAsync(reader, target, replace, token);
                message = "Observed resource copied locally in Disabled state";
                break;
            case "show" when args.Length == 0:
                message = "Local resource definition";
                break;
            case "tree" when args.Length <= 1:
                var tree = draft.Tree(reader, args.FirstOrDefault());
                return new(id, "ok", "Local resource parameter tree", new { kind = "expert_tree",
                    scope = "local", resource = ExpertResourceDefinition.Root(ro), resourceId = draft.Show(reader).Id, tree.Fields, tree.Truncated });
            case "edit":
                draft.Edit(reader, args, token);
                message = "Resource transaction applied locally";
                break;
            case "import" when source.Length == 1 && !source[0].StartsWith("--", StringComparison.Ordinal):
                draft.Import(reader, source[0], replace, token);
                message = "Resource definition imported locally";
                break;
            case "export" when args.Length == (overwrite ? 2 : 1) && !args[0].StartsWith("--", StringComparison.Ordinal):
                draft.Export(reader, args[0], overwrite, token);
                message = "Resource definition exported";
                break;
            case "clear" when args.Length == 0:
                draft.Reset();
                message = "Local resource definition discarded";
                break;
            case "add" when args.Length == 1 && args[0].Equals("--yes", StringComparison.OrdinalIgnoreCase):
                if (inventory is not null || plan.NeedsReview)
                {
                    throw new InvalidOperationException("End the current session and resolve Plan review before adding a resource.");
                }
                var added = await draft.AddAsync(reader, token, expertReview);
                message = $"Resource {added.Id}: add acknowledged; local definition retained";
                break;
            default:
                throw new CliUsageException("Invalid draft operation or arguments; add requires --yes, replacement requires --replace, overwrite requires --overwrite.");
        }
        return new(id, "ok", message, new { kind = "expert_definition", action, message, definition = draft.Show(reader) });
    }

    private async Task<OperationResult> RunOperationAsync(long id, InteractiveCommandSpec spec, string[] arguments, CancellationToken token)
    {
        try
        {
            bool tagOperation = spec.Operation is InteractiveOperation.TagWrite or InteractiveOperation.TagWriteEpc or
                InteractiveOperation.TagLock or InteractiveOperation.TagKill or InteractiveOperation.TagErase or InteractiveOperation.TagSequence;
            if (!tagOperation)
            {
                tagMutation.InvalidatePreview();
            }
            if (tagOperation || spec.Operation == InteractiveOperation.TagReview)
            {
                if (reader is not { IsConnected: true } accessReader)
                {
                    throw new InvalidOperationException("Connect a reader first.");
                }
                TagMutationView view;
                if (spec.Operation == InteractiveOperation.TagReview)
                {
                    bool ack = arguments.Length == 1 && arguments[0].Equals("--yes", StringComparison.OrdinalIgnoreCase);
                    if (arguments.Length != 0 && !ack)
                    {
                        throw new CliUsageException(spec.Usage);
                    }
                    if (ack && tagMutation.NeedsReview)
                    {
                        await accessReader.ObserveResourcesAsync(token);
                        if (accessReader.ObservedState != ReaderObservedState.Synchronized)
                        {
                            throw new InvalidOperationException("Reader resources are not synchronized; inspect before acknowledging tag review.");
                        }
                    }
                    view = tagMutation.Review(ack);
                }
                else
                {
                    expertReview.EnsureReady();
                    if (plan.NeedsReview || inventory is { Mode: not InventorySessionMode.Managed })
                    {
                        throw new InvalidOperationException("Resolve Plan review or end the expert session before tag access.");
                    }
                    view = await tagMutation.RunAsync(accessReader, spec.Id[4..], arguments, token);
                }
                return new(id, view.Success ? "ok" : "failed", view.Message, new { kind = "tag_mutation", mutation = view });
            }
            if (spec.Operation is InteractiveOperation.TagTargets or InteractiveOperation.TagRead or InteractiveOperation.TagReadTid)
            {
                if (reader is not { IsConnected: true } tagReader)
                {
                    throw new InvalidOperationException("Connect a reader first.");
                }
                if (spec.Operation == InteractiveOperation.TagTargets)
                {
                    lock (tagsGate)
                    {
                        var candidates = tags.OrderByDescending(pair => pair.Value.Reads).ThenBy(pair => pair.Key, StringComparer.Ordinal)
                            .Take(100).Select(pair => new { selector = "epc:" + pair.Key, epc = pair.Key, antenna = pair.Value.Antenna,
                                reads = pair.Value.Reads, rssi = pair.Value.Rssi }).ToArray();
                        return new(id, "ok", "Observed EPC candidates; select an explicit target; uniqueness not proven",
                            new { kind = "tag_targets", total = tags.Count, candidates, live = running });
                    }
                }
                string action = spec.Operation == InteractiveOperation.TagReadTid ? "read-tid" : "read";
                var input = TagReadWorkflow.Parse(action, arguments);
                expertReview.EnsureReady();
                if (plan.NeedsReview || inventory is { Mode: not InventorySessionMode.Managed })
                {
                    throw new InvalidOperationException("Resolve Plan review or end the expert session before tag access.");
                }
                var result = await TagReadWorkflow.ExecuteAsync(tagReader, action, input, token);
                var view = TagReadWorkflow.Project(action, input, result);
                return new(id, result.Success ? "ok" : "failed", result.Success ? "Tag read succeeded" : "Tag read failed",
                    new { kind = "tag_read", read = view });
            }
            if (spec.Operation == InteractiveOperation.ExpertReview)
            {
                if (reader is not { IsConnected: true } reviewReader)
                {
                    throw new InvalidOperationException("Connect a reader first.");
                }
                bool acknowledge = arguments.Length == 1 && arguments[0].Equals("--yes", StringComparison.OrdinalIgnoreCase);
                if (arguments.Length != 0 && !acknowledge)
                {
                    throw new CliUsageException(spec.Usage);
                }
                var view = await expertReview.ReviewAsync(reviewReader, acknowledge, token);
                return new(id, "ok", view.Message, new { kind = "expert_review", view.Pending, view.ReviewRequired,
                    view.ObservedState, view.RoSpecs, view.AccessSpecs, view.Message });
            }
            if (spec.Operation is InteractiveOperation.InventoryStart or InteractiveOperation.InventoryRestart or InteractiveOperation.InventoryPrepare
                or InteractiveOperation.InventoryClear or InteractiveOperation.PlanStart or InteractiveOperation.PlanClear)
            {
                expertReview.EnsureReady();
            }
            if (spec.Id.StartsWith("rospec.", StringComparison.Ordinal) || spec.Id.StartsWith("accessspec.", StringComparison.Ordinal))
            {
                if (reader is not { IsConnected: true } expertReader)
                {
                    throw new InvalidOperationException("Connect a reader first.");
                }
                bool ro = spec.Id.StartsWith("rospec.", StringComparison.Ordinal);
                string action = spec.Id[(spec.Id.IndexOf('.') + 1)..];
                if (action == "list")
                {
                    var view = ExpertResourceWorkflow.Project(expertReader, ro,
                        await ExpertResourceWorkflow.ReadAsync(expertReader, ro, token));
                    return new(id, "ok", "Resource list", new { kind = "expert_resources", view.Resource, view.Total, view.Items, view.ObservedState });
                }
                if (action == "tree")
                {
                    if (arguments.Length is < 1 or > 2)
                    {
                        throw new CliUsageException(spec.Usage);
                    }
                    uint target = ExpertResourceWorkflow.ParseSessionTarget(arguments[..1], false);
                    var observed = await ExpertResourceDefinition.ReadOneAsync(expertReader, ro, target, token);
                    var tree = PlanParameterTree.ProjectResource(expertReader.NegotiatedVersion, ExpertResourceDefinition.Root(ro),
                        observed, arguments.Length == 2 ? arguments[1] : null);
                    return new(id, "ok", "Observed resource tree (read-only)", new { kind = "expert_tree",
                        scope = "observed", resource = ExpertResourceDefinition.Root(ro), resourceId = (uint?)target,
                        fields = tree.Fields.Select(f => f with { Editable = false }).ToArray(), tree.Truncated });
                }
                if (action == "draft")
                {
                    return await RunExpertDraftAsync(id, expertReader, ro, arguments, token);
                }
                if (ro && action is ("run" or "attach"))
                {
                    bool observe = action == "attach";
                    uint target = ExpertResourceWorkflow.ParseSessionTarget(arguments, !observe);
                    if (inventory is not null || plan.NeedsReview)
                    {
                        throw new InvalidOperationException("End the current session and resolve any Plan review before opening an expert session.");
                    }
                    expertReview.EnsureReady();
                    var session = observe
                        ? await ExpertResourceWorkflow.OpenSessionAsync(expertReader, target, true, token)
                        : await expertReview.ExecuteAsync("ROSpec", target, "run",
                            () => ExpertResourceWorkflow.OpenSessionAsync(expertReader, target, false, token));
                    BeginReports(session);
                    return ExpertSessionResult(id, action, session, observe
                        ? "Observation attached; device execution unchanged" : "Existing ROSpec controlled run started");
                }
                if (ro && (action == "detach" || action == "stop" && inventory is { Mode: not InventorySessionMode.Managed }))
                {
                    bool detach = action == "detach";
                    uint target = ExpertResourceWorkflow.ParseSessionTarget(arguments, !detach);
                    var session = inventory ?? throw new InvalidOperationException("No local observation session to detach.");
                    if (session.RoSpecId != target || session.Mode != (detach ? InventorySessionMode.ObservationOnly : InventorySessionMode.AttachedControl))
                    {
                        throw new InvalidOperationException("Session mode or ROSpec ID does not match the requested operation.");
                    }
                    try
                    {
                        if (detach)
                        {
                            await ExpertResourceWorkflow.CloseSessionAsync(session, target, true, token);
                        }
                        else
                        {
                            await expertReview.ExecuteAsync("ROSpec", target, "controlled stop",
                                () => ExpertResourceWorkflow.CloseSessionAsync(session, target, false, token));
                        }
                    }
                    finally
                    {
                        // SDK can complete an attached-control handle on a failed stop.
                        // Release only a completed local consumer; never repeat a failed wire stop.
                        if (session.IsCompleted)
                        {
                            await ReleaseReportsAsync();
                        }
                    }
                    return ExpertSessionResult(id, action, session, detach
                        ? "Observation detached; device execution unchanged" : "Controlled session stopped; definition retained");
                }
                if (inventory is not null || plan.NeedsReview)
                {
                    throw new InvalidOperationException("Stop or detach the current session and resolve any Plan review before expert mutation.");
                }
                var result = await ExpertResourceWorkflow.MutateAsync(expertReader, ro, action, arguments, token, expertReview);
                return new(id, "ok", result.Message, new { kind = "expert_mutation", result.Resource, result.Action,
                    result.Id, result.RoSpecId, result.ManagedOrReserved, result.ObservedState, result.Message });
            }
            if (spec.Operation is InteractiveOperation.PlanCompile or InteractiveOperation.PlanShow
                or InteractiveOperation.PlanStart or InteractiveOperation.PlanStop
                or InteractiveOperation.PlanRelease or InteractiveOperation.PlanClear
                or InteractiveOperation.PlanImport or InteractiveOperation.PlanExport or InteractiveOperation.PlanValidate
                or InteractiveOperation.PlanTree or InteractiveOperation.PlanSet or InteractiveOperation.PlanEdit)
            {
                if (reader is not { IsConnected: true } planReader)
                {
                    throw new InvalidOperationException("Connect a reader first.");
                }
                string message;
                switch (spec.Operation)
                {
                    case InteractiveOperation.PlanCompile:
                        bool replace = arguments.LastOrDefault()?.Equals("--replace", StringComparison.OrdinalIgnoreCase) == true;
                        var sourceArgs = replace ? arguments[..^1] : arguments;
                        if (sourceArgs.Length > 1 || sourceArgs.Any(a => a.StartsWith("--", StringComparison.Ordinal)))
                        {
                            throw new CliUsageException(spec.Usage);
                        }
                        var source = sourceArgs.Length == 0 ? await intent.GetAsync(planReader, token)
                            : ManagedSettingsWorkflow.Load(planReader, sourceArgs[0]).Inventory
                                ?? throw new CliUsageException("Plan source must contain Inventory intent.");
                        await plan.CompileAsync(planReader, source, replace, token);
                        message = "Plan compiled locally";
                        break;
                    case InteractiveOperation.PlanImport:
                    case InteractiveOperation.PlanExport:
                        bool import = spec.Operation == InteractiveOperation.PlanImport;
                        string flag = import ? "--replace" : "--overwrite";
                        if (arguments.Length is < 1 or > 2 || arguments[0].StartsWith("--", StringComparison.Ordinal)
                            || arguments.Length == 2 && !arguments[1].Equals(flag, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new CliUsageException(spec.Usage);
                        }
                        if (import)
                        {
                            plan.Import(planReader, arguments[0], arguments.Length == 2, token);
                            message = "Plan imported locally";
                        }
                        else
                        {
                            plan.Export(planReader, arguments[0], arguments.Length == 2, token);
                            message = "Plan exported";
                        }
                        break;
                    case InteractiveOperation.PlanTree:
                        if (arguments.Length > 1)
                        {
                            throw new CliUsageException(spec.Usage);
                        }
                        var tree = plan.Tree(planReader, arguments.FirstOrDefault());
                        return new(id, "ok", "Local Plan parameter tree", new { kind = "plan_tree", tree.Fields, tree.Truncated });
                    case InteractiveOperation.PlanSet:
                        if (arguments.Length != 2)
                        {
                            throw new CliUsageException(spec.Usage);
                        }
                        plan.SetField(planReader, arguments[0], arguments[1], token);
                        message = "Plan field updated locally";
                        break;
                    case InteractiveOperation.PlanEdit:
                        plan.Edit(planReader, arguments, token);
                        message = "Plan transaction applied locally";
                        break;
                    case InteractiveOperation.PlanValidate:
                        plan.Validate(planReader);
                        message = "Local structure and codec roundtrip valid; device acceptance not checked";
                        break;
                    case InteractiveOperation.PlanShow:
                        message = "Plan definition";
                        break;
                    case InteractiveOperation.PlanStart:
                        if (inventory is not null)
                        {
                            throw new InvalidOperationException("Stop the existing inventory session first.");
                        }
                        if (arguments.Length > 1 || arguments.Length == 1 && !arguments[0].Equals("--retain", StringComparison.OrdinalIgnoreCase))
                        {
                            throw new CliUsageException(spec.Usage);
                        }
                        var lifetime = arguments.Length == 1 ? InventoryResourceLifetime.RetainOnStop : InventoryResourceLifetime.RemoveOnStop;
                        BeginReports(await plan.StartAsync(planReader, lifetime, token));
                        message = "Plan started";
                        break;
                    case InteractiveOperation.PlanStop:
                        await plan.StopAsync(planReader, token);
                        await ReleaseReportsAsync();
                        message = "Plan stopped";
                        break;
                    case InteractiveOperation.PlanRelease:
                    case InteractiveOperation.PlanClear:
                        if (arguments.Length != 1 || !arguments[0].Equals("--yes", StringComparison.OrdinalIgnoreCase))
                        {
                            throw new CliUsageException(spec.Usage);
                        }
                        if (inventory is not null)
                        {
                            throw new InvalidOperationException("Stop inventory before clearing or releasing the Plan.");
                        }
                        if (spec.Operation == InteractiveOperation.PlanRelease)
                        {
                            await plan.ReleaseAsync(planReader, token);
                            message = "Plan authority released; device resources not removed";
                        }
                        else
                        {
                            await plan.ClearAsync(planReader, token);
                            message = "Plan cleared";
                        }
                        break;
                    default: throw new InvalidOperationException("Unknown Plan operation.");
                }
                return new(id, "ok", message, new { kind = "plan", action = spec.Id, message, plan = plan.Show(planReader) });
            }
            if (spec.Operation is InteractiveOperation.GpiList or InteractiveOperation.GpoList or InteractiveOperation.GpoSet)
            {
                if (reader is not { IsConnected: true } gpioReader)
                {
                    throw new InvalidOperationException("Connect a reader first.");
                }
                if (spec.Operation == InteractiveOperation.GpoSet)
                {
                    var result = await GpioWorkflow.SetAsync(gpioReader, arguments, token);
                    return new(id, result.Success ? "ok" : "failed", result.Message, new
                    {
                        kind = "gpio_mutation", result.Outcome, result.Port, result.Requested, result.Before,
                        result.Readback, result.Confirmation, result.Message,
                    });
                }
                var ports = GpioWorkflow.Project(await GpioWorkflow.ReadAsync(gpioReader, token),
                    spec.Operation == InteractiveOperation.GpiList);
                return new(id, "ok", spec.Path, new
                {
                    kind = "gpio_ports", ports.Direction, ports.CapturedAtUtc, ports.Ports,
                });
            }
            if (spec.Operation is InteractiveOperation.ConfigurationShow or InteractiveOperation.ConfigurationGet
                or InteractiveOperation.ConfigurationSet or InteractiveOperation.ConfigurationSave
                or InteractiveOperation.ConfigurationValidate or InteractiveOperation.ConfigurationApply)
            {
                if (reader is not { IsConnected: true } configReader)
                {
                    throw new InvalidOperationException("Connect a reader first.");
                }
                switch (spec.Operation)
                {
                    case InteractiveOperation.ConfigurationShow:
                        var view = ReaderConfigurationWorkflow.ProjectRead(configReader,
                            await ReaderConfigurationWorkflow.ReadAsync(configReader, token));
                        return new(id, "ok", spec.Path, new
                        {
                            kind = "configuration_read", view.Settings, view.CapturedAtUtc, view.Antennas, view.Gpis, view.VendorStatusKeys, view.VendorParameters, view.Metadata,
                        });
                    case InteractiveOperation.ConfigurationGet:
                        var value = await ReaderConfigurationWorkflow.GetAsync(configReader, arguments, token);
                        return new(id, "ok", spec.Path, new { kind = "configuration_field", field = string.Join(" ", arguments), value });
                    case InteractiveOperation.ConfigurationSet:
                    case InteractiveOperation.ConfigurationApply:
                        var result = spec.Operation == InteractiveOperation.ConfigurationSet
                            ? await ReaderConfigurationWorkflow.SetAsync(configReader, arguments, token)
                            : await ReaderConfigurationWorkflow.ApplyFileAsync(configReader, arguments, token);
                        return new(id, result.Success ? "ok" : "failed", result.Message, new
                        {
                            kind = "configuration_mutation", action = spec.Id, result.Outcome, result.Confirmation,
                            result.Before, result.Candidate, result.Changes, result.Diagnostics, result.Readback, result.Message,
                        });
                    case InteractiveOperation.ConfigurationSave:
                    case InteractiveOperation.ConfigurationValidate:
                        if (arguments.Length != 1)
                        {
                            throw new CliUsageException(spec.Usage);
                        }
                        if (spec.Operation == InteractiveOperation.ConfigurationSave)
                        {
                            await ReaderConfigurationWorkflow.SaveAsync(configReader, arguments[0], token);
                            return new(id, "ok", spec.Path, new { kind = "configuration_saved", file = arguments[0] });
                        }
                        var check = await ReaderConfigurationWorkflow.ValidateFileAsync(configReader, arguments[0], token);
                        check.ThrowIfInvalid();
                        return new(id, "ok", spec.Path, new HostProtocol.SettingsValidationData("settings_validation", spec.Id,
                            check.IsValid, check.Diagnostics.Select(SettingsDiagnosticSnapshot.Capture).ToArray()));
                }
            }
            if (spec.Operation is InteractiveOperation.InventoryStart or InteractiveOperation.InventoryRestart)
            {
                var (message, startValidation) = await StartInventoryAsync(spec.Operation == InteractiveOperation.InventoryRestart, token);
                var currentReader = reader!;
                var currentIntent = await intent.GetAsync(currentReader, token);
                var appliedIntent = currentReader.AppliedInventory?.SourceSettings;
                return new(id, "ok", message, new HostProtocol.InventoryIntentData(
                    "inventory_intent", spec.Id, InventoryIntentSnapshot.Capture(currentIntent, currentReader),
                    appliedIntent is null ? null : InventoryIntentSnapshot.Capture(appliedIntent, currentReader),
                    intent.HasPendingChanges, startValidation.IsValid,
                    startValidation.Diagnostics.Select(SettingsDiagnosticSnapshot.Capture).ToArray()));
            }
            if (spec.Operation is InteractiveOperation.InventoryGet or InteractiveOperation.InventorySet
                or InteractiveOperation.InventoryValidate or InteractiveOperation.InventoryPrepare
                or InteractiveOperation.InventoryReset or InteractiveOperation.InventoryClear
                or InteractiveOperation.InventoryLoad or InteractiveOperation.InventorySave)
            {
                if (reader is null || !reader.IsConnected)
                {
                    throw new InvalidOperationException("Connect a reader first.");
                }
                SettingsValidationResult? validation = null;
                switch (spec.Operation)
                {
                    case InteractiveOperation.InventorySet:
                        validation = await intent.SetAsync(reader, arguments, token);
                        break;
                    case InteractiveOperation.InventoryValidate:
                        validation = await intent.ValidateAsync(reader, token);
                        validation.ThrowIfInvalid();
                        break;
                    case InteractiveOperation.InventoryLoad:
                    case InteractiveOperation.InventorySave:
                        if (arguments.Length != 1 || string.IsNullOrWhiteSpace(arguments[0]))
                        {
                            throw new CliUsageException(spec.Usage);
                        }
                        if (spec.Operation == InteractiveOperation.InventoryLoad)
                        {
                            validation = await intent.LoadAsync(reader, arguments[0], token);
                        }
                        else
                        {
                            await intent.SaveAsync(reader, arguments[0], token);
                        }
                        break;
                    case InteractiveOperation.InventoryReset:
                        validation = await intent.ResetToDefaultsAsync(reader, token);
                        break;
                    case InteractiveOperation.InventoryClear:
                        if (inventory is { Mode: not InventorySessionMode.Managed })
                        {
                            throw new InvalidOperationException("End the expert session before clearing ordinary inventory.");
                        }
                        if (arguments.Length != 1 || !arguments[0].Equals("--yes", StringComparison.OrdinalIgnoreCase))
                        {
                            throw new CliUsageException("Usage: inventory clear --yes");
                        }
                        await intent.ClearAsync(reader, token);
                        if (inventory is not null || reportTask is not null)
                        {
                            await ReleaseReportsAsync();
                        }
                        break;
                    case InteractiveOperation.InventoryPrepare:
                        if (inventory is not null)
                        {
                            throw new InvalidOperationException("Stop inventory before preparing another run.");
                        }
                        validation = await intent.PrepareAsync(reader, token);
                        break;
                }
                var current = await intent.GetAsync(reader, token);
                var applied = reader.AppliedInventory?.SourceSettings;
                return new(id, "ok", spec.Path, new HostProtocol.InventoryIntentData(
                    "inventory_intent", spec.Id, InventoryIntentSnapshot.Capture(current, reader),
                    applied is null ? null : InventoryIntentSnapshot.Capture(applied, reader), intent.HasPendingChanges, validation?.IsValid,
                    validation?.Diagnostics.Select(SettingsDiagnosticSnapshot.Capture).ToArray()));
            }
            if (spec.Operation is InteractiveOperation.InventoryStatus or InteractiveOperation.InventoryReports)
            {
                if (reader is null || !reader.IsConnected)
                {
                    throw new InvalidOperationException("Connect a reader first.");
                }
                if (spec.Operation == InteractiveOperation.InventoryStatus)
                {
                    bool refresh = arguments.Length == 1 && arguments[0].Equals("--refresh", StringComparison.OrdinalIgnoreCase);
                    if (arguments.Length != 0 && !refresh)
                    {
                        throw new CliUsageException(spec.Usage);
                    }
                    var state = await intent.GetStatusAsync(reader, inventory, refresh, token);
                    return new(id, "ok", "Inventory status", new HostProtocol.InventoryStatusData(
                        "inventory_status", state.Status, state.Intent, state.Applied, state.Pending,
                        state.IsCallerAuthored, state.ObservedManagedState, state.SessionState,
                        state.SessionCompleted, state.DroppedReports, state.SessionMode, state.SessionRoSpecId));
                }

                // GET_REPORT is a correlated SDK transaction, not a second report stream.
                // Keep the response bounded and never add polled rows to the live counters.
                var reports = await reader.RequestTagReportsAsync(token);
                var sample = reports.Take(100).Select(InventoryReportSnapshot.Capture).ToArray();
                return new(id, "ok", "Reader reports", new HostProtocol.InventoryReportsData(
                    "inventory_reports", reports.Count, sample));
            }
            if (spec.Operation == InteractiveOperation.Capabilities)
            {
                if (reader is null || !reader.IsConnected)
                {
                    throw new InvalidOperationException("Connect a reader first.");
                }
                var capabilities = await ReaderCapabilitiesSnapshot.RefreshAsync(reader, token);
                return new(id, "ok", "Reader capabilities", new HostProtocol.CapabilitiesData("capabilities", capabilities));
            }
            string text = await ExecuteAsync(spec, arguments, token);
            object? data = null;
            if (spec.Operation == InteractiveOperation.Status)
            {
                var snapshot = reader is { IsConnected: true } connected
                    ? ReaderStatusSnapshot.Capture(connected, connected.Options.Host, connected.Options.Port)
                    : null;
                data = new HostProtocol.StatusData("status", false, snapshot is not null, endpoint,
                    snapshot?.OperationState ?? "Idle", false, snapshot);
            }
            return new(id, "ok", text, data);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new(id, "cancelled", "SDK operation cancelled or timed out" +
                (expertReview.NeedsReview ? "; expert review required" : "") + (tagMutation.NeedsReview ? "; tag review required" : ""));
        }
        catch (SettingsValidationException ex)
        {
            return new(id, "failed", ex.Message, new HostProtocol.SettingsValidationData(
                "settings_validation", spec.Id, false, ex.Diagnostics.Select(SettingsDiagnosticSnapshot.Capture).ToArray()));
        }
        catch (Exception ex)
        {
            string message = plan.NeedsReview && spec.Operation is
                (InteractiveOperation.PlanStart or InteractiveOperation.PlanStop or InteractiveOperation.PlanClear)
                ? ex.Message + " | Plan review required: inspect resources; release authority or disconnect explicitly."
                : ex.Message;
            if (expertReview.NeedsReview)
            {
                message += " | Expert review required: resources review; inspect and explicitly acknowledge.";
            }
            if (tagMutation.NeedsReview)
            {
                message += " | Tag review required: inspect actual tag before retrying.";
            }
            return new(id, ex is ArgumentException or CliUsageException ? "invalid_command" : "failed", message);
        }
    }

    public async Task RunAsync()
    {
        Send(HostProtocol.Hello(false, Hints, InteractiveCommandCatalog.Commands));
        var pump = PumpAsync();
        Task<OperationResult>? activeTask = null;
        CancellationTokenSource? activeCancellation = null;
        long activeId = 0;
        bool cancellable = false;
        bool exiting = false;
        Task<string?> read = Task.Run(Console.ReadLine);
        try
        {
            while (true)
            {
                if (activeTask is not null)
                {
                    await Task.WhenAny(read, activeTask);
                    if (activeTask.IsCompleted)
                    {
                        var result = await activeTask;
                        activeTask = null;
                        activeCancellation?.Dispose();
                        activeCancellation = null;
                        Send(HostProtocol.Result(result.Id, result.Code, result.Text, result.Data));
                        if (exiting && result.Code == "ok")
                        {
                            break;
                        }
                        exiting = false;
                        continue;
                    }
                }
                var line = await read;
                if (line is null)
                {
                    break;
                }
                read = Task.Run(Console.ReadLine);
                long id = 0;
                try
                {
                    var request = protocol.Parse(line);
                    if (request.IsCancel)
                    {
                        if (activeTask is not null && request.Id == activeId)
                        {
                            if (cancellable)
                            {
                                await activeCancellation!.CancelAsync();
                            }
                            else
                            {
                                Send(new { type = "notice", text = "Waiting for the device operation to finish safely." });
                            }
                        }
                        continue;
                    }
                    id = request.Id;
                    if (activeTask is not null)
                    {
                        Send(HostProtocol.Result(id, "busy", "SDK operation in progress; wait for its result."));
                        continue;
                    }
                    var command = request.Command!;
                    InteractiveCommandSpec spec;
                    string[] arguments;
                    try
                    {
                        (spec, arguments) = InteractiveCommandCatalog.Resolve(command);
                    }
                    catch (CliUsageException ex)
                    {
                        Send(HostProtocol.Result(id, "invalid_command", ex.Message));
                        continue;
                    }
                    activeCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    activeId = id;
                    cancellable = spec.Cancellable;
                    exiting = spec.Operation == InteractiveOperation.Exit;
                    var operationToken = activeCancellation.Token;
                    var operationId = id;
                    Send(new { type = "started", id, text = command, cancellable });
                    activeTask = Task.Run(() => RunOperationAsync(operationId, spec, arguments, operationToken));
                }
                catch (Exception ex)
                {
                    if (id > 0)
                    {
                        Send(HostProtocol.Result(id, "failed", ex.Message));
                    }
                    else
                    {
                        Send(HostProtocol.InvalidRequest());
                    }
                }
            }
        }
        finally
        {
            if (activeTask is not null)
            {
                if (cancellable && !activeTask.IsCompleted)
                {
                    await activeCancellation!.CancelAsync();
                }
                await activeTask;
            }
            activeCancellation?.Dispose();
            await shutdown.CancelAsync();
            await pump;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await shutdown.CancelAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await DisconnectAsync(timeout.Token);
        }
        finally
        {
            if (reportTask is not null)
            {
                await reportTask;
            }
            reportCancellation?.Dispose();
            shutdown.Dispose();
        }
    }
}
