using System.Collections.Concurrent;
using LlrpCli.Rendering;
using LlrpCli.Terminal;
using LlrpSdk;
using Spectre.Console;

namespace LlrpCli.Commands;

internal enum LiveMonitorMode
{
    None,
    Live,
    Frames,
}

/// <summary>Owns foreground tag and raw-frame monitor scopes for one Live Shell session.</summary>
internal sealed class LiveMonitorHandler(IAnsiConsole console, LiveSessionContext session)
{
    internal sealed record TagStat(string Epc, ushort? AntennaId, sbyte? PeakRssi, long ReadCount, DateTime LastSeen);

    public async Task HandleAsync(string[] tokens, CancellationToken cancellationToken)
    {
        if (session.Reader is null || !session.Reader.IsConnected)
        {
            console.MarkupLine("[yellow]Not connected. Run 'connect <host>' first.[/]");
            return;
        }

        (LiveMonitorMode mode, int? seconds, string? filterType) = ParseMonitorArguments(tokens, startIndex: 1);
        await MonitorAsync(mode, seconds, filterType, cancellationToken);
    }

    /// <summary>Runs an exclusive foreground monitor. Ctrl+C leaves the monitor but does not stop inventory.</summary>
    public async Task MonitorAsync(LiveMonitorMode mode, int? seconds, string? filterType, CancellationToken cancellationToken)
    {
        if (mode == LiveMonitorMode.None)
        {
            return;
        }
        if (session.Reader is null || !session.Reader.IsConnected)
        {
            console.MarkupLine("[yellow]Not connected. Run 'connect <host>' first.[/]");
            return;
        }

        LlrpReader reader = session.Reader;
        using var monitorCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (seconds is int duration)
        {
            monitorCancellation.CancelAfter(TimeSpan.FromSeconds(duration));
        }

        ConsoleCancelEventHandler cancelHandler = (_, args) =>
        {
            args.Cancel = true;
            monitorCancellation.Cancel();
        };
        EventHandler<ReaderConnectionChangedEventArgs> connectionHandler = (_, _) =>
        {
            if (!reader.IsConnected) { monitorCancellation.Cancel(); }
        };
        session.BeginMonitor(mode, filterType);
        reader.ConnectionChanged += connectionHandler;
        Console.CancelKeyPress += cancelHandler;
        if (!reader.IsConnected) { monitorCancellation.Cancel(); }
        try
        {
            if (mode == LiveMonitorMode.Frames)
            {
                await MonitorFramesAsync(monitorCancellation.Token, filterType);
            }
            else if (string.Equals(filterType, "KEEPALIVE", StringComparison.OrdinalIgnoreCase))
            {
                await MonitorKeepaliveTableAsync(monitorCancellation.Token);
            }
            else
            {
                await MonitorTagTableAsync(monitorCancellation.Token);
            }
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
            reader.ConnectionChanged -= connectionHandler;
            var deferredFrames = session.EndMonitor();
            RenderDeferredFrames(deferredFrames);
            if (session.DeferredFramesDropped > 0)
            {
                console.MarkupLine($"[yellow]Dropped {session.DeferredFramesDropped} older deferred frames (bounded monitor buffer).[/]");
            }
            if (!reader.IsConnected)
            {
                console.MarkupLine("[yellow]Monitor ended because the reader disconnected; inspect device state after reconnecting.[/]");
            }
        }

    }

    public static (LiveMonitorMode Mode, int? Seconds, string? FilterType) ParseMonitorArguments(string[] tokens, int startIndex)
    {
        LiveMonitorMode? mode = null;
        int? seconds = null;
        string? filterType = null;
        for (int index = startIndex; index < tokens.Length; index++)
        {
            string token = tokens[index];
            string lowerToken = token.ToLowerInvariant();
            
            if (lowerToken == "--type")
            {
                if (filterType is not null || index + 1 >= tokens.Length || string.IsNullOrWhiteSpace(tokens[index + 1])
                    || tokens[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new CliUsageException("--type requires one message name.");
                }
                filterType = tokens[++index];
                continue;
            }

            if (int.TryParse(token, out int duration))
            {
                if (seconds.HasValue || duration is <= 0 or > 4294967) { throw new CliUsageException("Specify one monitor duration between 1 and 4294967 seconds."); }
                seconds = duration;
                continue;
            }
            if (mode.HasValue) { throw new CliUsageException("Specify one monitor mode."); }

            mode = lowerToken switch
            {
                "live" or "--live" or "--table" or "-t" => LiveMonitorMode.Live,
                "frames" or "--frames" or "-f" or "raw" => LiveMonitorMode.Frames,
                "none" => LiveMonitorMode.None,
                _ => throw new CliUsageException("Usage: monitor [live|frames] [duration-sec] [--type MessageName]")
            };

        }
        
        LiveMonitorMode resolvedMode = mode ?? (filterType != null ? LiveMonitorMode.Frames : LiveMonitorMode.Live);
        if (resolvedMode == LiveMonitorMode.Live && filterType is not null && !filterType.Equals("KEEPALIVE", StringComparison.OrdinalIgnoreCase)
            || resolvedMode == LiveMonitorMode.None && (seconds.HasValue || filterType is not null))
        {
            throw new CliUsageException("Use monitor frames --type <message> for frame filtering; live supports only KEEPALIVE.");
        }
        return (resolvedMode, seconds, filterType);
    }

    private async Task MonitorFramesAsync(CancellationToken cancellationToken, string? filterType)
    {
        string extraInfo = filterType != null ? $" (Filtered by type: [yellow]{Markup.Escape(filterType)}[/])" : "";
        console.MarkupLine($"[bold springgreen2]📡 Monitoring raw LLRP frames{extraInfo}. Press Ctrl+C to return to the prompt; inventory keeps running.[/]");
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Ctrl+C, a duration expiry, or host cancellation ends only this monitor scope.
        }
        finally
        {
            console.MarkupLine("[bold cyan1]✔ Frame monitor ended; monitor did not issue a stop command.[/]");
        }
    }

    private async Task MonitorTagTableAsync(CancellationToken cancellationToken)
    {
        console.MarkupLine("[bold springgreen2]📊 Monitoring live tag statistics. Press Ctrl+C to return to the prompt; inventory keeps running.[/]");
        var tagStats = new ConcurrentDictionary<string, TagStat>();
        LlrpReader reader = session.Reader!;
        InventorySession? inventorySession = session.InventorySession is { IsCompleted: false } active ? active : null;
        using var pumpCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        EventHandler<TagReportEventArgs>? reportHandler = (_, args) =>
        {
            ObserveTagReport(tagStats, args.Report);
        };

        long lastKeepaliveTicks = 0;
        EventHandler<EventArgs>? keepaliveHandler = (_, _) => Interlocked.Exchange(ref lastKeepaliveTicks, DateTime.Now.Ticks);

        Task reportPump = Task.CompletedTask;
        if (inventorySession is not null)
        {
            reportPump = PumpSessionReportsAsync(inventorySession, tagStats, pumpCancellation.Token);
        }
        else
        {
            reader.TagsReported += reportHandler;
        }
        reader.KeepaliveReceived += keepaliveHandler;
        var table = new Table { Border = TableBorder.Rounded, BorderStyle = new Style(Color.DeepSkyBlue1) }.Expand();
        table.AddColumn("[bold deepskyblue1]🏷️ EPC (Hex)[/]");
        table.AddColumn("[bold springgreen2]📡 Antenna[/]");
        table.AddColumn("[bold yellow1]📶 Peak RSSI[/]");
        table.AddColumn("[bold cyan1]🔢 Read Count[/]");
        table.AddColumn("[bold grey70]🕒 Last Seen[/]");

        try
        {
            await RunTableAsync(table, async refresh =>
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    if (inventorySession is not null && reportPump.IsCompleted && !cancellationToken.IsCancellationRequested)
                    {
                        await reportPump.ConfigureAwait(false);
                        break;
                    }
                    table.Rows.Clear();
                    IReadOnlyList<TagStat> topTags = tagStats.Values.OrderByDescending(stat => stat.LastSeen).Take(15).ToArray();
                    long totalReads = tagStats.Values.Sum(stat => stat.ReadCount);
                    foreach (TagStat tag in topTags)
                    {
                        table.AddRow($"[bold white]{tag.Epc}[/]", $"[cyan1]{tag.AntennaId?.ToString() ?? "-"}[/]", $"[yellow1]{(tag.PeakRssi is sbyte rssi ? $"{rssi} dBm" : "-")}[/]", $"[bold springgreen2]{tag.ReadCount:N0}[/]", $"[grey]{tag.LastSeen:HH:mm:ss.fff}[/]");
                    }
                    long ticks = Interlocked.Read(ref lastKeepaliveTicks);
                    string keepaliveMarkup = ticks != 0 ? $" | [grey]Heartbeat:[/] {new DateTime(ticks):HH:mm:ss}" : "";
                    table.Title = new TableTitle($"[bold white on deepskyblue1] 🏷️ LIVE TAG MONITOR [/] [grey]Unique Tags:[/] [bold yellow]{tagStats.Count}[/] | [grey]Total Reads:[/] [bold springgreen2]{totalReads:N0}[/] | [grey]Dropped reports:[/] {inventorySession?.DroppedReportCount.ToString() ?? "n/a"}{keepaliveMarkup}");
                    refresh();
                    try { await Task.Delay(100, cancellationToken); }
                    catch (OperationCanceledException) { break; }
                }
            });
        }
        finally
        {
            pumpCancellation.Cancel();
            reader.TagsReported -= reportHandler;
            reader.KeepaliveReceived -= keepaliveHandler;
            try { await reportPump.ConfigureAwait(false); }
            catch (OperationCanceledException) when (pumpCancellation.IsCancellationRequested) { }
            console.MarkupLine($"[bold cyan1]✔ Live tag monitor ended ({tagStats.Count} unique tags); monitor did not issue a stop command.[/]");
        }
    }

    private static async Task PumpSessionReportsAsync(
        InventorySession inventorySession,
        ConcurrentDictionary<string, TagStat> tagStats,
        CancellationToken cancellationToken)
    {
        await foreach (TagReport report in inventorySession.ReadReportsAsync(cancellationToken).ConfigureAwait(false))
        {
            ObserveTagReport(tagStats, report);
        }
    }

    internal static void ObserveTagReport(ConcurrentDictionary<string, TagStat> tagStats, TagReport report)
    {
        string epc = Convert.ToHexString(report.ElectronicProductCode.Span);
        if (string.IsNullOrEmpty(epc))
        {
            return;
        }

        long count = report.SeenCount ?? 1;
        DateTime now = DateTime.Now;
        tagStats.AddOrUpdate(epc,
            key => new TagStat(key, report.AntennaId, report.PeakRssi, count, now),
            (_, existing) => existing with
            {
                ReadCount = existing.ReadCount + count,
                AntennaId = report.AntennaId ?? existing.AntennaId,
                PeakRssi = report.PeakRssi ?? existing.PeakRssi,
                LastSeen = now,
            });
    }

    private async Task MonitorKeepaliveTableAsync(CancellationToken cancellationToken)
    {
        console.MarkupLine("[bold deeppink1]💓 Monitoring live heartbeats (KEEPALIVE). Press Ctrl+C to return to the prompt; inventory keeps running.[/]");
        LlrpReader reader = session.Reader!;
        long lastKeepaliveTicks = 0;
        int keepaliveCount = 0;
        
        EventHandler<EventArgs>? keepaliveHandler = (_, _) =>
        {
            Interlocked.Exchange(ref lastKeepaliveTicks, DateTime.Now.Ticks);
            Interlocked.Increment(ref keepaliveCount);
        };

        reader.KeepaliveReceived += keepaliveHandler;

        try
        {
            var table = new Table
            {
                Border = TableBorder.Rounded,
                BorderStyle = new Style(Color.DeepPink1),
                Title = new TableTitle("[bold white on deeppink1] 💓 KEEPALIVE STATUS [/]"),
                Expand = true
            };
            table.HideHeaders();
            table.AddColumn(new TableColumn("Label").RightAligned());
            table.AddColumn(new TableColumn("Value").LeftAligned());

            await RunTableAsync(table, async refresh =>
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    table.Rows.Clear();
                    long ticks = Interlocked.Read(ref lastKeepaliveTicks);
                    if (ticks != 0)
                    {
                        var lastKeepalive = new DateTime(ticks);
                        var timeSince = DateTime.Now - lastKeepalive;
                        string status = "[springgreen2]Heartbeat observed[/]";
                        
                        table.AddRow("[grey70]Status:[/]", status);
                        table.AddRow("[grey70]Last Heartbeat:[/]", $"[bold white]{lastKeepalive:HH:mm:ss}[/] [grey]({timeSince.TotalSeconds:F1}s ago)[/]");
                        table.AddRow("[grey70]Total Received:[/]", $"[bold deeppink1]{Volatile.Read(ref keepaliveCount)}[/]");
                    }
                    else
                    {
                        table.AddRow("[grey70]Status:[/]", "[yellow]Waiting for first heartbeat...[/]");
                    }
                    
                    refresh();
                    try { await Task.Delay(100, cancellationToken); }
                    catch (OperationCanceledException) { break; }
                }
            });
        }
        finally
        {
            reader.KeepaliveReceived -= keepaliveHandler;
            console.MarkupLine($"[bold cyan1]✔ Live keepalive monitor ended ({keepaliveCount} total received); monitor did not issue a stop command.[/]");
        }
    }

    private async Task RunTableAsync(Table table, Func<Action, Task> update)
    {
        if (console.Profile.Capabilities.Interactive && console.Profile.Capabilities.Ansi)
        {
            await console.Live(table).AutoClear(false).Overflow(VerticalOverflow.Ellipsis)
                .StartAsync(context => update(context.Refresh));
        }
        else
        {
            // Redirected/non-ANSI outputs cannot safely move the terminal cursor.
            await update(static () => { });
            console.Write(table);
        }
    }

    private void RenderDeferredFrames(IReadOnlyList<CapturedFrame> deferredFrames)
    {
        if (deferredFrames.Count == 0)
        {
            return;
        }

        console.MarkupLine($"[grey]Rendering {deferredFrames.Count} non-tag LLRP frame(s) deferred while the Live tag table was active:[/]");
        lock (session.FrameRenderLock)
        {
            foreach (CapturedFrame frame in deferredFrames)
            {
                FrameRenderer.RenderObservedFrame(frame, console, includeHexDump: true);
                console.WriteLine();
            }
        }
    }
}
