using P101 = LlrpNet.Protocol.Parameters.V1_0_1;
using P11 = LlrpNet.Protocol.Parameters.V1_1;
using P20 = LlrpNet.Protocol.Parameters.V2_0;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using LlrpSdk.Extensions.Impinj;
using LlrpSdk.Extensions.Seuic;
using LlrpSdk.Extensions.Zebra;

namespace LlrpSdk.Demo.WinForms;

internal sealed partial class DemoForm : Form
{
    private const int MaxRows = 2000;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private LlrpReader? reader;
    private string? configurationConnection;
    private bool busy, closing, closeRequested, allowClose, scanning, uncertain;
    private CancellationTokenSource? scanCancellation;
    private InventorySession? activeSession;
    private readonly Stopwatch elapsed = new();
    private readonly object tagGate = new();
    private readonly Dictionary<string, TagItem> seen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DataGridViewRow> rows = new(StringComparer.Ordinal);
    private long delivered, omitted, sdkDropped;
    private string lastConnectionState = "";
    private sealed record AntennaChoice(ushort Id, string State)
    {
        public override string ToString() => $"天线 {Id} · {State}";
    }
    private sealed record TagItem(TagReport Report, string Tid, long Reports, ulong SeenCount);
    private readonly HashSet<string> dirty = new(StringComparer.Ordinal);

    internal DemoForm()
    {
        BuildUi();
        connect.Click += async (_, _) => await ExecuteAsync(ConnectAsync);
        disconnect.Click += async (_, _) => await ExecuteAsync(DisconnectAsync);
        start.Click += async (_, _) => await ExecuteAsync(() => ScanAsync());
        stop.Click += (_, _) =>
        {
            scanCancellation?.Cancel();
            state.Text = activeSession?.Mode == InventorySessionMode.ObservationOnly ? "正在退出查看…" : "正在停止并验证设备状态…";
        };
        clear.Click += (_, _) => ClearTable();
        query.Click += async (_, _) => await ExecuteAsync(QueryAsync);
        validate.Click += async (_, _) => await ExecuteAsync(ValidateAsync);
        apply.Click += async (_, _) => await ExecuteAsync(ApplyAsync);
        observe.Click += async (_, _) => await ExecuteAsync(ObserveAsync);
        read.Click += async (_, _) => await ExecuteAsync(ReadAsync);
        writeUser.Click += async (_, _) => await ExecuteAsync(() => WriteAsync(false));
        writeEpc.Click += async (_, _) => await ExecuteAsync(() => WriteAsync(true));
        useSelected.Click += (_, _) => SelectTag();
        overridePower.CheckedChanged += (_, _) => UpdateControls();
        refresh.Tick += (_, _) => { RenderTags(); UpdateControls(); };
        FormClosing += OnClosing;
        FormClosed += (_, _) => refresh.Dispose();
        refresh.Start();
        UpdateControls();
    }

    private async Task ExecuteAsync(Func<Task> operation)
    {
        if (busy || closing)
        {
            return;
        }

        busy = true; UpdateControls();
        try { await operation(); }
        catch (Exception ex)
        {
            Log("错误: " + ex.Message);
            state.Text = ex.Message;
        }
        finally
        {
            busy = false; UpdateControls();
            if (closeRequested && !IsDisposed)
            {
                BeginInvoke(new Action(Close));
            }
        }
    }
    private LlrpReader Connected() => reader is { IsConnected: true } current
        ? current : throw new InvalidOperationException("请先连接 Reader。");
    private static CancellationTokenSource Deadline(int seconds = 15) => new(TimeSpan.FromSeconds(seconds));
    private void Log(string message)
    {
        if (log.TextLength > 80000)
        {
            log.Text = log.Text[^40000..];
        }

        log.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
    }
    private void UpdateControls()
    {
        bool connected = reader?.IsConnected == true;
        bool idle = !busy && !closing && !closeRequested;
        bool safe = connected && idle && !uncertain;
        connect.Enabled = idle && reader is null;
        disconnect.Enabled = idle && reader is not null;
        host.Enabled = port.Enabled = protocol.Enabled = vendor.Enabled = idle && reader is null;
        start.Enabled = safe;
        stop.Enabled = scanning && scanCancellation?.IsCancellationRequested == false;
        stop.Text = activeSession?.Mode == InventorySessionMode.ObservationOnly ? "结束查看" : "停止";
        clear.Enabled = idle;
        query.Enabled = observe.Enabled = connected && idle;
        validate.Enabled = apply.Enabled = safe && configurationConnection == reader?.ConnectionId;
        read.Enabled = writeUser.Enabled = writeEpc.Enabled = safe;
        selector.Enabled = selectorKind.Enabled = bank.Enabled = accessAntenna.Enabled = word.Enabled = count.Enabled = password.Enabled = data.Enabled = safe;
        config.ReadOnly = !safe || configurationConnection != reader?.ConnectionId;
        useSelected.Enabled = idle && tags.SelectedRows.Count > 0;
        antennas.Enabled = sessionNumber.Enabled = population.Enabled = duration.Enabled = tid.Enabled = overridePower.Enabled = safe;
        bool impinj = connected && reader!.Extensions.Get<ImpinjReaderExtension>() is not null;
        bool zebra = connected && reader!.Extensions.Get<ZebraReaderExtension>() is not null;
        serializedTid.Enabled = highRssi.Enabled = safe && impinj;
        phase.Enabled = safe && (impinj || zebra);
        foreach (Button primary in new[] { connect, start, read })
        {
            primary.BackColor = primary.Enabled ? Accent : Canvas;
            primary.ForeColor = primary.Enabled ? Color.White : Muted;
            primary.FlatAppearance.BorderColor = primary.Enabled ? Accent : Line;
        }
        power.Enabled = hop.Enabled = channel.Enabled = safe && overridePower.Checked;
        string current = reader?.ConnectionState.ToString() ?? "Disconnected";
        if (current != lastConnectionState)
        {
            lastConnectionState = current; Log($"连接状态: {current}");
            if (!connected && reader is not null)
            {
                identity.Text = $"连接状态: {current}（请断开后重新连接）";
            }
        }
    }
    private async Task ConnectAsync()
    {
        var builder = LlrpReader.CreateBuilder(host.Text.Trim()).WithPort((int)port.Value)
            .WithProtocolVersionPolicy((LlrpProtocolVersionPolicy)protocol.SelectedIndex)
            .WithConnectTimeout(TimeSpan.FromSeconds(5)).WithRequestTimeout(TimeSpan.FromSeconds(5));
        if (vendor.Text is "Auto" or "Impinj")
        {
            builder.UseImpinj();
        }

        if (vendor.Text is "Auto" or "Zebra")
        {
            builder.UseZebra();
        }

        if (vendor.Text is "Auto" or "Seuic")
        {
            builder.UseSeuic();
        }

        var candidate = builder.Build();
        try
        {
            using var timeout = Deadline();
            await candidate.ConnectAsync(timeout.Token);
            var snapshot = await candidate.QuerySettingsAsync(timeout.Token);
            var facts = candidate.Identity;
            reader = candidate;
            uncertain = false;
            identity.Text = $"{host.Text}:{port.Value}  |  {candidate.NegotiatedVersion}  |  厂商 {facts?.ManufacturerId} / 型号 {facts?.ModelId} / 固件 {facts?.FirmwareVersion}  |  {string.Join(", ", candidate.Extensions.Select(e => e.Id))}";
            antennas.Items.Clear();
            int max = candidate.Capabilities?.MaxNumberOfAntennas ?? 0;
            if (max == 0)
            {
                throw new InvalidOperationException("未报告可用天线数量。");
            }

            var reported = snapshot.Status.Antennas.ToDictionary(a => a.AntennaId, a => a.IsConnected);
            for (int i = 1; i <= max; i++)
            {
                ushort id = (ushort)i;
                string text = reported.TryGetValue(id, out bool active) ? active ? "报告已连接" : "报告未连接" : "状态未知";
                antennas.Items.Add(new AntennaChoice(id, text), i == 1);
            }
            accessAntenna.Maximum = max; accessAntenna.Value = 1;
            var rf = snapshot.Settings.Configuration.Antennas.FirstOrDefault(a => a.AntennaId == 1);
            power.Value = rf?.TransmitPowerIndex ?? 1;
            hop.Value = rf?.HopTableId ?? 1;
            channel.Value = rf?.ChannelIndex ?? 1;
            overridePower.Checked = false;
            tid.Checked = phase.Checked = serializedTid.Checked = highRssi.Checked = false;
            ClearTable();
            ShowSnapshot(snapshot);
            state.Text = "连接成功。默认选择天线 1；请确认实际连接及测试标签。";
            Log(state.Text);
        }
        catch
        {
            reader = null;
            await candidate.DisposeAsync();
            identity.Text = "连接失败";
            throw;
        }
    }
    private async Task DisconnectAsync()
    {
        var current = reader;
        if (current is null)
        {
            return;
        }

        try
        {
            using var timeout = Deadline();
            if (current.IsConnected)
            {
                await current.DisconnectAsync(timeout.Token);
            }
        }
        finally
        {
            reader = null; configurationConnection = null;
            await current.DisposeAsync();
            antennas.Items.Clear(); config.Clear(); peripherals.Clear();
            identity.Text = "未连接";
            state.Text = uncertain ? "已断开；之前资源清理未确认，请检查设备。" : "已断开";
            Log(state.Text);
        }
    }
    private async Task RequireEmptyAsync(LlrpReader current, CancellationToken token)
    {
        var resources = await current.ObserveResourcesAsync(token);
        if (resources.RoSpecs.Count != 0 || resources.AccessSpecs.Count != 0)
        {
            throw new InvalidOperationException($"设备存在资源 (ROSpec={resources.RoSpecs.Count}, AccessSpec={resources.AccessSpecs.Count})。Demo 不接管或删除其他资源。");
        }
    }
    private InventorySettings BuildInventorySettings(LlrpReader current, uint milliseconds)
    {
        var selected = antennas.CheckedItems.Cast<AntennaChoice>().Select(a => a.Id).ToArray();
        if (selected.Length == 0)
        {
            throw new InvalidOperationException("请选择实际连接的天线。");
        }

        return InventorySettings.Create(b =>
        {
            b.Antennas(selected).Session((byte)sessionNumber.Value).Population((ushort)population.Value)
                .StartExplicitly().StopAfter(milliseconds).ReportEveryTag();
            if (tid.Checked)
            {
                b.WithTid();
            }

            if (overridePower.Checked)
            {
                foreach (ushort id in selected)
                {
                    b.TransmitPower(id, (ushort)power.Value, (ushort)hop.Value, (ushort)channel.Value);
                }
            }

            if (current.Extensions.Get<ImpinjReaderExtension>() is not null)
            {
                b.Impinj(i => i.IncludeSerializedTid(serializedTid.Checked).IncludeRfPhaseAngle(phase.Checked).IncludePeakRssi(highRssi.Checked));
            }

            if (current.Extensions.Get<ZebraReaderExtension>() is not null)
            {
                b.Zebra(z => z.IncludePhase(phase.Checked));
            }
        });
    }

    private async Task ScanAsync(Func<ScanMode, uint, bool>? confirm = null)
    {
        var current = Connected();
        uint milliseconds = checked((uint)duration.Value * 1000);
        ScanMode mode = ScanMode.Managed;
        ExistingRo? existing = null;
        byte[]? definition = null;
        InventorySettings? settings = null;
        using (var inspect = Deadline())
        {
            var snapshot = await ObserveCurrentAsync(current, inspect.Token);
            if (snapshot.RoSpecs.Count == 0 && snapshot.AccessSpecs.Count == 0)
            {
                settings = BuildInventorySettings(current, milliseconds);
                (await current.ValidateInventoryAsync(settings, inspect.Token)).ThrowIfInvalid();
            }
            else
            {
                var options = snapshot.RoSpecs.Select(ReadRo).ToArray();
                if (options.Length != 1)
                {
                    string summary = string.Join("、", options.Take(12).Select(ro => $"{ro.Id} ({ro.State})"));
                    throw new InvalidOperationException($"设备有 ROSpec {options.Length} / AccessSpec {snapshot.AccessSpecs.Count}，不自动选择或删除。{summary}");
                }
                existing = options[0];
                mode = existing.State switch
                {
                    RoState.Active => ScanMode.ObserveRunning,
                    RoState.Disabled when existing.Manual && !HasEnabledAccess(snapshot, existing.Id) => ScanMode.ReuseDisabled,
                    _ => throw new InvalidOperationException($"ROSpec {existing.Id} ({existing.State}) 不适合复用。仅允许手动触发的停用任务，且不得有启用的关联或通配 AccessSpec。"),
                };
                definition = EncodeRo(current, existing);
            }
        }
        if (existing is not null && !(confirm ?? ConfirmExistingScan)(mode, existing.Id))
        {
            return;
        }
        using var setup = Deadline();
        if (existing is not null)
        {
            var fresh = await ObserveCurrentAsync(current, setup.Token);
            var checkedRo = MatchRo(current, fresh, existing.Id, definition!);
            if (fresh.RoSpecs.Count != 1 || checkedRo.State != existing.State ||
                mode == ScanMode.ReuseDisabled && HasEnabledAccess(fresh, existing.Id))
            {
                throw new InvalidOperationException("确认期间设备资源已变化，未启动或接管。");
            }
        }
        else
        {
            await RequireEmptyAsync(current, setup.Token);
        }
        if (closeRequested)
        {
            return;
        }
        ClearTable();
        using var cancel = new CancellationTokenSource();
        scanCancellation = cancel;
        scanning = true; UpdateControls();
        InventorySession? inventory = null;
        bool attemptedStart = false;
        try
        {
            attemptedStart = mode != ScanMode.ObserveRunning;
            inventory = mode switch
            {
                ScanMode.Managed => await current.StartInventoryAsync(settings!, setup.Token),
                ScanMode.ReuseDisabled => await current.StartExistingRoSpecAsync(existing!.Id, setup.Token),
                _ => await current.AttachInventoryAsync(existing!.Id, setup.Token),
            };
            activeSession = inventory;
            elapsed.Restart();
            cancel.CancelAfter(TimeSpan.FromMilliseconds(milliseconds + 1000));
            state.Text = mode == ScanMode.ObserveRunning ? $"正在查看设备盘点 · ROSpec {inventory.RoSpecId}"
                : $"盘点中 · ROSpec {inventory.RoSpecId}";
            Log(state.Text);
            await Task.Run(async () =>
            {
                try
                {
                    await foreach (var report in inventory.ReadReportsAsync(cancel.Token).ConfigureAwait(false))
                    {
                        lock (tagGate)
                        {
                            delivered++;
                            if (seen.TryGetValue(report.EpcHex, out var previous))
                            {
                                seen[report.EpcHex] = new(report, string.IsNullOrEmpty(report.TidHex) ? previous.Tid : report.TidHex,
                                    previous.Reports + 1, previous.SeenCount + (report.SeenCount ?? 1));
                            }
                            else if (seen.Count < MaxRows)
                            {
                                seen[report.EpcHex] = new(report, report.TidHex, 1, report.SeenCount ?? 1u);
                            }
                            else { omitted++; continue; }
                            dirty.Add(report.EpcHex);
                        }
                    }
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            });
        }
        catch (LlrpResourceConflictException)
        {
            Log("SDK 检测到资源冲突，请检查设备资源。");
            throw;
        }
        catch (LlrpResourceCapacityException)
        {
            Log("SDK 检测到资源容量不足，请检查设备能力。");
            throw;
        }
        finally
        {
            elapsed.Stop();
            scanning = false; scanCancellation = null;
            if (activeSession is { } ended)
            {
                sdkDropped = ended.DroppedReportCount;
            }

            activeSession = null;
            try
            {
                using var cleanup = Deadline();
                if (mode == ScanMode.ObserveRunning)
                {
                    if (inventory is not null)
                    {
                        await inventory.StopAsync(cleanup.Token); // Detach only.
                        state.Text = "已退出查看，未停止设备上的盘点。";
                        Log(state.Text);
                    }
                }
                else if (inventory is not null)
                {
                    if (!current.IsConnected || current.ResourceMode == ReaderResourceMode.StateUnknown)
                    {
                        throw new InvalidOperationException("连接中断或 SDK 未确认资源状态，无法验证远端已停止。");
                    }
                    if (mode == ScanMode.ReuseDisabled)
                    {
                        await inventory.StopAsync(cleanup.Token);
                        await RestoreDisabledAsync(current, inventory.RoSpecId, definition!, cleanup.Token);
                        state.Text = $"已停止，ROSpec {inventory.RoSpecId} 恢复停用，定义保留。";
                    }
                    else
                    {
                        if (current.AppliedInventory is not { IsCallerAuthored: false } owned ||
                            owned.RoSpecId != inventory.RoSpecId ||
                            !owned.AccessSpecIds.SequenceEqual(inventory.AccessSpecIds))
                        {
                            throw new InvalidOperationException("SDK 已失去本次资源的所有权确认，不执行删除。");
                        }
                        await current.ClearInventorySettingsAsync(cleanup.Token);
                        var remaining = await ObserveCurrentAsync(current, cleanup.Token);
                        if (current.AppliedInventory is not null || remaining.RoSpecs.Select(ReadRo).Any(ro => ro.Id == owned.RoSpecId) ||
                            remaining.AccessSpecs.Any(item => item switch
                            {
                                P101.AccessSpec a => owned.AccessSpecIds.Contains(a.AccessSpecID),
                                P11.AccessSpec a => owned.AccessSpecIds.Contains(a.AccessSpecID),
                                P20.AccessSpec a => owned.AccessSpecIds.Contains(a.AccessSpecID),
                                _ => true,
                            }))
                        {
                            throw new InvalidOperationException("未确认本次资源已清理。");
                        }
                        state.Text = $"盘点已结束；本次资源已清理（设备剩余 ROSpec {remaining.RoSpecs.Count} / AccessSpec {remaining.AccessSpecs.Count}）。";
                    }
                    Log(state.Text);
                }
                else if (attemptedStart)
                {
                    throw new InvalidOperationException("未取得盘点会话，不自动停止或删除，请查询设备状态。");
                }
            }
            catch (Exception cleanupError)
            {
                uncertain = true;
                Log("资源清理未确认: " + cleanupError.Message);
                state.Text = "资源清理未确认；禁止继续写入或盘点，请检查设备。";
            }
            RenderTags();
        }
    }
    private void ClearTable()
    {
        lock (tagGate) { seen.Clear(); dirty.Clear(); delivered = omitted = sdkDropped = 0; }
        rows.Clear(); tags.Rows.Clear(); elapsed.Reset(); RenderTags();
    }
    private void RenderTags()
    {
        KeyValuePair<string, TagItem>[] updates;
        int unique; long total, overflow;
        lock (tagGate)
        {
            updates = dirty.Select(key => new KeyValuePair<string, TagItem>(key, seen[key])).ToArray();
            dirty.Clear(); unique = seen.Count; total = delivered; overflow = omitted;
        }
        foreach (var (epc, item) in updates)
        {
            var report = item.Report;
            string extension = string.Join("  ", report.Extensions.Select(pair => $"{pair.Key}={FormatExtension(pair.Value)}"));
            object[] cells = [epc, item.Tid, report.AntennaId?.ToString() ?? "", report.PeakRssi?.ToString() ?? "", item.Reports, item.SeenCount, extension];
            if (rows.TryGetValue(epc, out var row))
            {
                row.SetValues(cells);
            }
            else
            {
                rows[epc] = tags.Rows[tags.Rows.Add(cells)];
            }
        }
        long dropped = activeSession?.DroppedReportCount ?? sdkDropped;
        counters.Text = $"唯一 EPC（表内） {unique}　报告 {total}　耗时 {elapsed.Elapsed.TotalSeconds:F1}s　SDK 丢弃 {dropped}　表格容量外报告 {overflow}";
    }
    private static string FormatExtension(object? value) => value switch
    {
        IEnumerable<ushort> words => string.Concat(words.Select(w => w.ToString("X4", CultureInfo.InvariantCulture))),
        _ => value?.ToString() ?? ""
    };
    private void SelectTag()
    {
        if (tags.SelectedRows.Count == 0)
        {
            return;
        }

        var row = tags.SelectedRows[0];
        selectorKind.SelectedIndex = 0;
        selector.Text = row.Cells[0].Value?.ToString() ?? "";
        if (ushort.TryParse(row.Cells[2].Value?.ToString(), out ushort antenna) && antenna >= 1 && antenna <= accessAntenna.Maximum)
        {
            accessAntenna.Value = antenna;
        }

        tabs.SelectedIndex = 2;
        Log("已选择 EPC，访问前请确认测试标签。");
    }
    private IEnumerable<IReaderSettingsSerializationContributor> Serializers(LlrpReader current) =>
        current.Extensions.OfType<IReaderSettingsSerializationContributor>();
    private void ShowSnapshot(ReaderSettingsSnapshot snapshot)
    {
        var current = Connected();
        config.Text = ReaderSettingsSerializer.SerializeToJson(new ReaderSettings { Configuration = snapshot.Settings.Configuration }, Serializers(current));
        configurationConnection = current.ConnectionId;
        peripherals.Text = JsonSerializer.Serialize(new
        {
            snapshot.Status, resources = new { roSpecs = snapshot.Resources.RoSpecs.Count, accessSpecs = snapshot.Resources.AccessSpecs.Count,
                snapshot.Resources.HasForeignResources, snapshot.Resources.ManagedRoSpecState }
        }, Json);
    }
    private async Task QueryAsync()
    {
        using var timeout = Deadline();
        ShowSnapshot(await Connected().QuerySettingsAsync(timeout.Token));
        state.Text = "当前配置已读取；编辑 JSON 后可以验证。"; Log(state.Text);
    }
    private ReaderConfiguration ConfigurationDraft(LlrpReader current)
    {
        if (configurationConnection != current.ConnectionId)
        {
            throw new InvalidOperationException("配置草稿不是当前连接，请重新读取。");
        }

        var settings = ReaderSettingsSerializer.DeserializeFromJson(config.Text, Serializers(current));
        if (settings.Inventory is not null || settings.Extensions.Count != 0)
        {
            throw new InvalidOperationException("仅接受设备 Configuration；不接受盘点或根级扩展。");
        }

        return settings.Configuration;
    }
    private async Task ValidateAsync()
    {
        var current = Connected();
        using var timeout = Deadline();
        var check = await current.ValidateConfigurationAsync(ConfigurationDraft(current), timeout.Token);
        peripherals.Text = JsonSerializer.Serialize(check.Diagnostics, Json);
        state.Text = check.IsValid ? "配置验证通过（尚未写入）" : "配置验证失败";
        Log(state.Text);
    }
    private async Task ApplyAsync()
    {
        var current = Connected();
        using var timeout = Deadline();
        var draft = ConfigurationDraft(current);
        (await current.ValidateConfigurationAsync(draft, timeout.Token)).ThrowIfInvalid();
        if (MessageBox.Show(this, "将写入 Reader 当前配置（含厂商配置）。仅在独占测试设备上执行；不会写标签。确认？", "配置写入", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return;
        }

        using var operation = Deadline();
        await RequireEmptyAsync(current, operation.Token);
        try
        {
            await current.ApplyConfigurationAsync(draft, operation.Token);
            ShowSnapshot(await current.QuerySettingsAsync(operation.Token));
            state.Text = "配置写入已确认并重新读回；请检查返回值。"; Log(state.Text);
        }
        catch { configurationConnection = null; Log("配置写入/读回未确认，请重新查询，禁止直接重试。"); throw; }
    }
    private async Task ObserveAsync()
    {
        using var timeout = Deadline();
        var resources = await Connected().ObserveResourcesAsync(timeout.Token);
        peripherals.Text = JsonSerializer.Serialize(new { RoSpecs = resources.RoSpecs.Count, AccessSpecs = resources.AccessSpecs.Count,
            resources.HasManagedInventory, resources.HasForeignResources, resources.ManagedRoSpecState }, Json);
        Log($"ROSpec={resources.RoSpecs.Count}, AccessSpec={resources.AccessSpecs.Count}, foreign={resources.HasForeignResources}");
    }
    private TagSelection Selection() => selectorKind.Text == "TID" ? TagSelection.ByTid(selector.Text.Trim()) : TagSelection.ByEpc(selector.Text.Trim());
    private TagMemoryBank Bank() => bank.Text switch { "EPC" => TagMemoryBank.ElectronicProductCode, "TID" => TagMemoryBank.Tid, _ => TagMemoryBank.User };
    private ReadTagRequest ReadRequest(TagSelection selection, TagMemoryBank memory, ushort words) => new()
    {
        Selection = selection, MemoryBank = memory, WordPointer = (ushort)word.Value,
        WordCount = words, AntennaId = (ushort)accessAntenna.Value, AccessPassword = password.Text
    };
    private void ShowResult(string action, TagAccessResult result)
    {
        accessResult.Text = JsonSerializer.Serialize(new { action, result.Success, result.Error, result.Tag.EpcHex, result.Tag.TidHex,
            result.ReadDataHex, result.Operation.WordsWritten, result.Tag.AntennaId }, Json);
        state.Text = result.Success ? $"{action}成功" : $"{action}失败: {result.Error}";
        Log(state.Text);
    }
    private async Task ReadAsync()
    {
        var current = Connected();
        using var timeout = Deadline(20);
        await RequireEmptyAsync(current, timeout.Token);
        try
        {
            var result = await current.ReadTagMemoryAsync(ReadRequest(Selection(), Bank(), (ushort)count.Value), TimeSpan.FromSeconds(5), timeout.Token);
            ShowResult("读取", result);
        }
        finally { await CheckAccessCleanupAsync(current); }
    }
    private async Task CheckAccessCleanupAsync(LlrpReader current)
    {
        try
        {
            using var cleanup = Deadline();
            await RequireEmptyAsync(current, cleanup.Token);
        }
        catch (Exception ex)
        {
            uncertain = true;
            Log("标签访问清理未确认: " + ex.Message);
            state.Text = "标签访问清理未确认，请检查设备。";
        }
    }
    private async Task WriteAsync(bool epc)
    {
        var current = Connected();
        var selection = Selection();
        string hex = data.Text.Trim().ToUpperInvariant();
        if (hex.Length == 0 || hex.Length % 4 != 0 || hex.Length > (epc ? 116 : 256))
        {
            throw new ArgumentException("请输入完整的 16 位 HEX words（EPC 最多 29 words，User 最多 64 words）。");
        }

        var words = Enumerable.Range(0, hex.Length / 4).Select(i => ushort.Parse(hex.AsSpan(i * 4, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
        if (MessageBox.Show(this, $"确认 RF 范围内仅有一枚可写测试标签？\n目标 {selector.Text}\n{(epc ? "EPC" : "User")} ← {hex}\n实际写入无法保证原子性；失败后不要盲目重试。", "标签写入确认",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return;
        }

        using var timeout = Deadline(35);
        await RequireEmptyAsync(current, timeout.Token);
        try
        {
            var tidBefore = await current.ReadTidAsync(selection, antennaId: (ushort)accessAntenna.Value, accessPassword: password.Text, timeout: TimeSpan.FromSeconds(5), cancellationToken: timeout.Token);
            if (!tidBefore.Success || tidBefore.ReadData.Count == 0) { ShowResult("写入前 TID 读取", tidBefore); return; }
            if (selectorKind.Text == "EPC" && !tidBefore.Tag.EpcHex.Equals(selector.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("读回 EPC 与选定值不完全一致，已取消写入。");
            }
            // Match the observed TID; this is still not proof of uniqueness, so physical isolation is required.
            var target = TagSelection.ByTid(tidBefore.ReadDataHex);
            TagAccessResult result;
            if (epc)
            {
                result = await current.WriteEpcAsync(target, hex, (ushort)accessAntenna.Value, password.Text, TimeSpan.FromSeconds(5), timeout.Token);
            }
            else
            {
                result = await current.WriteTagMemoryAsync(new WriteTagRequest { Selection = target, MemoryBank = TagMemoryBank.User,
                    WordPointer = (ushort)word.Value, WriteData = words, AntennaId = (ushort)accessAntenna.Value, AccessPassword = password.Text }, TimeSpan.FromSeconds(5), timeout.Token);
            }

            ShowResult("写入（尚待读回）", result);
            if (!result.Success) { Log("写入未确认，请检查标签，勿自动重试。"); return; }
            var verified = epc
                ? await current.ReadTidAsync(target, words: (ushort)tidBefore.ReadData.Count, antennaId: (ushort)accessAntenna.Value, accessPassword: password.Text, timeout: TimeSpan.FromSeconds(5), cancellationToken: timeout.Token)
                : await current.ReadTagMemoryAsync(ReadRequest(target, TagMemoryBank.User, (ushort)words.Length), TimeSpan.FromSeconds(5), timeout.Token);
            bool ok = verified.Success && (epc ? verified.Tag.EpcHex == hex && verified.ReadDataHex == tidBefore.ReadDataHex : verified.ReadDataHex == hex);
            ShowResult("读回", verified);
            state.Text = ok ? "写入及读回一致" : "写入已响应，读回未确认；请检查标签。"; Log(state.Text);
        }
        catch { Log("写入链路异常，标签状态可能已改变；请先读回，不自动重试。"); throw; }
        finally { await CheckAccessCleanupAsync(current); }
    }
    internal async Task<string> VerifyReadOnlyAsync(string endpoint, int tcpPort)
    {
        busy = true;
        UpdateControls();
        try
        {
            host.Text = endpoint;
            port.Value = tcpPort;
            await ConnectAsync();
            duration.Value = 10;
            tid.Checked = true;
            var current = Connected();
            phase.Checked = current.Extensions.Get<ImpinjReaderExtension>() is not null || current.Extensions.Get<ZebraReaderExtension>() is not null;
            serializedTid.Checked = highRssi.Checked = current.Extensions.Get<ImpinjReaderExtension>() is not null;
            await ScanAsync();
            if (uncertain)
            {
                throw new InvalidOperationException("Resource cleanup was not confirmed.");
            }
            RenderTags();
            int tagCount = tags.Rows.Count;
            int tidCount = tags.Rows.Cast<DataGridViewRow>().Count(row => !string.IsNullOrEmpty(row.Cells[1].Value?.ToString()));
            int vendorCount = tags.Rows.Cast<DataGridViewRow>().Count(row => !string.IsNullOrEmpty(row.Cells[6].Value?.ToString()));
            if (tagCount == 0 || tidCount == 0 || (phase.Checked && vendorCount == 0))
            {
                throw new InvalidOperationException($"No required reports: tags={tagCount}, TID={tidCount}, vendor={vendorCount}; logs={log.Text}");
            }
            var after = await current.ObserveResourcesAsync();
            if (after.RoSpecs.Count != 0 || after.AccessSpecs.Count != 0 || current.AppliedInventory is not null)
            {
                throw new InvalidOperationException("Dedicated-reader inventory cleanup did not leave empty resources.");
            }

            await ObserveAsync();
            var result = $"READ_ONLY_OK {endpoint}:{tcpPort}; tags={tagCount}; TID={tidCount}; vendor={vendorCount}; reports={delivered}; SDK dropped={sdkDropped}; remaining ROSpec={after.RoSpecs.Count}; AccessSpec={after.AccessSpecs.Count}";
            await DisconnectAsync();
            return result;
        }
        finally
        {
            busy = false;
            UpdateControls();
        }
    }

    private async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (allowClose)
        {
            return;
        }

        e.Cancel = true;
        if (closing)
        {
            return;
        }

        if (busy)
        {
            closeRequested = true;
            scanCancellation?.Cancel();
            state.Text = "正在停止或等待当前操作，完成后断开并关闭窗口。";
            return;
        }
        closing = true; UpdateControls();
        try { await DisconnectAsync(); }
        catch (Exception ex) { Log("关闭时断开异常: " + ex.Message); }
        finally { allowClose = true; BeginInvoke(new Action(Close)); }
    }
}
