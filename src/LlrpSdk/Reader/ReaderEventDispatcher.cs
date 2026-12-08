using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace LlrpSdk;

/// <summary>Serial, bounded delivery of observational reader events, independent of protocol and tag-report processing.</summary>
internal sealed class ReaderEventDispatcher(LlrpReader reader, int capacity)
{
    private readonly object gate = new();
    private readonly Channel<Action> notifications = Channel.CreateBounded<Action>(
        new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false,
            SingleReader = false,
            SingleWriter = false,
        });
    private Task? worker;
    private long dropped;
    private bool completed;

    internal long DroppedCount => Interlocked.Read(ref dropped);

    internal void Publish<T>(EventHandler<T>? handlers, T args)
    {
        if (handlers is null)
        {
            return;
        }

        lock (gate)
        {
            if (completed)
            {
                return;
            }
            // Preserve already queued notifications. Overflow is observable via the counter.
            if (!notifications.Writer.TryWrite(() => Invoke(handlers, args)))
            {
                Interlocked.Increment(ref dropped);
                return;
            }
            worker ??= Task.Run(DispatchAsync);
        }
    }

    internal void ResetConnection()
    {
        lock (gate)
        {
            while (notifications.Reader.TryRead(out _)) { }
        }
    }

    internal void Complete()
    {
        lock (gate)
        {
            completed = true;
            ResetConnection();
            notifications.Writer.TryComplete();
        }
    }

    private async Task DispatchAsync()
    {
        while (await notifications.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            Action? delivery;
            lock (gate)
            {
                if (completed)
                {
                    return;
                }
                if (!notifications.Reader.TryRead(out delivery))
                {
                    continue;
                }
            }
            // Already claimed callbacks may finish after reset; never run them under the gate.
            delivery();
        }
    }

    private void Invoke<T>(EventHandler<T> handlers, T args)
    {
        foreach (EventHandler<T> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(reader, args);
            }
            catch (Exception exception)
            {
                reader.Logger.LogError(exception, "A reader event subscriber failed for connection {ConnectionId}", reader.ConnectionId);
            }
        }
    }
}
