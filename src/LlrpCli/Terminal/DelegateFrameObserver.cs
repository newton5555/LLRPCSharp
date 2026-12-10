using LlrpNet.Core.Diagnostics;

namespace LlrpCli.Terminal;

public sealed record CapturedFrame(
    LlrpFrameDirection Direction,
    DateTimeOffset Timestamp,
    byte[] Bytes);

public sealed class DelegateFrameObserver : ILlrpFrameObserver
{
    private readonly Action<CapturedFrame> _onObserve;
    private readonly Queue<CapturedFrame> _capturedFrames = new();
    public const int HistoryCapacity = 2048;
    private long droppedHistoryFrames;
    public long DroppedHistoryFrames => Interlocked.Read(ref droppedHistoryFrames);
    private readonly object _lock = new();

    public DelegateFrameObserver(Action<CapturedFrame> onObserve)
    {
        _onObserve = onObserve;
    }

    public IReadOnlyList<CapturedFrame> CapturedFrames
    {
        get
        {
            lock (_lock)
            {
                return _capturedFrames.ToArray();
            }
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _capturedFrames.Clear();
            Interlocked.Exchange(ref droppedHistoryFrames, 0);
        }
    }

    public ValueTask ObserveAsync(LlrpFrameObservation observation, CancellationToken cancellationToken = default)
    {
        var frame = new CapturedFrame(
            observation.Direction,
            observation.Timestamp,
            observation.FrameBytes.ToArray());

        lock (_lock)
        {
            if (_capturedFrames.Count == HistoryCapacity)
            {
                _capturedFrames.Dequeue();
                Interlocked.Increment(ref droppedHistoryFrames);
            }
            _capturedFrames.Enqueue(frame);
        }

        try
        {
            _onObserve(frame);
        }
        catch { }

        return ValueTask.CompletedTask;
    }
}
