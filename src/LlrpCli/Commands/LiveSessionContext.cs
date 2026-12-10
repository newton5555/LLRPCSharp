using LlrpCli.Terminal;
using LlrpSdk;

namespace LlrpCli.Commands;

/// <summary>
/// Owns the mutable state of one interactive Live Shell session.
/// </summary>
/// <remarks>
/// Lifecycle operations remain in <see cref="LiveCommand"/>. This type only
/// groups state so handlers do not depend on fields spread across the command host.
/// </remarks>
internal sealed class LiveSessionContext
{
    private readonly object monitorStateLock = new();
    private readonly Queue<CapturedFrame> deferredFrames = new();
    internal const int MaxDeferredFrames = 256;
    public long DeferredFramesDropped { get; private set; }

    public ReaderConnectionSession Connection { get; private init; } = new();
    public LlrpReader? Reader { get => Connection.Reader; init => Connection = new(value); }

    public DelegateFrameObserver? FrameObserver { get; set; }



    public InventorySession? InventorySession { get; set; }
    public InventoryPlan? CompiledPlan { get; set; }
    public InventorySettings? InventoryDraft { get; set; }


    public string? Host => Reader?.Options.Host;

    public int Port => Reader?.Options.Port ?? 5084;

    /// <summary>Serializes terminal frame rendering outside Spectre's Live display.</summary>
    public object FrameRenderLock { get; } = new();

    public bool IsConnected => Reader?.IsConnected == true;

    public LiveMonitorMode? ActiveMonitorMode { get; private set; }
    public string? MonitorFilterType { get; private set; }

    public void BeginMonitor(LiveMonitorMode mode, string? filterType = null)
    {
        lock (monitorStateLock)
        {
            if (ActiveMonitorMode.HasValue) { throw new InvalidOperationException("A foreground monitor is already active."); }
            DeferredFramesDropped = 0;
            ActiveMonitorMode = mode;
            MonitorFilterType = filterType;
        }
    }

    public IReadOnlyList<CapturedFrame> EndMonitor()
    {
        lock (monitorStateLock)
        {
            ActiveMonitorMode = null;
            MonitorFilterType = null;
            CapturedFrame[] frames = deferredFrames.ToArray();
            deferredFrames.Clear();
            return frames;
        }
    }

    public bool IsRawFrameMonitorActive()
    {
        lock (monitorStateLock)
        {
            return ActiveMonitorMode == LiveMonitorMode.Frames;
        }
    }

    public bool TryDeferFrameDuringLiveMonitor(CapturedFrame frame)
    {
        lock (monitorStateLock)
        {
            if (ActiveMonitorMode != LiveMonitorMode.Live)
            {
                return false;
            }

            if (deferredFrames.Count == MaxDeferredFrames)
            {
                deferredFrames.Dequeue();
                DeferredFramesDropped++;
            }
            deferredFrames.Enqueue(frame);
            return true;
        }
    }

}
