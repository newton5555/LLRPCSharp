using LlrpNet.Core.Transactions;
using LlrpNet.Protocol.Parameters;
using LlrpSdk.Extensions;

namespace LlrpSdk;

/// <summary>Owns configuration translation, extension contributions and targeted configuration writes.</summary>
/// <remarks>Internal core calls are serialized by the reader operation gate.</remarks>
internal sealed class ConfigurationService(
    LlrpReader reader, ConnectionCoordinator connection,
    Func<ILlrpProtocolAdapter> adapterFactory, LlrpMessageIdGenerator messageIds)
{
    internal Task SetGpoCoreAsync(ushort portNumber, bool state, CancellationToken cancellationToken) =>
        adapterFactory().SetGpoAsync(reader, messageIds.Next(), portNumber, state, cancellationToken);

    // Caller owns OperationGate; reconnect may query before publishing Ready.
    internal async Task<ReaderConfigurationSnapshot> QueryCoreAsync(CancellationToken cancellationToken)
    {
        ILlrpProtocolAdapter adapter = adapterFactory();
        uint messageId = messageIds.Next();
        IReadOnlyList<ILlrpParameter> customItems = BuildSettingsQueryParameters();
        TranslatedReaderConfiguration translated = await adapter
            .QueryConfigurationAsync(reader, messageId, customItems, cancellationToken)
            .ConfigureAwait(false);
        return ApplySettingsContributors(translated);
    }

    internal async Task ApplyCoreAsync(ReaderConfiguration configuration, CancellationToken cancellationToken)
    {
        ILlrpProtocolAdapter adapter = adapterFactory();
        uint messageId = messageIds.Next();
        IReadOnlyList<ILlrpParameter> customItems = BuildApplyParameters(configuration);
        await adapter
            .ApplyConfigurationAsync(reader, messageId, configuration, customItems, cancellationToken)
            .ConfigureAwait(false);
    }

    private ReaderConfigurationSnapshot ApplySettingsContributors(TranslatedReaderConfiguration translated)
    {
        using var callbackScope = connection.EnterExtensionCallback();
        var values = new ReaderConfigurationReadbackBuilder();
        var context = new ReaderSettingsContributionContext(translated.Configuration, translated.CustomItems);
        foreach (IReaderSettingsContributor contributor in GetSettingsContributors())
        {
            contributor.ContributeQuery(context, values);
        }

        return new ReaderConfigurationSnapshot(
            translated.Configuration with { Extensions = values.BuildConfiguration() },
            translated.Status with { Extensions = values.BuildStatus() });
    }

    internal IReadOnlyList<ILlrpParameter> BuildApplyParameters(ReaderConfiguration configuration)
    {
        using var callbackScope = connection.EnterExtensionCallback();
        SettingsExtensionActivation.EnsureActive(ReaderSettingsExtensionScope.Configuration,
            configuration.Extensions, reader.Options.ReaderExtensions, reader.Extensions);
        var customItems = new List<ILlrpParameter>();
        foreach (IReaderSettingsContributor contributor in GetSettingsContributors())
        {
            customItems.AddRange(contributor.BuildApplyParameters(configuration));
        }

        return customItems.Count == 0 ? [] : customItems.AsReadOnly();
    }

    private IReadOnlyList<ILlrpParameter> BuildSettingsQueryParameters()
    {
        using var callbackScope = connection.EnterExtensionCallback();
        var customItems = new List<ILlrpParameter>();
        foreach (IReaderSettingsContributor contributor in GetSettingsContributors())
        {
            customItems.AddRange(contributor.BuildQueryParameters());
        }

        return customItems.Count == 0 ? [] : customItems.AsReadOnly();
    }

    private IReadOnlyList<IReaderSettingsContributor> GetSettingsContributors()
    {
        using var callbackScope = connection.EnterExtensionCallback();
        IReaderSettingsContributor[] contributors = reader.Extensions.OfType<IReaderSettingsContributor>().ToArray();
        var contributorIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (IReaderSettingsContributor contributor in contributors)
        {
            if (string.IsNullOrWhiteSpace(contributor.Id))
            {
                throw new InvalidOperationException("A reader settings contributor must declare a non-empty Id.");
            }

            if (!contributorIds.Add(contributor.Id))
            {
                throw new InvalidOperationException($"More than one reader settings contributor uses Id '{contributor.Id}'.");
            }
        }

        return contributors;
    }
}
