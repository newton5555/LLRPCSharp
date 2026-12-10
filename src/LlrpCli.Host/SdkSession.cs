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
                if (current.IsConnected)
                {
                    await StopAsync(cancellationToken);
                }
                else if (inventory is not null)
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
            case InteractiveOperation.InventoryRestart:
            case InteractiveOperation.InventoryStart:
                if (reader is null || !reader.IsConnected)
                {
                    throw new InvalidOperationException("Connect a reader first.");
                }
                bool restart = spec.Operation == InteractiveOperation.InventoryRestart;
                if (restart)
                {
                    await intent.ValidateRestartAsync(reader, inventory, token);
                    await StopAsync(token);
                }
                else if (inventory is not null)
                {
                    throw new InvalidOperationException("Stop the existing inventory session first.");
                }
                var session = await intent.StartAsync(reader, token);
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
                return restart ? "SDK inventory restarted" : "SDK inventory started";
            case InteractiveOperation.InventoryStop:
                await StopAsync(token);
                return "SDK inventory stopped";
            case InteractiveOperation.Exit:
                await DisconnectAsync(token);
                return "SDK session closed";
            default:
                throw new ArgumentException("Unknown SDK command; use help");
        }
    }

    private sealed record OperationResult(long Id, string Code, string Text, object? Data = null);

    private async Task<OperationResult> RunOperationAsync(long id, InteractiveCommandSpec spec, string[] arguments, CancellationToken token)
    {
        try
        {
            if (spec.Operation is InteractiveOperation.InventoryGet or InteractiveOperation.InventorySet
                or InteractiveOperation.InventoryValidate or InteractiveOperation.InventoryPrepare
                or InteractiveOperation.InventoryReset or InteractiveOperation.InventoryClear
                or InteractiveOperation.InventoryLoad or InteractiveOperation.InventorySave)
            {
                if (reader is null || !reader.IsConnected)
                {
                    throw new InvalidOperationException("Connect a reader first.");
                }
                bool? isValid = null;
                switch (spec.Operation)
                {
                    case InteractiveOperation.InventorySet:
                        isValid = (await intent.SetAsync(reader, arguments, token)).IsValid;
                        break;
                    case InteractiveOperation.InventoryValidate:
                        var validation = await intent.ValidateAsync(reader, token);
                        validation.ThrowIfInvalid();
                        isValid = validation.IsValid;
                        break;
                    case InteractiveOperation.InventoryLoad:
                    case InteractiveOperation.InventorySave:
                        if (arguments.Length != 1 || string.IsNullOrWhiteSpace(arguments[0]))
                        {
                            throw new CliUsageException(spec.Usage);
                        }
                        if (spec.Operation == InteractiveOperation.InventoryLoad)
                        {
                            isValid = (await intent.LoadAsync(reader, arguments[0], token)).IsValid;
                        }
                        else
                        {
                            await intent.SaveAsync(reader, arguments[0], token);
                        }
                        break;
                    case InteractiveOperation.InventoryReset:
                        isValid = (await intent.ResetToDefaultsAsync(reader, token)).IsValid;
                        break;
                    case InteractiveOperation.InventoryClear:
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
                        await intent.PrepareAsync(reader, token);
                        break;
                }
                var current = await intent.GetAsync(reader, token);
                var applied = reader.AppliedInventory?.SourceSettings;
                return new(id, "ok", spec.Path, new HostProtocol.InventoryIntentData(
                    "inventory_intent", spec.Id, InventoryIntentSnapshot.Capture(current),
                    applied is null ? null : InventoryIntentSnapshot.Capture(applied), intent.HasPendingChanges, isValid));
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
                        state.SessionCompleted, state.DroppedReports));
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
            return new(id, "cancelled", "SDK operation cancelled or timed out");
        }
        catch (Exception ex)
        {
            return new(id, ex is ArgumentException or CliUsageException ? "invalid_command" : "failed", ex.Message);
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
                    var command = request.Command!;
                    if (activeTask is not null)
                    {
                        Send(HostProtocol.Result(id, "busy", "SDK operation in progress; wait for its result."));
                        continue;
                    }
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
