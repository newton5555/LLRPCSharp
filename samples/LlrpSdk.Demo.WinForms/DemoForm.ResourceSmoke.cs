namespace LlrpSdk.Demo.WinForms;

internal sealed partial class DemoForm
{
    // Explicit acceptance harness. The probe never addresses a physical reader.
    internal async Task<string> VerifyResourceModesAsync(string endpoint, int tcpPort)
    {
        if (!string.Equals(endpoint, "127.0.0.1", StringComparison.Ordinal))
        {
            throw new ArgumentException("The resource-mode probe requires a disposable loopback reader.", nameof(endpoint));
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
            duration.Value = 1;
            const uint id = LlrpReader.ManagedInventoryRoSpecId;
            const uint secondId = id + 100;
            var settings = InventorySettings.Create(b => b.Antennas(1).StartExplicitly().ReportEveryTag());
            await current.RoSpecs.AddDefaultAsync(id, settings, token);
            var initial = await ObserveCurrentAsync(current, token);
            var initialRo = ReadRo(initial.RoSpecs.Single());
            byte[] expected = EncodeRo(current, initialRo);

            async Task AssertStateAsync(RoState expectedState, int expectedCount = 1)
            {
                var actual = await ObserveCurrentAsync(current, token);
                if (actual.RoSpecs.Count != expectedCount || MatchRo(current, actual, id, expected).State != expectedState || uncertain)
                {
                    throw new InvalidOperationException($"Expected {expectedState} with {expectedCount} retained ROSpecs.");
                }
            }

            bool ExpectMode(ScanMode actual, uint target, ScanMode expectedMode)
            {
                if (actual != expectedMode || target != id)
                {
                    throw new InvalidOperationException($"Unexpected scan route: {actual}, ROSpec {target}.");
                }
                return true;
            }

            bool cancelled = false;
            await ScanAsync((mode, target) =>
            {
                cancelled = ExpectMode(mode, target, ScanMode.ReuseDisabled);
                return false;
            });
            if (!cancelled)
            {
                throw new InvalidOperationException("The consent prompt did not run.");
            }
            await AssertStateAsync(RoState.Disabled);

            for (int i = 0; i < 2; i++)
            {
                await ScanAsync((mode, target) => ExpectMode(mode, target, ScanMode.ReuseDisabled));
                if (delivered == 0) { throw new InvalidOperationException("No reports during existing-task scan."); }
                await AssertStateAsync(RoState.Disabled);
            }

            await current.RoSpecs.EnableAsync(id, token);
            await current.RoSpecs.StartAsync(id, token);
            await ScanAsync((mode, target) => ExpectMode(mode, target, ScanMode.ObserveRunning));
            if (delivered == 0) { throw new InvalidOperationException("No reports during observation."); }
            await AssertStateAsync(RoState.Active); // Detaching did not stop the device.
            await current.RoSpecs.StopAsync(id, token);
            await current.RoSpecs.DisableAsync(id, token);

            var plan = await current.CompileInventoryPlanAsync(InventorySettings.Create(b => b.Antennas(1).StartExplicitly().ReportEveryTag().WithTid()), token);
            var access = plan.AccessSpecs.Single();
            await current.AccessSpecs.AddAsync(access, token);
            await current.RoSpecs.EnableAsync(id, token);
            await current.AccessSpecs.EnableAsync(LlrpReader.ManagedInventoryAttachedDataAccessSpecId, token);
            await current.RoSpecs.DisableAsync(id, token);
            try
            {
                await ScanAsync((_, _) => throw new InvalidOperationException("Unexpected consent for an enabled AccessSpec."));
                throw new InvalidOperationException("Expected AccessSpec rejection.");
            }
            catch (InvalidOperationException error) when (error.Message.Contains("通配 AccessSpec", StringComparison.Ordinal)) { }
            await AssertStateAsync(RoState.Disabled);
            await current.AccessSpecs.DisableAsync(LlrpReader.ManagedInventoryAttachedDataAccessSpecId, token);

            await current.RoSpecs.AddDefaultAsync(secondId, settings, token);
            try
            {
                await ScanAsync((_, _) => throw new InvalidOperationException("Unexpected consent for multiple ROSpecs."));
                throw new InvalidOperationException("Expected multi-resource rejection.");
            }
            catch (InvalidOperationException error) when (error.Message.Contains("不自动选择或删除", StringComparison.Ordinal)) { }
            await AssertStateAsync(RoState.Disabled, 2);
            await DisconnectAsync();
            return "RESOURCE_MODES_OK: cancel, two reuse cycles restored Disabled, observe left Active, enabled AccessSpec rejected, multiple ROSpecs retained.";
        }
        finally
        {
            busy = false;
            UpdateControls();
        }
    }
}
