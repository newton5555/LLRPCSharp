namespace LlrpSdk;

/// <summary>Configuration readback and observed peripheral properties from one GET_READER_CONFIG response.</summary>
/// <remarks>Apply only Configuration. Status is informational and is not maintained as a live cache.</remarks>
public sealed record ReaderConfigurationSnapshot(ReaderConfiguration Configuration, ReaderPeripheralStatus Status);

/// <summary>Peripheral properties and vendor facts reported by the reader, outside the high-level writable configuration contract.</summary>
/// <remarks>Empty collections mean no corresponding parameters were returned, not proof that hardware is absent.</remarks>
public sealed record ReaderPeripheralStatus(
    IReadOnlyList<AntennaStatus> Antennas,
    IReadOnlyList<GpiStatus> Gpis,
    DateTimeOffset CapturedAtUtc)
{
    /// <summary>Vendor-specific read-only observations from the same response.</summary>
    public IReadOnlyDictionary<string, object?> Extensions { get; init; } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>());
}

/// <summary>Observed AntennaProperties parameter, separate from RF antenna configuration.</summary>
/// <param name="AntennaId">Reported antenna identifier.</param>
/// <param name="IsConnected">Reported antenna connection state.</param>
/// <param name="Gain">Reported gain value in the original LLRP wire representation.</param>
public sealed record AntennaStatus(ushort AntennaId, bool IsConnected, short Gain);

/// <summary>
/// Describes the current status of one GPI port.
/// </summary>
public sealed record GpiStatus
{
    /// <summary>
    /// Gets the GPI port number.
    /// </summary>
    public ushort GpiPortNumber { get; init; }

    /// <summary>
    /// Gets whether the GPI port is configured.
    /// </summary>
    public bool Configured { get; init; }

    /// <summary>
    /// Gets the current state of the GPI port.
    /// </summary>
    public GpiState State { get; init; }
}

/// <summary>
/// Specifies the state of a GPI port.
/// </summary>
public enum GpiState
{
    /// <summary>Port is in Low state.</summary>
    Low = 0,

    /// <summary>Port is in High state.</summary>
    High = 1,

    /// <summary>Port state is unknown.</summary>
    Unknown = 2
}
