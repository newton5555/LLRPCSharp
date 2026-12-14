using LlrpSdk;

namespace LlrpCli;

/// <summary>
/// Owns one reader generation for a serialized interactive dispatcher.
/// Hosts supply their own observation adapters and pre-disconnect inventory cleanup.
/// Opening never adopts resources or resumes inventory; closing releases the local
/// reader even when the remote cleanup cannot be confirmed.
/// </summary>
internal sealed class ReaderConnectionSession(LlrpReader? existingReader = null)
{
    public LlrpReader? Reader { get; private set; } = existingReader;
    public CliConnectionOptions? LastOptions { get; private set; }

    public bool MatchesConnected(CliConnectionOptions options) =>
        Reader?.IsConnected == true && LastOptions is { } current &&
        string.Equals(current.Host, options.Host, StringComparison.OrdinalIgnoreCase) &&
        current.Port == options.Port && current.ProtocolVersionPolicy == options.ProtocolVersionPolicy &&
        current.VendorMode == options.VendorMode;

    public async Task OpenAsync(CliConnectionOptions options, CancellationToken token,
        Action<LlrpReaderBuilder>? configure = null, Action<LlrpReader>? observe = null)
    {
        if (Reader is not null)
        {
            throw new InvalidOperationException("Release the current reader before opening another.");
        }

        LastOptions = options;
        var builder = options.CreateReaderBuilder().WithConnectTimeout(TimeSpan.FromSeconds(5));
        configure?.Invoke(builder);
        var candidate = builder.Build();
        try
        {
            observe?.Invoke(candidate);
            await candidate.ConnectAsync(token).ConfigureAwait(false);
            Reader = candidate;
        }
        catch
        {
            await candidate.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task CloseAsync(Func<LlrpReader, CancellationToken, Task> beforeClose, CancellationToken token)
    {
        var current = Reader;
        if (current is null) { return; }
        try
        {
            await beforeClose(current, token).ConfigureAwait(false);
            if (current.IsConnected)
            {
                await current.DisconnectAsync(token).ConfigureAwait(false);
            }
        }
        finally
        {
            try { await current.DisposeAsync().ConfigureAwait(false); }
            finally { Reader = null; }
        }
    }
}
