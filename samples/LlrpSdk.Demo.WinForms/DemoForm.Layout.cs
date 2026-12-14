using System.Drawing;

namespace LlrpSdk.Demo.WinForms;

internal sealed partial class DemoForm : Form
{
    private readonly TextBox host = new() { Text = "192.168.40.88", Width = 155, Margin = new Padding(3, 5, 8, 3) };
    private readonly NumericUpDown port = Number(1, 65535, 5084, 80);
    private readonly ComboBox protocol = Choice("Auto", "1.0.1", "1.1", "2.0");
    private readonly ComboBox vendor = Choice("Auto", "Impinj", "Zebra", "Seuic", "None");
    private readonly Button connect = ButtonOf("连接");
    private readonly Button disconnect = ButtonOf("断开");
    private readonly Label identity = LabelOf("未连接");
    private readonly Label state = LabelOf("就绪");
    private readonly CheckedListBox antennas = new() { CheckOnClick = true, Width = 180, Height = 112, IntegralHeight = false };
    private readonly NumericUpDown sessionNumber = Number(0, 3, 0);
    private readonly NumericUpDown population = Number(1, 65535, 32);
    private readonly NumericUpDown duration = Number(1, 300, 15);
    private readonly CheckBox tid = new() { Text = "读取 TID (6 words)", AutoSize = true, Margin = new Padding(6, 7, 8, 4) };
    private readonly CheckBox phase = new() { Text = "厂商 Phase", AutoSize = true, Margin = new Padding(6, 7, 8, 4) };
    private readonly CheckBox serializedTid = new() { Text = "Impinj Serialized TID", AutoSize = true, Margin = new Padding(6, 7, 8, 4) };
    private readonly CheckBox highRssi = new() { Text = "Impinj 高精度 RSSI", AutoSize = true, Margin = new Padding(6, 7, 8, 4) };
    private readonly CheckBox overridePower = new() { Text = "覆盖本次盘点 RF", AutoSize = true, Margin = new Padding(6, 7, 8, 4) };
    private readonly Label takeoverNotice = LabelOf("按界面配置寻卡；替换设备上的停用任务前会确认。");
    private readonly NumericUpDown power = Number(0, 65535, 1);
    private readonly NumericUpDown hop = Number(0, 65535, 1);
    private readonly NumericUpDown channel = Number(0, 65535, 1);
    private readonly Button start = ButtonOf("开始寻卡");
    private readonly Button importInventory = ButtonOf("导入寻卡配置");
    private readonly Button exportInventory = ButtonOf("导出寻卡配置");
    private readonly Button stop = ButtonOf("停止并清理");
    private readonly Button clear = ButtonOf("清空表格");
    private readonly Label counters = LabelOf("唯一 EPC 0　报告 0　耗时 0s");
    private readonly DataGridView tags = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
        AllowUserToDeleteRows = false, MultiSelect = false, RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
        BackgroundColor = Color.White, BorderStyle = BorderStyle.FixedSingle
    };
    private readonly TextBox config = Editor();
    private readonly TextBox peripherals = Editor(true);
    private readonly Button query = ButtonOf("读取配置");
    private readonly Button validate = ButtonOf("验证 JSON");
    private readonly Button apply = ButtonOf("应用并读回");
    private readonly Button observe = ButtonOf("查询资源");
    private readonly TextBox selector = new() { Width = 360 };
    private readonly ComboBox selectorKind = Choice("EPC", "TID");
    private readonly ComboBox bank = Choice("User", "TID", "EPC");
    private readonly NumericUpDown accessAntenna = Number(1, 65535, 1);
    private readonly NumericUpDown word = Number(0, 65535, 0);
    private readonly NumericUpDown count = Number(1, 64, 6);
    private readonly TextBox password = new() { Text = "00000000", Width = 100, MaxLength = 8, UseSystemPasswordChar = true };
    private readonly TextBox data = new() { Width = 360 };
    private readonly Button useSelected = ButtonOf("使用选中 EPC");
    private readonly Button read = ButtonOf("读取");
    private readonly Button writeUser = ButtonOf("写 User 并读回");
    private readonly Button writeEpc = ButtonOf("写 EPC 并验证");
    private readonly TextBox accessResult = Editor(true);
    private readonly TextBox log = Editor(true);
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 250 };

    private static readonly Color Ink = Color.FromArgb(32, 45, 60);
    private static readonly Color Muted = Color.FromArgb(92, 105, 120);
    private static readonly Color Canvas = Color.FromArgb(245, 247, 250);
    private static readonly Color Line = Color.FromArgb(218, 224, 232);
    private static readonly Color Accent = Color.FromArgb(34, 97, 164);
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill, Padding = new Point(14, 6) };

    private void BuildUi()
    {
        Text = "LLRPCSharp V3 | SDK 测试工具";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(980, 740);
        Size = new Size(1320, 840);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9F);
        ForeColor = Ink;
        BackColor = Canvas;
        var outer = Stack(4);
        outer.Padding = new Padding(12);
        outer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        outer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        outer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        outer.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var title = new Label { Text = "LLRP Reader 测试台", AutoSize = true, Font = new Font(Font.FontFamily, 16, FontStyle.Bold), ForeColor = Ink, Margin = new Padding(4, 4, 18, 4) };
        var subtitle = Hint("SDK Demo  ·  V3 Preview");
        outer.Controls.Add(Flow(title, subtitle), 0, 0);

        var connection = AutoStack(3);
        connection.Controls.Add(Flow(LabelOf("Reader IP"), host, LabelOf("端口"), port, LabelOf("协议"), protocol, LabelOf("厂商"), vendor, connect, disconnect), 0, 0);
        identity.ForeColor = Muted;
        identity.Margin = new Padding(4, 3, 4, 6);
        connection.Controls.Add(Flow(identity), 0, 1);
        takeoverNotice.ForeColor = Color.FromArgb(150, 90, 20);
        takeoverNotice.Margin = new Padding(4, 0, 4, 2);
        connection.Controls.Add(Flow(takeoverNotice), 0, 2);
        outer.Controls.Add(Section("设备连接", connection), 0, 1);

        tabs.TabPages.Add(InventoryTab());
        tabs.TabPages.Add(ConfigurationTab());
        tabs.TabPages.Add(AccessTab());
        var logs = Page("诊断日志");
        logs.Controls.Add(FillSection("操作记录", log));
        tabs.TabPages.Add(logs);
        outer.Controls.Add(tabs, 0, 2);

        state.ForeColor = Muted;
        state.Margin = new Padding(4, 6, 4, 5);
        outer.Controls.Add(Flow(state), 0, 3);
        Controls.Add(outer);
        Resize += (_, _) =>
        {
            identity.MaximumSize = new Size(Math.Max(300, ClientSize.Width - 90), 0);
            state.MaximumSize = new Size(Math.Max(300, ClientSize.Width - 50), 0);
            counters.MaximumSize = new Size(Math.Max(280, ClientSize.Width - 100), 0);
        };

        StylePrimary(connect);
        StylePrimary(start);
        StylePrimary(read);
        StyleWrite(apply);
        StyleWrite(writeUser);
        StyleWrite(writeEpc);
        ConfigureGrid();
        AcceptButton = connect;
    }

    internal void VerifyLayout()
    {
        foreach (Size size in new[] { new Size(1320, 840), MinimumSize })
        {
            Size = size;
            PerformLayout();
            Control[][] required =
            [
                [antennas, duration, sessionNumber, population, tid, phase, serializedTid, highRssi, overridePower, power, hop, channel, start, stop, clear, useSelected, importInventory, exportInventory, counters, tags],
                [query, validate, apply, observe, config, peripherals],
                [selector, selectorKind, bank, accessAntenna, word, count, password, data, read, writeUser, writeEpc, accessResult],
                [log]
            ];
            for (int page = 0; page < required.Length; page++)
            {
                tabs.SelectedIndex = page;
                PerformLayout();
                tabs.SelectedTab!.PerformLayout();
                foreach (Control control in new Control[] { host, port, protocol, vendor, connect, disconnect, identity, takeoverNotice, state }.Concat(required[page]))
                {
                    if (!control.Visible || control.Width < 1 || control.Height < 1)
                    {
                        throw new InvalidOperationException($"Hidden or empty control at {size}, page {page}: {control.GetType().Name} {control.Text}");
                    }
                    var bounds = control.RectangleToScreen(control.ClientRectangle);
                    for (Control? parent = control.Parent; parent is not null; parent = parent.Parent)
                    {
                        var area = parent.RectangleToScreen(parent.ClientRectangle);
                        if (!area.Contains(bounds))
                        {
                            throw new InvalidOperationException($"Clipped control at {size}, page {page}: {control.GetType().Name} {control.Text}; bounds={bounds}; parent={parent.GetType().Name} {area}");
                        }
                    }
                }
                if (page == 0 && tags.Height < 120)
                {
                    throw new InvalidOperationException($"Inventory table too short at {size}: {tags.Height}");
                }
            }
        }
        tabs.SelectedIndex = 0;
    }

    private void ConfigureGrid()
    {
        tags.BorderStyle = BorderStyle.FixedSingle;
        tags.GridColor = Line;
        tags.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        tags.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        tags.EnableHeadersVisualStyles = false;
        tags.ColumnHeadersHeight = 34;
        tags.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        tags.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(233, 239, 245);
        tags.ColumnHeadersDefaultCellStyle.ForeColor = Ink;
        tags.ColumnHeadersDefaultCellStyle.Font = new Font(Font, FontStyle.Bold);
        tags.DefaultCellStyle.ForeColor = Ink;
        tags.DefaultCellStyle.SelectionBackColor = Color.FromArgb(213, 232, 251);
        tags.DefaultCellStyle.SelectionForeColor = Ink;
        tags.DefaultCellStyle.Padding = new Padding(5, 0, 5, 0);
        tags.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 250, 252);
        tags.RowTemplate.Height = 30;
        foreach ((string name, int width) in new (string, int)[] { ("EPC", 285), ("TID", 235), ("天线", 65), ("RSSI (dBm)", 95), ("报告数", 85), ("SeenCount", 95), ("厂商扩展字段（原始值）", 300) })
        {
            tags.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = name, Width = width, SortMode = DataGridViewColumnSortMode.NotSortable });
        }
        tags.Columns[0].DefaultCellStyle.Font = new Font("Consolas", 10);
        tags.Columns[1].DefaultCellStyle.Font = new Font("Consolas", 10);
        for (int i = 2; i <= 5; i++)
        {
            tags.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        }
        tags.Columns[^1].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        tags.Columns[^1].MinimumWidth = 200;
    }

    private TabPage InventoryTab()
    {
        var page = Page("实时盘点");
        var layout = Stack(4);
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var settings = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, ColumnCount = 2, RowCount = 1 };
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 222));
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var left = AutoStack(2);
        antennas.Dock = DockStyle.Top;
        antennas.Height = 84;
        antennas.BorderStyle = BorderStyle.FixedSingle;
        left.Controls.Add(antennas, 0, 0);
        left.Controls.Add(Flow(Hint("请按实际接线选择")), 0, 1);
        settings.Controls.Add(Section("天线", left), 0, 0);

        var right = AutoStack(3);
        right.Controls.Add(Flow(LabelOf("时长(s)"), duration, LabelOf("Session"), sessionNumber, LabelOf("Population"), population), 0, 0);
        right.Controls.Add(Flow(tid, phase, serializedTid, highRssi), 0, 1);
        right.Controls.Add(Flow(overridePower, LabelOf("功率索引"), power, LabelOf("Hop"), hop, LabelOf("Channel"), channel), 0, 2);
        settings.Controls.Add(Section("盘点参数 / 报告字段", right), 1, 0);
        layout.Controls.Add(settings, 0, 0);

        layout.Controls.Add(Flow(start, stop, clear, useSelected, importInventory, exportInventory), 0, 1);
        counters.Font = new Font(Font, FontStyle.Bold);
        counters.ForeColor = Ink;
        var stats = Flow(counters);
        stats.BackColor = Color.FromArgb(234, 241, 248);
        stats.Padding = new Padding(8, 2, 8, 2);
        layout.Controls.Add(stats, 0, 2);
        layout.Controls.Add(tags, 0, 3);
        page.Controls.Add(layout);
        return page;
    }

    private TabPage ConfigurationTab()
    {
        var page = Page("设备配置 / 资源");
        var layout = Stack(3);
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
        layout.Controls.Add(Flow(query, validate, apply, observe, Hint("应用配置不部署盘点")), 0, 0);
        layout.Controls.Add(FillSection("设备配置 JSON", config), 0, 1);
        layout.Controls.Add(FillSection("设备状态 / 资源 / 验证结果", peripherals), 0, 2);
        page.Controls.Add(layout);
        return page;
    }

    private TabPage AccessTab()
    {
        var page = Page("标签操作");
        var layout = Stack(4);
        for (int i = 0; i < 3; i++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var target = AutoStack(2);
        target.Controls.Add(Flow(LabelOf("选择方式"), selectorKind, selector, LabelOf("天线"), accessAntenna), 0, 0);
        target.Controls.Add(Flow(LabelOf("Bank"), bank, LabelOf("Word offset"), word, LabelOf("Words"), count, LabelOf("密码"), password, read), 0, 1);
        layout.Controls.Add(Section("目标标签 / 内存读取", target), 0, 0);
        layout.Controls.Add(Section("写入测试", Flow(LabelOf("写入 HEX"), data, writeUser, writeEpc)), 0, 1);
        var notice = Hint("写入仅限单枚隔离测试标签；EPC/TID 匹配不是唯一性保证。超时后先读回，不自动重试。");
        notice.ForeColor = Color.FromArgb(143, 82, 24);
        layout.Controls.Add(Flow(notice), 0, 2);
        layout.Controls.Add(FillSection("操作结果", accessResult), 0, 3);
        page.Controls.Add(layout);
        return page;
    }

    private static TabPage Page(string title) => new(title) { BackColor = Canvas, Padding = new Padding(6) };
    private static TableLayoutPanel Stack(int rows) => new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows, Padding = new Padding(2) };
    private static TableLayoutPanel AutoStack(int rows)
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = rows };
        for (int i = 0; i < rows; i++)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }
        return panel;
    }
    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, WrapContents = true, Padding = new Padding(2), Margin = new Padding(2) };
        panel.Controls.AddRange(controls);
        return panel;
    }
    private static GroupBox Section(string title, Control child)
    {
        var group = new GroupBox { Text = title, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(9, 8, 9, 7), BackColor = Color.White, ForeColor = Ink, Margin = new Padding(3, 4, 3, 4) };
        child.Dock = DockStyle.Top;
        group.Controls.Add(child);
        return group;
    }
    private static GroupBox FillSection(string title, Control child)
    {
        var group = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(9, 8, 9, 8), BackColor = Color.White, ForeColor = Ink, Margin = new Padding(3, 4, 3, 4) };
        child.Dock = DockStyle.Fill;
        group.Controls.Add(child);
        return group;
    }
    private static Label LabelOf(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(4, 8, 4, 4) };
    private static Label Hint(string text) => new() { Text = text, AutoSize = true, ForeColor = Muted, Margin = new Padding(4, 8, 4, 4) };
    private static Button ButtonOf(string text)
    {
        var button = new Button { Text = text, AutoSize = true, MinimumSize = new Size(88, 32), Padding = new Padding(8, 0, 8, 0), FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = Ink, Margin = new Padding(4, 3, 4, 3) };
        button.FlatAppearance.BorderColor = Line;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(235, 241, 247);
        return button;
    }
    private static void StylePrimary(Button button)
    {
        button.BackColor = Accent;
        button.ForeColor = Color.White;
        button.FlatAppearance.BorderColor = Accent;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(27, 81, 139);
    }
    private static void StyleWrite(Button button)
    {
        button.ForeColor = Color.FromArgb(143, 82, 24);
        button.FlatAppearance.BorderColor = Color.FromArgb(202, 166, 121);
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(255, 246, 232);
    }
    private static NumericUpDown Number(decimal min, decimal max, decimal value, int width = 66) => new() { Minimum = min, Maximum = max, Value = value, Width = width, TextAlign = HorizontalAlignment.Center, Margin = new Padding(3, 5, 8, 3) };
    private static ComboBox Choice(params string[] values)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 105, Margin = new Padding(3, 5, 8, 3) };
        box.Items.AddRange(values);
        box.SelectedIndex = 0;
        return box;
    }
    private static TextBox Editor(bool readOnly = false) => new()
    {
        Multiline = true, ReadOnly = readOnly, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, WordWrap = false,
        Font = new Font("Consolas", 10), BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle
    };
}
