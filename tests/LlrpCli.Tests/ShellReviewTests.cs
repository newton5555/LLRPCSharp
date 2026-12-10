using System.Text.Json;
using LlrpCli.Commands;
using LlrpCli.Terminal;
using LlrpDevice.Server;
using LlrpDevice.Virtual.Hosting;
using LlrpSdk;
using Spectre.Console;
using V101 = LlrpNet.Protocol.Messages.V1_0_1;

namespace LlrpCli.Tests;

public sealed class ShellReviewTests
{
    [Fact]
    public void Tokenize_PreservesQuotedPathsAndEmptyArguments()
    {
        Assert.Equal(new[] { "settings", "save", @"C:\My Files\reader.json" },
            LiveCommandParser.Tokenize("settings save \"C:\\My Files\\reader.json\""));
        Assert.Equal(new[] { "connect", "" }, LiveCommandParser.Tokenize("connect \"\""));
        Assert.Throws<CliUsageException>(() => LiveCommandParser.Tokenize("settings save \"unfinished"));
    }

    [Fact]
    public void Connect_RejectsDuplicateOptions()
    {
        Assert.Throws<CliUsageException>(() => LiveCommandParser.ParseConnect(["connect", "127.0.0.1", "--vendor", "none", "--VENDOR", "auto"]));
    }

    [Fact]
    public void Completion_UsesEmptyTrailingTokenAndDoesNotModifyMidline()
    {
        const string input = "inventory start ";
        var assist = CommandCatalog.Assist(input, input.Length, true);
        Assert.Contains("--monitor", assist.Candidates);
        Assert.Contains("--settings", assist.Candidates);
        Assert.Empty(CommandCatalog.Assist("inventory start", 11, true).Candidates);
        Assert.False(CommandCatalog.TryResolve("inventory", false, out _));
        Assert.True(CommandCatalog.TryResolve("disconnect", false, out _));
    }

    [Theory]
    [InlineData("tag read 1234 --password AABBCCDD")]
    [InlineData("TAG kill 1234 --kill-pwd AABBCCDD")]
    [InlineData("raw send 04010000000A00000001 --yes")]
    [InlineData("tag sequence 1234 --op read:tid:0:2")]
    [InlineData("settings save \"unfinished")]
    public void History_DoesNotRememberSensitiveOrMalformedCommands(string text) =>
        Assert.False(TerminalLineEditor.CanRemember(text));

    [Fact]
    public void History_StillRemembersOrdinaryCommands() =>
        Assert.True(TerminalLineEditor.CanRemember("inventory set --session 2"));

    [Fact]
    public void Decode_ShellAndOneShotUseSameJson()
    {
        const string frame = "04010000000B0000000100";
        using var shellOutput = new StringWriter();
        LiveProtocolDiagnostics.Decode(["decode", frame, "--output", "json"], ConsoleFor(shellOutput));
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, new LlrpCliApplication().Run(["decode", frame, "--output", "json"], output, error));
        using var shell = JsonDocument.Parse(shellOutput.ToString());
        using var oneShot = JsonDocument.Parse(output.ToString());
        Assert.True(JsonElement.DeepEquals(shell.RootElement, oneShot.RootElement));
    }

    [Theory]
    [InlineData("decode", "04010000000B0000000100", "--output", "xml")]
    [InlineData("decode", "04010000000B0000000100", "--output", "json", "--output", "text")]
    [InlineData("decode", "04010000000B0000000100", "--message-type", "1")]
    [InlineData("encode", "GET_READER_CAPABILITIES", "--unknown", "1")]
    [InlineData("encode", "GET_READER_CAPABILITIES", "--llrp")]
    [InlineData("inspect", "04010000000B0000000100", "ignored")]
    public void Offline_RejectsIgnoredArguments(params string[] args)
    {
        using var output = new StringWriter();
        var console = ConsoleFor(output);
        Assert.Throws<CliUsageException>(() =>
        {
            switch (args[0])
            {
                case "decode": LiveProtocolDiagnostics.Decode(args, console); break;
                case "encode": LiveProtocolDiagnostics.Encode(args, console); break;
                default: LiveProtocolDiagnostics.Inspect(args, console); break;
            }
        });
    }

    [Fact]
    public async Task DisconnectOffline_ResetsLocalStateAndAllowsReconnect()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions { Port = 0 },
        });
        await host.StartAsync(timeout.Token);
        using var output = new StringWriter();
        var console = ConsoleFor(output);
        var state = new LiveSessionContext();
        var inventory = new LiveInventoryHandler(console, state, new LiveMonitorHandler(console, state));
        var connection = new LiveConnectionHandler(console, state, inventory);
        var options = LiveCommandParser.ParseConnect(["connect", "127.0.0.1", host.BoundPort.ToString(), "--vendor", "none"]);
        try
        {
            Assert.True(await connection.ConnectAsync(options, timeout.Token));
            var old = state.Reader!;
            state.InventoryDraft = new InventorySettings { Session = 2 };
            await old.DisconnectAsync(timeout.Token);
            await connection.DisconnectAsync(timeout.Token);
            Assert.Null(state.Reader);
            Assert.Null(state.FrameObserver);
            Assert.Null(state.InventoryDraft);
            Assert.Null(state.InventorySession);
            Assert.True(await connection.ReconnectAsync(timeout.Token));
            Assert.NotSame(old, state.Reader);
            Assert.Null(state.InventoryDraft);
        }
        finally { await connection.DisposeAsync(); }
    }

    [Fact]
    public async Task Disconnect_StopFailureStillDisposesLocalSession()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0,
                ErrorResponseForMessageTypes = new Dictionary<ushort, LlrpDeviceServerErrorResponse>
                {
                    [V101.STOP_ROSPEC.MessageType] = new(100, "injected stop failure"),
                },
            },
        });
        await host.StartAsync(timeout.Token);
        using var output = new StringWriter();
        var console = ConsoleFor(output);
        var state = new LiveSessionContext();
        var inventory = new LiveInventoryHandler(console, state, new LiveMonitorHandler(console, state));
        var connection = new LiveConnectionHandler(console, state, inventory);
        var options = LiveCommandParser.ParseConnect(["connect", "127.0.0.1", host.BoundPort.ToString(), "--vendor", "none"]);
        try
        {
            Assert.True(await connection.ConnectAsync(options, timeout.Token));
            await inventory.HandleAsync(["inventory", "start", "--defaults", "--monitor", "none"], timeout.Token);
            Assert.NotNull(state.InventorySession);
            await Assert.ThrowsAnyAsync<Exception>(() => connection.DisconnectAsync(timeout.Token));
            Assert.Null(state.Reader);
            Assert.Null(state.InventorySession);
            Assert.Null(state.FrameObserver);
            Assert.False(state.IsConnected);
        }
        finally { await connection.DisposeAsync(); }
    }

    private static IAnsiConsole ConsoleFor(TextWriter output) => AnsiConsole.Create(new AnsiConsoleSettings
    {
        Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No,
    });
}
