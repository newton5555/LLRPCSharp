using LlrpNet.Protocol.Parameters;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpSdk.Demo.WinForms;

internal sealed partial class DemoForm
{
    private enum ScanMode { Managed, ReuseDisabled, ObserveRunning }
    private enum RoState { Disabled, Inactive, Active }
    private sealed record ExistingRo(uint Id, RoState State, bool Manual, ILlrpParameter Definition);

    private static ExistingRo ReadRo(ILlrpParameter item) => item switch
    {
        P101.ROSpec r => new(r.ROSpecID, (RoState)r.CurrentState,
            (long)r.ROBoundarySpec.ROSpecStartTrigger.ROSpecStartTriggerType == 0, r with { CurrentState = default }),
        P11.ROSpec r => new(r.ROSpecID, (RoState)r.CurrentState,
            (long)r.ROBoundarySpec.ROSpecStartTrigger.ROSpecStartTriggerType == 0, r with { CurrentState = default }),
        P20.ROSpec r => new(r.ROSpecID, (RoState)r.CurrentState,
            (long)r.ROBoundarySpec.ROSpecStartTrigger.ROSpecStartTriggerType == 0, r with { CurrentState = default }),
        _ => throw new InvalidOperationException("无法识别设备上的 ROSpec 类型。"),
    };

    private static bool HasEnabledAccess(ReaderResourceSnapshot resources, uint id) =>
        resources.AccessSpecs.Any(item => item switch
        {
            P101.AccessSpec a => (a.ROSpecID == 0 || a.ROSpecID == id) && (long)a.CurrentState != 0,
            P11.AccessSpec a => (a.ROSpecID == 0 || a.ROSpecID == id) && (long)a.CurrentState != 0,
            P20.AccessSpec a => (a.ROSpecID == 0 || a.ROSpecID == id) && (long)a.CurrentState != 0,
            _ => true,
        });

    private static byte[] EncodeRo(LlrpReader current, ExistingRo item) =>
        current.Registry.EncodeParameter(current.NegotiatedVersion, item.Definition);

    private static async Task<ReaderResourceSnapshot> ObserveCurrentAsync(LlrpReader current, CancellationToken token)
    {
        var snapshot = await current.ObserveResourcesAsync(token);
        if (!current.IsConnected ||
            current.ResourceObservation is not { State: ReaderObservedState.Synchronized } observation ||
            !ReferenceEquals(snapshot, observation.Snapshot))
        {
            throw new InvalidOperationException("设备资源状态不明确，未执行新的盘点操作。请刷新资源后重试。");
        }
        return snapshot;
    }

    private static ExistingRo MatchRo(LlrpReader current, ReaderResourceSnapshot snapshot, uint id, byte[] definition)
    {
        var existing = snapshot.RoSpecs.Select(ReadRo).SingleOrDefault(ro => ro.Id == id);
        if (existing is null || !EncodeRo(current, existing).AsSpan().SequenceEqual(definition))
        {
            throw new InvalidOperationException($"ROSpec {id} 已不存在或定义已变化，Demo 不会操作它。");
        }
        return existing;
    }

    private static async Task RestoreDisabledAsync(LlrpReader current, uint id, byte[] definition, CancellationToken token)
    {
        var snapshot = await ObserveCurrentAsync(current, token);
        var existing = MatchRo(current, snapshot, id, definition);
        if (existing.State == RoState.Inactive)
        {
            await current.RoSpecs.DisableAsync(id, token);
            snapshot = await ObserveCurrentAsync(current, token);
            existing = MatchRo(current, snapshot, id, definition);
        }
        if (existing.State != RoState.Disabled)
        {
            throw new InvalidOperationException($"未确认 ROSpec {id} 恢复停用；Demo 不会强制停止可能已被他人启动的任务。");
        }
    }

    private bool ConfirmExistingScan(ScanMode mode, uint id)
    {
        string text = mode == ScanMode.ObserveRunning
            ? $"ROSpec {id} 正在运行。只查看其上报，不会启动、停止或修改设备任务。继续查看？"
            : $"按设备上 ROSpec {id} 的原配置盘点？不会应用 Demo 的天线、功率或 TID 选项。结束后尝试恢复停用，不删除任务。仅在专用测试设备上控制已有任务。";
        return MessageBox.Show(this, text, mode == ScanMode.ObserveRunning ? "查看现有盘点" : "按现有配置盘点",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }
}
