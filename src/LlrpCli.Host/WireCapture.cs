using LlrpNet.Core.Diagnostics;
using LlrpNet.Core.Protocol;

namespace LlrpCli.Host;

// Transport callbacks never wait for a lock, decode a message or write to stdout.
// A single consumer drains bounded batches only when requested by Diagnostics.
internal sealed class WireCapture
{
    private const int ByteLimit = 256 * 1024;
    private const int EventLimit = 128;
    private const int PreviewLimit = 4096;
    private readonly Queue<Entry> queue = new(EventLimit);
    private readonly object gate = new();
    private volatile bool enabled;
    private long generation, dropped, evicted, sequence;
    private int bytes;
    private sealed record Entry(long Sequence, long Session, long Stream, DateTimeOffset Utc,
        string Direction, int Length, byte[] Data);

    public bool Active => enabled;
    public ILlrpFrameObserver NewConnection() => new Observer(this, Interlocked.Increment(ref generation));

    private sealed class Observer(WireCapture owner, long session) : ILlrpFrameObserver
    {
        public ValueTask ObserveAsync(LlrpFrameObservation observation, CancellationToken cancellationToken = default)
        {
            if (owner.enabled && !cancellationToken.IsCancellationRequested)
            {
                owner.Append(session, observation);
            }
            return ValueTask.CompletedTask;
        }
    }

    private void Append(long session, LlrpFrameObservation frame)
    {
        if (!Monitor.TryEnter(gate))
        {
            Interlocked.Increment(ref dropped);
            return;
        }
        try
        {
            if (!enabled || session != Interlocked.Read(ref generation)) { return; }
            var data = frame.FrameBytes.Span[..Math.Min(frame.FrameBytes.Length, PreviewLimit)].ToArray();
            while (queue.Count >= EventLimit || bytes + data.Length > ByteLimit)
            {
                bytes -= queue.Dequeue().Data.Length;
                evicted++;
            }
            queue.Enqueue(new(++sequence, session, frame.ConnectionGeneration, frame.Timestamp.ToUniversalTime(),
                frame.Direction == LlrpFrameDirection.Transmit ? "TX" : "RX", frame.FrameBytes.Length, data));
            bytes += data.Length;
        }
        finally { Monitor.Exit(gate); }
    }

    private readonly Lazy<LlrpNet.Protocol.Registry.LlrpCodecRegistry> registry = new(LlrpCli.Commands.ProtocolCodecTools.CreateRegistry);

    private object Describe(Entry item)
    {
        LlrpMessageHeader? header = null;
        try { header = LlrpMessageHeader.Decode(item.Data); }
        catch (LlrpProtocolException) { }
        string? name = null;
        if (header?.MessageLength == item.Length && item.Length == item.Data.Length)
        {
            try { name = registry.Value.DecodeMessage(item.Data).GetType().Name; }
            catch (Exception) { /* Unknown/vendor payload stays available as raw hex. */ }
        }
        return new
        {
            item.Sequence, item.Session, item.Stream, item.Utc, item.Direction, item.Length, name,
            version = header?.Version.ToString(), messageType = header?.MessageType,
            id = header?.MessageId, declared = header?.MessageLength, hex = Convert.ToHexString(item.Data)
        };
    }

    // Decode only a selected frame on demand. This never submits a command,
    // uses the frame's actual version and never re-encodes or transmits bytes.
    public object Decode(string hex)
    {
        const int limit = 128;
        var status = "invalid_header";
        try
        {
            var bytes = Convert.FromHexString(hex);
            var header = LlrpCli.Commands.ProtocolCodecTools.DecodeExactHeader(bytes);
            status = "body_unavailable";
            var message = registry.Value.DecodeMessage(bytes);
            status = "projection_unavailable";
            var tree = LlrpCli.PlanParameterTree.ProjectMessage(header.Version, message, null);
            var fields = tree.Fields.Take(limit).Select(f => new { f.Path, f.Type, f.Value }).ToArray();
            return new { type = "decoded_view", hex, status = "decoded", fields, truncated = tree.Truncated || tree.Fields.Length > limit };
        }
        catch (Exception)
        {
            // Unknown or malformed frames must remain inspectable as raw bytes.
            return new { type = "decoded_view", hex, status, fields = Array.Empty<object>(), truncated = false };
        }
    }

    public object Read(string action)
    {
        List<Entry> batch = new(16);
        bool active;
        long lost, removed;
        int pending;
        lock (gate)
        {
            if (action is "start" or "stop") { enabled = action == "start"; }
            if (action == "clear")
            {
                queue.Clear();
                bytes = 0;
                Interlocked.Exchange(ref dropped, 0);
                evicted = 0;
            }
            while (batch.Count < 16 && queue.TryDequeue(out var entry))
            {
                bytes -= entry.Data.Length;
                batch.Add(entry);
            }
            active = enabled;
            lost = Interlocked.Read(ref dropped);
            removed = evicted;
            pending = queue.Count;
        }
        return new { type = "capture", action, active, dropped = lost, evicted = removed, pending,
            frames = batch.Select(Describe).ToArray() };
    }
}
