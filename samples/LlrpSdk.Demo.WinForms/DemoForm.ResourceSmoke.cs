namespace LlrpSdk.Demo.WinForms;

internal sealed partial class DemoForm
{
    // Test fixture only: never run destructive replacement probes against a physical reader.
    internal async Task<string> VerifyResourceModesAsync(string endpoint, int tcpPort)
    {
        if (endpoint != "127.0.0.1")
        {
            throw new ArgumentException("The resource probe requires a disposable loopback reader.", nameof(endpoint));
        }
        busy = true;
        try
        {
            host.Text = endpoint;
            port.Value = tcpPort;
            await ConnectAsync();
            var current = Connected();
            using var timeout = Deadline(45);
            var token = timeout.Token;
            await RequireEmptyAsync(current, token);
            const uint id = LlrpReader.ManagedInventoryRoSpecId;
            var oldSettings = InventorySettings.Create(b => b.Antennas(1).Session(2).Population(55).StartExplicitly().StopAfter(7000).ReportEveryTag());
            await current.RoSpecs.AddDefaultAsync(id, oldSettings, token);
            var original = await ObserveCurrentAsync(current, token);
            var old = ReadRo(original.RoSpecs.Single());
            var definition = EncodeRo(current, old);
            LoadReaderInventoryDefaults(original);
            if (sessionNumber.Value != 2 || population.Value != 55 || duration.Value != 7)
            {
                throw new InvalidOperationException("The supported old settings were not loaded into the UI.");
            }

            var exported = System.Text.Json.JsonSerializer.Serialize(ReadInventoryProfile(), Json);
            sessionNumber.Value = 0;
            ApplyInventoryProfile(System.Text.Json.JsonSerializer.Deserialize<InventoryUiProfile>(exported, Json)!);
            if (sessionNumber.Value != 2 || population.Value != 55)
            {
                throw new InvalidOperationException("The inventory UI profile did not round-trip.");
            }
            sessionNumber.Value = 1;
            population.Value = 77;
            duration.Value = 1;

            bool asked = false;
            await ScanAsync(candidate =>
            {
                if (candidate != id) { throw new InvalidOperationException("The replacement targeted a different ROSpec."); }
                asked = true;
                return false;
            });
            var afterCancel = await ObserveCurrentAsync(current, token);
            if (!asked || MatchRo(current, afterCancel, id, definition).State != RoState.Disabled)
            {
                throw new InvalidOperationException("Cancellation did not preserve the stopped resource.");
            }

            bool provedConfiguration = false;
            await ScanAsync(candidate => candidate == id, async (device, session) =>
            {
                var during = await ObserveCurrentAsync(device, token);
                var newRo = ReadRo(during.RoSpecs.Single());
                var actual = ProjectReaderInventory(during.RoSpecs.Single());
                if (newRo.Id != session.RoSpecId ||
                    EncodeRo(device, newRo).AsSpan().SequenceEqual(definition) ||
                    actual is not { Singulation: [(1, 77)] })
                {
                    throw new InvalidOperationException("Deployed ROSpec did not use the edited UI parameters.");
                }
                provedConfiguration = true;
            });
            if (!provedConfiguration || delivered == 0 || uncertain)
            {
                throw new InvalidOperationException("The new UI-defined scan did not deliver reports or clean up.");
            }
            await RequireEmptyAsync(current, token); // A stopped old task is not recreated.

            await current.RoSpecs.AddDefaultAsync(id, oldSettings, token);
            await current.RoSpecs.EnableAsync(id, token);
            await current.RoSpecs.StartAsync(id, token);
            try
            {
                await ScanAsync(_ => throw new InvalidOperationException("Unexpected prompt for an active ROSpec."));
                throw new InvalidOperationException("Expected active ROSpec rejection.");
            }
            catch (InvalidOperationException error) when (error.Message.Contains("不会替换这些资源", StringComparison.Ordinal)) { }
            if (MatchRo(current, await ObserveCurrentAsync(current, token), id, definition).State != RoState.Active)
            {
                throw new InvalidOperationException("The running task was modified.");
            }
            await current.RoSpecs.StopAsync(id, token);
            await current.RoSpecs.DisableAsync(id, token);

            var accessPlan = await current.CompileInventoryPlanAsync(
                InventorySettings.Create(b => b.Antennas(1).StartExplicitly().ReportEveryTag().WithTid()), token);
            await current.AccessSpecs.AddAsync(accessPlan.AccessSpecs.Single(), token);
            try
            {
                await ScanAsync(_ => throw new InvalidOperationException("Unexpected prompt with AccessSpec present."));
                throw new InvalidOperationException("Expected AccessSpec rejection.");
            }
            catch (InvalidOperationException error) when (error.Message.Contains("不会替换这些资源", StringComparison.Ordinal)) { }
            var withAccess = await ObserveCurrentAsync(current, token);
            if (withAccess.AccessSpecs.Count != 1 || MatchRo(current, withAccess, id, definition).State != RoState.Disabled)
            {
                throw new InvalidOperationException("Unexpected device resources changed.");
            }
            await DisconnectAsync();
            return "RESOURCE_MODES_OK: UI defaults and profile round-trip; cancellation preserves old task; edited UI deployed; no restoration; active ROSpec and AccessSpec retained.";
        }
        finally
        {
            busy = false;
            UpdateControls();
        }
    }
}
