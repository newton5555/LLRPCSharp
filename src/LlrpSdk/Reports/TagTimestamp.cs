namespace LlrpSdk;

/// <summary>
/// Represents timestamps reported by a reader for one tag observation.
/// </summary>
/// <remarks>
/// Readers may report UTC time, reader uptime, or both. Values remain in protocol microseconds so the SDK does not
/// assume that a device clock is synchronized. Convenience conversions preserve microsecond precision.
/// </remarks>
public sealed record TagTimestamp(
    ulong? UtcMicroseconds,
    ulong? UptimeMicroseconds)
{
    /// <summary>
    /// Gets a value indicating whether neither timestamp source was reported.
    /// </summary>
    public bool IsEmpty => UtcMicroseconds is null && UptimeMicroseconds is null;

    /// <summary>Reported UTC time since the Unix epoch, or null if absent or outside .NET range.</summary>
    public DateTimeOffset? UtcTime => UtcMicroseconds is ulong utc &&
        utc <= (ulong)((DateTimeOffset.MaxValue.Ticks - DateTimeOffset.UnixEpoch.Ticks) / 10)
        ? DateTimeOffset.UnixEpoch.AddTicks((long)utc * 10)
        : null;

    /// <summary>Reported reader uptime, or null if absent or outside .NET range.</summary>
    public TimeSpan? Uptime => UptimeMicroseconds is ulong uptime && uptime <= (ulong)(long.MaxValue / 10)
        ? TimeSpan.FromTicks((long)uptime * 10)
        : null;
}
