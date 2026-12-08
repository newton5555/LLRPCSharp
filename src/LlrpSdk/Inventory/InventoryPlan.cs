using LlrpNet.Core.Protocol;
using LlrpNet.Protocol.Parameters;

namespace LlrpSdk;

/// <summary>
/// A version-specific inventory resource graph, independent of the reader's runtime state.
/// </summary>
/// <remarks>
/// Protocol records can be replaced using with-expressions; nested collections are not deep-frozen.
/// Compiling or editing a plan does not deploy it. A plan is not a reader state snapshot.
/// </remarks>
public sealed record InventoryPlan(
    LlrpProtocolVersion ProtocolVersion,
    ILlrpParameter RoSpec,
    IReadOnlyList<ILlrpParameter> AccessSpecs);
