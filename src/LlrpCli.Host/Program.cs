using System.Text.Json;
using LlrpCli.Host;

if (args.SequenceEqual(new[] { "--sdk" }))
{
    await using var sdk = new SdkSession();
    await sdk.RunAsync();
    return;
}
if (args.Length != 0)
{
    throw new ArgumentException("Usage: LlrpCli.Host [--sdk]");
}

// Experimental transport only. No physical reader or SDK operations.
var protocol = new HostProtocol();
var jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
var gate = new object();
var state = new object();
var running = false;
var frames = false;
long total = 0;
long diagnosticId = 0;
CancellationTokenSource? diagnosticCancellation = null;
Task? diagnosticTask = null;
var hints = new Dictionary<string, string>
{
    ["help"] = "List simulation commands",
    ["status"] = "Show session status",
    ["inventory start"] = "Start simulated inventory",
    ["inventory stop"] = "Stop simulated inventory",
    ["monitor frames"] = "Stream simulated LLRP frames",
    ["monitor none"] = "Close frame monitor",
    ["frames"] = "Show a multiline simulated frame",
    ["diagnose"] = "Run a cancellable simulated diagnostic",
    ["exit"] = "Close the simulated session",
};
void Send(object message)
{
    lock (gate)
    {
        Console.WriteLine(JsonSerializer.Serialize(message, jsonOptions));
        Console.Out.Flush();
    }
}
void MonitorState() => Send(new { type = "monitor", frames });
void InventorySnapshot()
{
    // Deterministic simulation, aggregated in the C# host, never individual tag events.
    var unique = (int)Math.Min(128, total / 4);
    var tags = Enumerable.Range(0, Math.Min(unique, 5)).Select(index => new
    {
        epc = $"300833B2DDD901400000{index:X4}",
        antenna = index % 4 + 1,
        reads = total / unique + (index < total % unique ? 1 : 0),
        rssi = -42 - index * 3,
    }).ToArray();
    Send(new { type = "inventory", running, total, unique, rate = running ? 360 : 0, tags });
}
using var shutdown = new CancellationTokenSource();
Send(HostProtocol.Hello(true, hints));
var pump = Task.Run(async () =>
{
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
    var tick = 0;
    while (await timer.WaitForNextTickAsync(shutdown.Token))
    {
        lock (state)
        {
            if (running)
            {
                total += 72;
                InventorySnapshot();
            }
            if (frames && ++tick % 5 == 0)
            {
                Send(new { type = "frame", text = "SIM RX KEEPALIVE | TX KEEPALIVE_ACK" });
            }
        }
    }
});
async Task DiagnoseAsync(long id, CancellationTokenSource cancellation)
{
    try
    {
        await Task.Delay(TimeSpan.FromSeconds(10), cancellation.Token);
        Send(HostProtocol.Result(id, "ok", "SIM diagnostic completed", messageId: "sim.diagnose.completed"));
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
    {
        Send(HostProtocol.Result(id, "cancelled", "SIM diagnostic cancelled", messageId: "sim.diagnose.cancelled"));
    }
    finally
    {
        lock (state)
        {
            diagnosticId = 0;
            diagnosticCancellation = null;
            cancellation.Dispose();
        }
    }
}
try
{
    while (await Console.In.ReadLineAsync() is { } line)
    {
        long id = 0;
        try
        {
            var request = protocol.Parse(line);
            if (request.IsCancel)
            {
                lock (state)
                {
                    if (diagnosticId == request.Id)
                    {
                        diagnosticCancellation?.Cancel();
                    }
                }
                continue;
            }
            id = request.Id;
            var command = request.Command!;
            lock (state)
            {
                string text;
                var code = "ok";
                HostProtocol.StatusData? data = null;
                string? simulatedPayload = null;
                switch (command)
                {
                    case "help": text = string.Join("\n", hints.Select(pair => $"{pair.Key} - {pair.Value}")); break;
                    case "status":
                        data = new("status", true, false, "", running ? "running" : "stopped", frames);
                        text = $"SIMULATED host; inventory={running}; frames={frames}"; break;
                    case "inventory start": running = true; text = "SIM inventory started"; break;
                    case "inventory stop":
                        running = false;
                        InventorySnapshot();
                        text = "SIM inventory stopped"; break;
                    case "monitor frames": frames = true; MonitorState(); text = "SIM frame stream enabled"; break;
                    case "monitor none": frames = false; MonitorState(); text = "SIM frame stream disabled"; break;
                    case "frames":
                        simulatedPayload = string.Join(" ", Enumerable.Repeat("AA55", 40));
                        text = "SIM FRAME DETAIL\n  Message: KEEPALIVE\n  Direction: RX\n  Payload: " + simulatedPayload + "\n  END FRAME DETAIL";
                        break;
                    case "diagnose":
                        if (diagnosticCancellation is not null)
                        {
                            text = "SIM diagnostic already running";
                            code = "busy";
                            break;
                        }
                        diagnosticId = id;
                        diagnosticCancellation = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
                        Send(new { type = "started", id, text = "SIM diagnostic started", cancellable = true });
                        diagnosticTask = DiagnoseAsync(id, diagnosticCancellation);
                        continue;
                    case "exit": text = "SIM session closed"; break;
                    default: text = "Unknown simulation command; use help"; code = "invalid_command"; break;
                }
                // Only known simulation paths become presentation keys. Never echo
                // an invalid command (which may contain arguments) into a key.
                var messageId = code == "invalid_command" ? "sim.invalid" :
                    code == "busy" ? "sim.diagnose.busy" : "sim." + command.Replace(' ', '.');
                if (simulatedPayload is null) { Send(HostProtocol.Result(id, code, text, data, messageId)); }
                else { Send(new { type = "result", id, code, text, data, messageId,
                    simulatedFrame = new { name = "KEEPALIVE", direction = "RX", payload = simulatedPayload.Replace(" ", "") } }); }
            }
            if (command == "exit") { break; }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            Send(HostProtocol.InvalidRequest());
        }
    }
}
finally
{
    shutdown.Cancel();
    try { await pump; } catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
    if (diagnosticTask is not null)
    {
        await diagnosticTask;
    }
}
