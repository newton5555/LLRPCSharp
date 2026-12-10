using LlrpSdk.Extensions;

namespace LlrpSdk;

// Settings serialization contributors identify the keys they own independently of the value.
// Keep custom, unrecognized in-memory extension keys compatible with existing contributors.
internal static class SettingsExtensionActivation
{
    internal static void EnsureActive(ReaderSettingsExtensionScope scope,
        IReadOnlyDictionary<string, object?> values,
        IEnumerable<IReaderExtension> registered,
        IEnumerable<IReaderExtension> active)
    {
        if (values.Count == 0) { return; }
        var known = registered.OfType<IReaderSettingsSerializationContributor>().ToArray();
        var enabled = active.OfType<IReaderSettingsSerializationContributor>().ToArray();
        foreach (string key in values.Keys)
        {
            if (known.Any(owner => owner.CanHandle(scope, key, null)) &&
                !enabled.Any(owner => owner.CanHandle(scope, key, null)))
            {
                throw new NotSupportedException($"Settings extension '{key}' is registered but not active for this reader and negotiated protocol.");
            }
        }
    }
}
