using LlrpNet.Core.Diagnostics;
using LlrpNet.Core.Protocol;
using LlrpNet.Core.Transport;
using LlrpNet.Protocol.Registry;
using LlrpSdk.Extensions;
using Microsoft.Extensions.Logging;

namespace LlrpSdk;

/// <summary>
/// Creates the framed transport owned by an <see cref="LlrpReader"/>.
/// </summary>
/// <param name="options">The immutable reader options being used.</param>
/// <returns>A new, disconnected transport whose ownership transfers to the reader.</returns>
public delegate ILlrpTransport LlrpTransportFactory(LlrpReaderOptions options);

/// <summary>
/// Immutable connection and diagnostics settings for an <see cref="LlrpReader"/>.
/// </summary>
public sealed class LlrpReaderOptions
{
    /// <summary>
    /// The default number of decoded reader-initiated messages retained for application consumers.
    /// </summary>
    public const int DefaultIncomingMessageCapacity = 1024;
    /// <summary>Default capacity of each tag report outlet.</summary>
    public const int DefaultTagReportCapacity = 1024;
    /// <summary>Default capacity of the observational reader event queue.</summary>
    public const int DefaultReaderEventCapacity = 1024;

    internal LlrpReaderOptions(
        string host,
        int port,
        TimeSpan connectTimeout,
        TimeSpan frameAssemblyTimeout,
        TimeSpan requestTimeout,
        TimeSpan? keepaliveTimeout,
        uint maximumFrameLength,
        int incomingMessageCapacity,
        int tagReportCapacity,
        int readerEventCapacity,
        ILoggerFactory loggerFactory,
        ILlrpFrameObserver frameObserver,
        LlrpProtocolVersionPolicy protocolVersionPolicy,
        LlrpAutomaticReconnectOptions? automaticReconnect,
        LlrpTransportFactory? transportFactory,
        IEnumerable<ILlrpProtocolModule> protocolModules,
        IEnumerable<IReaderExtension> readerExtensions,
        IEnumerable<Action<LlrpCodecRegistry>> protocolConfigurations)
    {
        Host = host;
        Port = port;
        ConnectTimeout = connectTimeout;
        FrameAssemblyTimeout = frameAssemblyTimeout;
        RequestTimeout = requestTimeout;
        KeepaliveTimeout = keepaliveTimeout;
        MaximumFrameLength = maximumFrameLength;
        IncomingMessageCapacity = incomingMessageCapacity;
        TagReportCapacity = tagReportCapacity;
        ReaderEventCapacity = readerEventCapacity;
        LoggerFactory = loggerFactory;
        FrameObserver = frameObserver;
        ProtocolVersionPolicy = protocolVersionPolicy;
        AutomaticReconnect = automaticReconnect;
        TransportFactory = transportFactory ?? CreateTcpTransport;
        ProtocolModules = Array.AsReadOnly(protocolModules.ToArray());
        ReaderExtensions = Array.AsReadOnly(readerExtensions.ToArray());
        ProtocolConfigurations = Array.AsReadOnly(protocolConfigurations.ToArray());
    }

    /// <summary>
    /// Gets the reader hostname or IP address.
    /// </summary>
    public string Host { get; }

    /// <summary>
    /// Gets the reader TCP port.
    /// </summary>
    public int Port { get; }

    /// <summary>
    /// Gets the maximum duration of one transport connection attempt.
    /// </summary>
    public TimeSpan ConnectTimeout { get; }

    /// <summary>
    /// Gets the maximum time allowed to assemble a frame after its first octet arrives.
    /// </summary>
    public TimeSpan FrameAssemblyTimeout { get; }

    /// <summary>
    /// Gets the default timeout applied to correlated request/response transactions.
    /// </summary>
    public TimeSpan RequestTimeout { get; }

    /// <summary>
    /// Gets the optional maximum silence between reader-originated KEEPALIVE messages after the reader reaches Ready.
    /// A null value disables liveness monitoring; a timeout raises an event but does not forcibly disconnect.
    /// </summary>
    public TimeSpan? KeepaliveTimeout { get; }

    /// <summary>
    /// Gets the defensive upper bound for one complete LLRP frame.
    /// </summary>
    public uint MaximumFrameLength { get; }

    /// <summary>
    /// Gets the bounded capacity of the decoded reader-initiated message stream.
    /// </summary>
    public int IncomingMessageCapacity { get; }

    /// <summary>Bounded capacity per reader or inventory-session tag report outlet, in individual tag reports.</summary>
    public int TagReportCapacity { get; }

    /// <summary>Bounded capacity of the observational reader event queue, in notifications.</summary>
    public int ReaderEventCapacity { get; }

    /// <summary>
    /// Gets the application logging factory shared by the reader, session, and default transport.
    /// </summary>
    public ILoggerFactory LoggerFactory { get; }

    /// <summary>
    /// Gets the exact-frame observer used by the default TCP transport.
    /// </summary>
    internal ILlrpFrameObserver FrameObserver { get; }

    /// <summary>Gets the policy used to negotiate or force the LLRP protocol version.</summary>
    public LlrpProtocolVersionPolicy ProtocolVersionPolicy { get; }

    /// <summary>Gets the opt-in automatic reconnect policy, or <see langword="null"/> when disabled.</summary>
    public LlrpAutomaticReconnectOptions? AutomaticReconnect { get; }

    /// <summary>
    /// Gets the transport factory. A custom factory is useful for alternate transports and deterministic tests.
    /// </summary>
    internal LlrpTransportFactory TransportFactory { get; }

    /// <summary>Gets protocol modules registered before the reader connects.</summary>
    internal IReadOnlyList<ILlrpProtocolModule> ProtocolModules { get; }

    /// <summary>Gets extensions eligible for identity-based activation after standard initialization.</summary>
    internal IReadOnlyList<IReaderExtension> ReaderExtensions { get; }

    internal IReadOnlyList<Action<LlrpCodecRegistry>> ProtocolConfigurations { get; }

    private static ILlrpTransport CreateTcpTransport(LlrpReaderOptions options)
    {
        return new LlrpTcpTransport(
            new LlrpTcpTransportOptions
            {
                Host = options.Host,
                Port = options.Port,
                ConnectTimeout = options.ConnectTimeout,
                FrameAssemblyTimeout = options.FrameAssemblyTimeout,
                MaximumFrameLength = options.MaximumFrameLength,
            },
            options.LoggerFactory,
            options.FrameObserver);
    }
}
