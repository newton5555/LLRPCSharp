using LlrpNet.Protocol.Messages;
using LlrpNet.Protocol.Messages.V1_0_1;
using LlrpNet.Protocol.Parameters.V1_0_1;
using LlrpNet.Protocol.Enumerations.V1_0_1;

namespace LlrpSdk.Tests.Support;

// Minimal stateful inventory fixture for tests that acknowledge every resource mutation.
// It does not simulate rejected mutations or report delivery.
internal sealed class ScriptedInventoryResources
{
    private readonly Dictionary<uint, ROSpec> ros = new();
    private readonly Dictionary<uint, AccessSpec> accesses = new();

    internal ROSpec[] RoSpecs => ros.Values.ToArray();
    internal AccessSpec[] AccessSpecs => accesses.Values.ToArray();

    internal void Track(ILlrpMessage request)
    {
        switch (request)
        {
            case ADD_ROSPEC add:
                ros[add.ROSpec.ROSpecID] = add.ROSpec;
                break;
            case ENABLE_ROSPEC enable:
                UpdateRo(enable.ROSpecID, ROSpecState.Inactive);
                break;
            case START_ROSPEC start:
                UpdateRo(start.ROSpecID, ROSpecState.Active);
                break;
            case STOP_ROSPEC stop:
                UpdateRo(stop.ROSpecID, ROSpecState.Inactive);
                break;
            case DISABLE_ROSPEC disable:
                UpdateRo(disable.ROSpecID, ROSpecState.Disabled);
                break;
            case DELETE_ROSPEC delete:
                foreach (var id in ros.Keys.Where(id => delete.ROSpecID == 0 || id == delete.ROSpecID).ToArray())
                {
                    ros.Remove(id);
                }
                break;
            case ADD_ACCESSSPEC add:
                accesses[add.AccessSpec.AccessSpecID] = add.AccessSpec;
                break;
            case ENABLE_ACCESSSPEC enable:
                UpdateAccess(enable.AccessSpecID, AccessSpecState.Active);
                break;
            case DISABLE_ACCESSSPEC disable:
                UpdateAccess(disable.AccessSpecID, AccessSpecState.Disabled);
                break;
            case DELETE_ACCESSSPEC delete:
                foreach (var id in accesses.Keys.Where(id => delete.AccessSpecID == 0 || id == delete.AccessSpecID).ToArray())
                {
                    accesses.Remove(id);
                }
                break;
        }
    }

    internal void EndExecution(uint id) => UpdateRo(id, ROSpecState.Inactive);

    private void UpdateRo(uint id, ROSpecState state)
    {
        foreach (var key in ros.Keys.Where(key => id == 0 || key == id).ToArray())
        {
            ros[key] = ros[key] with { CurrentState = state };
        }
    }

    private void UpdateAccess(uint id, AccessSpecState state)
    {
        foreach (var key in accesses.Keys.Where(key => id == 0 || key == id).ToArray())
        {
            accesses[key] = accesses[key] with { CurrentState = state };
        }
    }
}
