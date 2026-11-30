using System.Diagnostics;
using LlrpDevice.Server;
using LlrpDevice.Virtual;
using LlrpDevice.Virtual.Hosting;
using LlrpNet.Core.Protocol;
using LlrpSdk;
using Xunit.Abstractions;

namespace Interop.Tests;

public sealed class InventoryStopStressTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Stress")]
    public async Task High_rate_inventory_stop_preserves_connection()
    {
        if (Environment.GetEnvironmentVariable("LLRP_RUN_STRESS") != "1")
        {
            output.WriteLine("Opt in with LLRP_RUN_STRESS=1.");
            return;
        }
        int rounds = int.TryParse(Environment.GetEnvironmentVariable("LLRP_STRESS_ROUNDS"), out int r) ? r : 20;
        int seconds = int.TryParse(Environment.GetEnvironmentVariable("LLRP_STRESS_SECONDS"), out int s) ? s : 5;
        Assert.InRange(rounds, 1, 1000);
        Assert.InRange(seconds, 1, 60);
        await using var host = new VirtualLlrpDeviceHost(new VirtualLlrpDeviceHostOptions
        {
            Server = new LlrpDeviceServerOptions
            {
                Port = 0,
                ProtocolVersion = LlrpProtocolVersion.Version101,
                Reports = new LlrpDeviceReportOptions { ReportInterval = TimeSpan.FromMilliseconds(1), Repeat = true },
            },
            Device = new VirtualDeviceOptions
            {
                Tags = Enumerable.Range(1, 256).Select(i => new VirtualTagDefinition
                {
                    ElectronicProductCode = Convert.FromHexString($"300833B2DDD90140{i:X8}"),
                }).ToArray(),
                RfSimulation = new VirtualRfSimulationOptions { SingleTagProbability = 0, MaxTagsPerRound = 256 },
            },
        });
        long frames = 0;
        host.MessageObserved += (_, args) =>
        {
            if (!args.Incoming && args.Detail == "RO_ACCESS_REPORT")
            {
                Interlocked.Increment(ref frames);
            }
        };
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(rounds * (seconds + 20) + 30));
        await using LlrpReader reader = LlrpReader.CreateBuilder("127.0.0.1")
            .WithPort(host.BoundPort)
            .WithConnectTimeout(TimeSpan.FromSeconds(5))
            .WithRequestTimeout(TimeSpan.FromSeconds(10))
            .WithProtocolVersionPolicy(LlrpProtocolVersionPolicy.Force101)
            .Build();
        await reader.ConnectAsync(timeout.Token);
        for (int i = 0; i < rounds; i++)
        {
            await using var session = await reader.StartInventoryAsync(
                new InventorySettings { ReportEveryNTags = 1 }, timeout.Token);
            using var drainCancellation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            long tags = 0;
            var drain = Task.Run(async () =>
            {
                try
                {
                    await foreach (var report in session.ReadReportsAsync(drainCancellation.Token))
                    {
                        Interlocked.Increment(ref tags);
                    }
                }
                catch (OperationCanceledException) when (drainCancellation.IsCancellationRequested) { }
            });
            long before = Interlocked.Read(ref frames);
            var elapsed = Stopwatch.StartNew();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), timeout.Token);
                double rate = (Interlocked.Read(ref frames) - before) / elapsed.Elapsed.TotalSeconds;
                var stop = Stopwatch.StartNew();
                await session.StopAsync(timeout.Token);
                stop.Stop();
                var capabilities = await reader.RefreshCapabilitiesAsync(timeout.Token);
                Assert.Equal((ushort)4, capabilities.MaxNumberOfAntennas);
                output.WriteLine($"round={i + 1} attempted_frames_per_sec={rate:F0} consumed_tags={Interlocked.Read(ref tags)} stop_ms={stop.Elapsed.TotalMilliseconds:F2}");
                Assert.True(rate > 0);
            }
            finally
            {
                await drainCancellation.CancelAsync();
                await drain;
            }
        }
    }
}
