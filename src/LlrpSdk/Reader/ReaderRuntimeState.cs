namespace LlrpSdk;

/// <summary>A coherent publication of local operation state and resource mode, not a device-side observation.</summary>
public sealed record ReaderRuntimeState(ReaderOperationState Operation, ReaderResourceMode ResourceMode);
