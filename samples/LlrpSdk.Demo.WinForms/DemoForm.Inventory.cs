using LlrpNet.Protocol.Parameters;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpSdk.Demo.WinForms;

internal sealed partial class DemoForm
{
    private enum RoState { Disabled, Inactive, Active }
    private sealed record ExistingRo(uint Id, RoState State, ILlrpParameter Definition);

    private static ExistingRo ReadRo(ILlrpParameter item) => item switch
    {
        P101.ROSpec r => new(r.ROSpecID, (RoState)r.CurrentState, r with { CurrentState = default }),
        P11.ROSpec r => new(r.ROSpecID, (RoState)r.CurrentState, r with { CurrentState = default }),
        P20.ROSpec r => new(r.ROSpecID, (RoState)r.CurrentState, r with { CurrentState = default }),
        _ => throw new InvalidOperationException("无法识别设备上的 ROSpec 类型。"),
    };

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

    private bool ConfirmReplacement(uint id) =>
        MessageBox.Show(this, $"设备上已有停用任务 ROSpec {id}。继续会删除这条任务，并按当前界面参数寻卡；停止后不会恢复原任务。",
            "替换停用任务", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
}
