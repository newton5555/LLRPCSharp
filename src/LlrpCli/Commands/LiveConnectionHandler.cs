using LlrpCli.Rendering;
using LlrpCli.Terminal;
using LlrpNet.Core.Diagnostics;
using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Messages.V1_0_1;
using LlrpSdk;
using Spectre.Console;

namespace LlrpCli.Commands;

/// <summary>
/// Owns reader creation, connection lifecycle, frame observation, and disposal for one Live Shell session.
/// </summary>
internal sealed class LiveConnectionHandler(
    IAnsiConsole console,
    LiveSessionContext session,
    LiveInventoryHandler inventory)
{

    public Task<bool> ReconnectAsync(CancellationToken cancellationToken)
    {
        if (session.Connection.LastOptions is not { } lastOptions)
        {
            throw new CliUsageException("No previous reader. Run 'connect <host>' first.");
        }
        // Establish a fresh session; do not resume inventory or restore resources implicitly.
        return ConnectAsync(lastOptions, cancellationToken);
    }

    public async Task<bool> ConnectAsync(CliConnectionOptions options, CancellationToken cancellationToken)
    {
        if (session.Reader is not null)
        {
            await ReleaseReaderAsync(cancellationToken);
        }
        session.CompiledPlan = null;
        session.InventoryDraft = null;

        session.FrameObserver = new DelegateFrameObserver(frame =>
        {
            if (IsBackgroundTraffic(frame) && !session.IsRawFrameMonitorActive())
            {
                // Live mode aggregates tag reports in its table. Outside explicit frame mode they remain captured,
                // but do not flood the command prompt after the user leaves the monitor with Ctrl+C.
                return;
            }

            if (session.TryDeferFrameDuringLiveMonitor(frame))
            {
                return;
            }

            if (session.IsRawFrameMonitorActive() && session.MonitorFilterType is not null)
            {
                string? messageName = null;
                try
                {
                    messageName = Helpers.CreateRegistry().DecodeMessage(frame.Bytes)?.GetType().Name;
                }
                catch { }

                if (messageName == null || !messageName.Contains(session.MonitorFilterType, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            lock (session.FrameRenderLock)
            {
                FrameRenderer.RenderObservedFrame(frame, console, includeHexDump: true);
                console.WriteLine();
            }
        });

        console.MarkupLine($"[grey]Connecting to LLRP Reader at[/] [cyan1]{Markup.Escape(options.Host)}:{options.Port}[/]...");
        options.RenderVendorMode(console);

        try
        {
            await session.Connection.OpenAsync(options, cancellationToken,
                builder => builder.WithFrameObserver(session.FrameObserver!),
                candidate =>
                {
                    candidate.ConnectionChanged += (sender, e) =>
                    {
                        if (e.PreviousState == ReaderConnectionState.Ready &&
                            e.CurrentState is ReaderConnectionState.Faulted or ReaderConnectionState.Disconnected)
                        {
                            UpdateWindowTitle("offline");
                            if (session.ActiveMonitorMode is null)
                            {
                                console.MarkupLine($"\n[bold red]✖ Reader disconnected ({Markup.Escape(options.Host)}:{options.Port}):[/] {Markup.Escape(e.Error?.Message ?? "Connection dropped")}");
                            }
                        }
                    };
                });
            UpdateWindowTitle($"{options.Host}:{options.Port}");

            console.MarkupLine("[bold springgreen2]✔ Connected successfully![/]");
            return true;
        }
        catch (Exception exception)
        {
            session.FrameObserver = null;
            UpdateWindowTitle("offline");
            console.MarkupLine($"[bold red]✖ Connection failed:[/] {Markup.Escape(exception.Message)}");
            return false;
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        if (session.Reader is null)
        {
            console.MarkupLine("[yellow]Not connected to any reader.[/]");
            return;
        }

        await ReleaseReaderAsync(cancellationToken);
        console.MarkupLine("[grey]Reader session released.[/]");
    }

    public Task DisposeAsync() => ReleaseReaderAsync(CancellationToken.None);

    private async Task ReleaseReaderAsync(CancellationToken cancellationToken)
    {
        if (session.Reader is null) { return; }
        try
        {
            await session.Connection.CloseAsync(async (reader, token) =>
            {
                if (reader.IsConnected)
                {
                    await inventory.StopAsync(token);
                }
                else if (session.InventorySession is not null)
                {
                    console.MarkupLine("[yellow]Reader offline; remote inventory stop cannot be confirmed. Inspect resources after reconnecting.[/]");
                }
            }, cancellationToken);
        }
        finally
        {
            session.FrameObserver = null;
            session.CompiledPlan = null;
            session.InventoryDraft = null;
            session.InventorySession = null;
            UpdateWindowTitle("offline");
        }
    }

    private static bool IsBackgroundTraffic(CapturedFrame frame)
    {
        if (frame.Direction != LlrpFrameDirection.Receive && frame.Direction != LlrpFrameDirection.Transmit)
        {
            return false;
        }

        try
        {
            uint messageType = LlrpMessageHeader.Decode(frame.Bytes).MessageType;
            return messageType == RO_ACCESS_REPORT.MessageType ||
                   messageType == KEEPALIVE.MessageType ||
                   messageType == KEEPALIVE_ACK.MessageType;
        }
        catch
        {
            // If the header cannot be decoded, render it as a diagnostic frame instead of hiding it.
            return false;
        }
    }

    private static void UpdateWindowTitle(string status)
    {
        try
        {
            Console.Title = $"LLRPCSharp Studio · {status}";
        }
        catch
        {
            // Ignore restricted terminals.
        }
    }
}
