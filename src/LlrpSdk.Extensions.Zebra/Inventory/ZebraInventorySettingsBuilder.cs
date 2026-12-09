namespace LlrpSdk.Extensions.Zebra;

/// <summary>Configures typed Zebra inventory report options.</summary>
public sealed class ZebraInventorySettingsBuilder
{
    private ZebraInventoryReportOptions report;

    internal ZebraInventorySettingsBuilder(ZebraInventoryReportOptions? report)
    {
        this.report = report ?? new ZebraInventoryReportOptions();
    }

    public ZebraInventorySettingsBuilder IncludeZoneId(bool enabled = true)
    {
        report = report with { IncludeZoneId = enabled };
        return this;
    }

    public ZebraInventorySettingsBuilder IncludeZoneName(bool enabled = true)
    {
        report = report with { IncludeZoneName = enabled };
        return this;
    }

    public ZebraInventorySettingsBuilder IncludeAntennaPhysicalPortConfig(bool enabled = true)
    {
        report = report with { IncludeAntennaPhysicalPortConfig = enabled };
        return this;
    }

    public ZebraInventorySettingsBuilder IncludePhase(bool enabled = true)
    {
        report = report with { IncludePhase = enabled };
        return this;
    }

    public ZebraInventorySettingsBuilder IncludeGps(bool enabled = true)
    {
        report = report with { IncludeGps = enabled };
        return this;
    }

    public ZebraInventorySettingsBuilder IncludeMltReport(bool enabled = true)
    {
        report = report with { IncludeMltReport = enabled };
        return this;
    }

    internal ZebraInventoryReportOptions Report => report;
}

/// <summary>Provides the typed Zebra inventory entry point without exposing extension dictionary keys.</summary>
public static class ZebraInventorySettingsBuilderExtensions
{
    /// <summary>Edits Zebra report options, preserving unspecified fields. An all-false selector is explicit.</summary>
    public static InventorySettingsBuilder Zebra(
        this InventorySettingsBuilder builder,
        Action<ZebraInventorySettingsBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        builder.TryGetExtension(ZebraInventoryReportOptions.ExtensionKey, out ZebraInventoryReportOptions? report);
        var zebra = new ZebraInventorySettingsBuilder(report);
        configure(zebra);
        return builder.SetExtension(ZebraInventoryReportOptions.ExtensionKey, zebra.Report);
    }
}
