namespace LlrpSdk;

/// <summary>Determines whether Stop ends only the run or also removes the deployment.</summary>
public enum InventoryResourceLifetime
{
    RemoveOnStop,
    RetainOnStop
}
