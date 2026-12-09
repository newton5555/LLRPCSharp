using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Parameters;
using LlrpNet.Protocol.Registry;
using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;

namespace LlrpSdk;

/// <summary>Validates and snapshots the protocol graph before any deployment mutation.</summary>
internal sealed record InventoryPlanGraph(
    ILlrpParameter RoSpec, uint RoSpecId, IReadOnlyDictionary<uint, ILlrpParameter> AccessSpecs,
    InventoryStartTriggerType StartTrigger)
{
    internal static InventoryPlanGraph Create(
        InventoryPlan plan, ILlrpProtocolAdapter adapter, LlrpCodecRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(plan.RoSpec);
        ArgumentNullException.ThrowIfNull(plan.AccessSpecs);
        if (plan.ProtocolVersion != adapter.Version)
        {
            throw new ArgumentException("The plan protocol version must match the connected reader.", nameof(plan));
        }

        var accessSpecs = plan.AccessSpecs.ToArray();

        ILlrpParameter Snapshot(ILlrpParameter parameter)
        {
            var bytes = registry.EncodeParameter(adapter.Version, parameter);
            var copy = registry.DecodeParameter(adapter.Version, bytes).Parameter;
            if (!bytes.AsSpan().SequenceEqual(registry.EncodeParameter(adapter.Version, copy)))
            {
                throw new ArgumentException("The plan cannot be round-tripped without changing its wire definition.", nameof(plan));
            }

            return copy;
        }

        uint roId = adapter.GetRoSpecId(plan.RoSpec);
        if (roId == 0 || adapter.GetRoSpecRuntimeState(plan.RoSpec) != InventoryRuntimeState.Disabled)
        {
            throw new ArgumentException("The ROSpec must have a nonzero ID and be disabled.", nameof(plan));
        }
        // Derive lifecycle policy from the actual protocol definition, not the submitted Settings.
        var startTrigger = GetStartTrigger(plan.RoSpec);

        ILlrpParameter roSpec = Snapshot(plan.RoSpec);
        var definitions = new Dictionary<uint, ILlrpParameter>();
        foreach (var access in accessSpecs)
        {
            uint id = adapter.GetAccessSpecId(access);
            (uint target, long state) = AccessMetadata(access);
            if (id == 0 || target != roId || state != 0 || !definitions.TryAdd(id, Snapshot(access)))
            {
                throw new ArgumentException("Each AccessSpec must be disabled, have a unique nonzero ID, and target the plan ROSpec.", nameof(plan));
            }
        }
        return new InventoryPlanGraph(roSpec, roId,
            new System.Collections.ObjectModel.ReadOnlyDictionary<uint, ILlrpParameter>(definitions), startTrigger);
    }

    internal static InventoryStartTriggerType GetStartTrigger(ILlrpParameter parameter)
    {
        long trigger = parameter switch
        {
            P101.ROSpec ro => (long)ro.ROBoundarySpec.ROSpecStartTrigger.ROSpecStartTriggerType,
            P11.ROSpec ro => (long)ro.ROBoundarySpec.ROSpecStartTrigger.ROSpecStartTriggerType,
            P20.ROSpec ro => (long)ro.ROBoundarySpec.ROSpecStartTrigger.ROSpecStartTriggerType,
            _ => throw new ArgumentException("Expected a version-specific ROSpec.", nameof(parameter))
        };
        return trigger switch
        {
            0 => InventoryStartTriggerType.None,
            1 => InventoryStartTriggerType.Immediate,
            2 => InventoryStartTriggerType.Periodic,
            3 => InventoryStartTriggerType.Gpi,
            _ => throw new NotSupportedException("Unsupported ROSpec start trigger."),
        };
    }

    internal IReadOnlyList<uint> AccessSpecIds => Array.AsReadOnly(AccessSpecs.Keys.ToArray());

    internal bool MatchesDefinition(ILlrpParameter ro, IReadOnlyList<ILlrpParameter> accesses,
        ILlrpProtocolAdapter adapter, LlrpCodecRegistry registry)
    {
        return MatchesRoDefinition(ro, adapter.Version, registry) &&
            AccessSpecs.All(pair =>
            {
                var actual = accesses.SingleOrDefault(item => adapter.GetAccessSpecId(item) == pair.Key);
                return actual is not null && Equal(pair.Value, actual, adapter.Version, registry);
            });
    }

    internal bool MatchesRoDefinition(ILlrpParameter ro, LlrpProtocolVersion version, LlrpCodecRegistry registry) =>
        Equal(RoSpec, ro, version, registry);

    internal bool MatchesAccessDefinition(ILlrpParameter access, LlrpProtocolVersion version, LlrpCodecRegistry registry) =>
        AccessSpecs.Values.Any(expected => Equal(expected, access, version, registry));

    internal static bool MatchesAccessDefinitions(ILlrpParameter expected, ILlrpParameter observed,
        LlrpProtocolVersion version, LlrpCodecRegistry registry) => Equal(expected, observed, version, registry);

    internal static byte[] EncodeDefinition(ILlrpParameter parameter,
        LlrpProtocolVersion version, LlrpCodecRegistry registry) =>
        registry.EncodeParameter(version, Normalize(parameter));

    private static ILlrpParameter Normalize(ILlrpParameter parameter) => parameter switch
        {
            P101.ROSpec value => value with { CurrentState = default },
            P11.ROSpec value => value with { CurrentState = default },
            P20.ROSpec value => value with { CurrentState = default },
            P101.AccessSpec value => value with { CurrentState = default },
            P11.AccessSpec value => value with { CurrentState = default },
            P20.AccessSpec value => value with { CurrentState = default },
            _ => throw new ArgumentException("Unexpected inventory parameter.", nameof(parameter))
        };

    private static bool Equal(ILlrpParameter left, ILlrpParameter right, LlrpProtocolVersion version,
        LlrpCodecRegistry registry) =>
        registry.EncodeParameter(version, Normalize(left)).AsSpan()
            .SequenceEqual(registry.EncodeParameter(version, Normalize(right)));

    internal static bool IsContinuousAccess(ILlrpParameter parameter) => parameter switch
    {
        P101.AccessSpec access => (long)access.AccessSpecStopTrigger.AccessSpecStopTrigger_2 == 0,
        P11.AccessSpec access => (long)access.AccessSpecStopTrigger.AccessSpecStopTrigger_2 == 0,
        P20.AccessSpec access => (long)access.AccessSpecStopTrigger.AccessSpecStopTrigger_2 == 0,
        _ => false,
    };

    internal static (uint Target, long State) AccessMetadata(ILlrpParameter parameter) => parameter switch
    {
        P101.AccessSpec access => (access.ROSpecID, (long)access.CurrentState),
        P11.AccessSpec access => (access.ROSpecID, (long)access.CurrentState),
        P20.AccessSpec access => (access.ROSpecID, (long)access.CurrentState),
        _ => throw new ArgumentException("Expected a version-specific AccessSpec.", nameof(parameter))
    };
}
