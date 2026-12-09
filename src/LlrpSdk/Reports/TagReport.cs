namespace LlrpSdk;

/// <summary>
/// Represents one tag observation projected from a version-specific LLRP access report.
/// </summary>
/// <remarks>
/// The value is intentionally independent from generated protocol parameter types. Vendor-specific report data is
/// added by the extension pipeline.
/// <para>
/// <see cref="PeakRssi"/> is the standard LLRP 1.0.1/1.1 <c>PeakRSSI</c> parameter: a signed byte in dBm (e.g. -67).
/// The Impinj extension projects a higher-resolution value under the <c>impinj.peakRssi</c> extension key as a
/// signed 16-bit value in 0.01 dBm units (e.g. -6700); it is not this property.
/// </para>
/// </remarks>
public sealed record TagReport(
    ReadOnlyMemory<byte> ElectronicProductCode,
    uint? RoSpecId,
    ushort? SpecIndex,
    ushort? InventoryParameterSpecId,
    ushort? AntennaId,
    sbyte? PeakRssi,
    ushort? ChannelIndex,
    TagTimestamp? FirstSeen,
    TagTimestamp? LastSeen,
    ushort? SeenCount,
    uint? AccessSpecId,
    IReadOnlyList<TagAccessOperationResult>? AccessOperationResults = null,
    IReadOnlyDictionary<string, object?>? Extensions = null,
    int? EpcBitLength = null,
    ushort? PcBits = null)
{
    private static readonly IReadOnlyDictionary<string, object?> EmptyExtensions =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>());
    private IReadOnlyList<TagAccessOperationResult> accessOperationResults = AccessOperationResults ?? [];
    private IReadOnlyDictionary<string, object?> extensions = Extensions ?? EmptyExtensions;

    /// <summary>Standard operation results; empty when absent.</summary>
    public IReadOnlyList<TagAccessOperationResult> AccessOperationResults
    {
        get => accessOperationResults;
        init => accessOperationResults = value ?? [];
    }

    /// <summary>Vendor-specific observations; empty when absent.</summary>
    public IReadOnlyDictionary<string, object?> Extensions
    {
        get => extensions;
        init => extensions = value ?? EmptyExtensions;
    }

    /// <summary>Successfully read TID words starting at word zero, when the access definition is known.
    /// Empty when unavailable or ambiguous. May be a prefix, not the complete TID.</summary>
    public IReadOnlyList<ushort> Tid { get; internal init; } = [];

    /// <summary>TID words in memory order, four uppercase hex digits per word; empty when unavailable.</summary>
    public string TidHex => string.Concat(Tid.Select(static word => word.ToString("X4", System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>
    /// Gets the EPC as an uppercase hexadecimal string, or <see cref="string.Empty"/> when no EPC is present.
    /// </summary>
    /// <remarks>
    /// The string is derived directly from <see cref="ElectronicProductCode"/>; when the EPC bit length is not a
    /// multiple of eight, the final byte may contain padding bits and <see cref="EpcBitLength"/> carries the exact
    /// number of significant bits.
    /// </remarks>
    public string EpcHex => ElectronicProductCode.IsEmpty ? string.Empty : Convert.ToHexString(ElectronicProductCode.Span);
}
