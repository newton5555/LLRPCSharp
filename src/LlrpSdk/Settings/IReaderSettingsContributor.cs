using LlrpNet.Protocol.Parameters;

namespace LlrpSdk.Extensions;

/// <summary>Projects vendor-specific configuration and status and compiles configuration for an active reader extension.</summary>
public interface IReaderSettingsContributor
{
    /// <summary>Gets the stable contributor identifier.</summary>
    public string Id { get; }

    /// <summary>Builds custom parameters requesting vendor settings in a reader-configuration query.</summary>
    public IReadOnlyList<ILlrpParameter> BuildQueryParameters();

    /// <summary>Projects decoded custom parameters into separate configuration and status collections.</summary>
    public void ContributeQuery(ReaderSettingsContributionContext context, ReaderConfigurationReadbackBuilder extensions);

    /// <summary>Builds custom parameters for one reader-configuration apply operation.</summary>
    public IReadOnlyList<ILlrpParameter> BuildApplyParameters(ReaderConfiguration configuration);
}

/// <summary>Supplies normalized configuration and decoded custom parameters to one settings contributor.</summary>
public sealed record ReaderSettingsContributionContext(
    ReaderConfiguration Configuration,
    IReadOnlyList<ILlrpParameter> CustomItems);

/// <summary>Collects typed vendor configuration and read-only observations in separate namespaces.</summary>
public sealed class ReaderConfigurationReadbackBuilder
{
    private readonly Dictionary<string, object?> configuration = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object?> status = new(StringComparer.Ordinal);

    /// <summary>Adds one writable configuration value.</summary>
    public void AddConfiguration(string key, object? value) => Add(configuration, key, value);

    /// <summary>Adds one informational observation; never enters writable configuration or settings export.</summary>
    public void AddStatus(string key, object? value) => Add(status, key, value);

    private static void Add(Dictionary<string, object?> values, string key, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!values.TryAdd(key, value))
        {
            throw new InvalidOperationException($"A reader readback extension value is already registered for key '{key}'.");
        }
    }

    internal IReadOnlyDictionary<string, object?> BuildConfiguration() => Freeze(configuration);
    internal IReadOnlyDictionary<string, object?> BuildStatus() => Freeze(status);

    private static IReadOnlyDictionary<string, object?> Freeze(Dictionary<string, object?> values) =>
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>(values, StringComparer.Ordinal));
}
