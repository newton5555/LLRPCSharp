namespace LlrpSdk;

/// <summary>Identifies the execution authority of an inventory report session.</summary>
public enum InventorySessionMode
{
    /// <summary>SDK manages the deployed Settings or caller-authored Plan.</summary>
    Managed,
    /// <summary>SDK controls an existing ROSpec's execution, not its definition.</summary>
    AttachedControl,
    /// <summary>SDK observes one existing execution; stopping the session only detaches locally.</summary>
    ObservationOnly,
}
