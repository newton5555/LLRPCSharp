(function () {
      const query = new URLSearchParams(window.location.search);
      let savedLang = null;
      try { savedLang = window.localStorage.getItem('llrpDocsLang'); } catch (e) {}
      const requestedLang = (query.get('lang') || savedLang || 'zh').toLowerCase();

      const state = {
        lang: requestedLang.startsWith('en') ? 'en' : 'zh',
        mainTab: 'sdk',
        sdkCode: 'inventory'
      };

      const fileLabels = {
        inventory: 'Inventory.cs',
        config: 'Configuration.cs',
        tag: 'TagAccess.cs',
        vendor: 'VendorExtensions.cs'
      };

      function highlightLine(line) {
        const esc = line.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
        const re = /(\/\/[^\n]*|@?"(?:\\.|[^"\\])*"|\b(?:using|await|var|new|break|true|false|null|with|in|foreach)\b|\b(?:LlrpReader|InventorySettings|InventorySettingsBuilder|InventorySession|TagReport|ReaderConfigurationSnapshot|KeepaliveConfiguration|KeepaliveTriggerType|TagSelection|TagAccessResult|ReadTagRequest|TagMemoryBank|Console)\b|\b\d[\d_]*\b)/g;
        return esc.replace(re, (m) => {
          if (m.startsWith('//')) return `<span class="tok-cm">${m}</span>`;
          if (m.startsWith('"') || m.startsWith('@"')) return `<span class="tok-str">${m}</span>`;
          if (/^\d/.test(m)) return `<span class="tok-num">${m}</span>`;
          if (/^(using|await|var|new|break|true|false|null|with|in|foreach)$/.test(m)) return `<span class="tok-kw">${m}</span>`;
          return `<span class="tok-ty">${m}</span>`;
        });
      }

      const sdkSnippets = {
        inventory: `using LlrpSdk;

await using LlrpReader reader = LlrpReader
    .CreateBuilder("192.168.1.100")
    .Build();

await reader.ConnectAsync();

InventorySettings settings = new InventorySettingsBuilder()
    .Antennas(1)
    .StartExplicitly()
    .StopAfter(5_000)
    .ReportEveryTag()
    .Build();

await using InventorySession inventory =
    await reader.StartInventoryAsync(settings);

await foreach (TagReport report in inventory.ReadReportsAsync())
{
    Console.WriteLine(
        $"EPC={report.EpcHex} Ant={report.AntennaId} RSSI={report.PeakRssi}");
    break;
}

await reader.StopInventoryAsync();
await reader.ClearInventorySettingsAsync();`,
        config: `using LlrpSdk;

ReaderConfigurationSnapshot snap = await reader.QueryConfigurationAsync();

await reader.ApplyConfigurationAsync(snap.Configuration with
{
    Keepalive = new KeepaliveConfiguration
    {
        TriggerType = KeepaliveTriggerType.Periodic,
        IntervalMs = 5000,
    },
});

await reader.SetGpoAsync(portNumber: 1, state: true);`,
        tag: `using LlrpSdk;

TagSelection tag = TagSelection.ByEpc("E28011710000020D056E9D0E");

TagAccessResult tid = await reader.ReadTidAsync(
    tag, words: 6, antennaId: 1);

TagAccessResult user = await reader.ReadTagMemoryAsync(new ReadTagRequest
{
    Selection = tag,
    MemoryBank = TagMemoryBank.User,
    WordPointer = 0,
    WordCount = 2,
    AntennaId = 1,
});`,
        vendor: `using LlrpSdk;
using LlrpSdk.Extensions.Impinj;
using LlrpSdk.Extensions.Zebra;

await using LlrpReader reader = LlrpReader
    .CreateBuilder("192.168.1.100")
    .UseImpinj()
    .UseZebra()
    .Build();

await reader.ConnectAsync();`
      };

      const i18n = {
        zh: {
          'meta.description': 'LLRPCSharp：面向 .NET 10 的 RFID LLRP SDK 与现场调试终端，支持 LLRP 1.0.1 / 1.1 / 2.0。',
          'nav.docs': '文档', 'nav.releases': '下载', 'nav.aria': '主导航',
          'hero.title': 'LLRPCSharp <span class="text-slate-500 font-medium">/</span> <span class="text-cyan-300">.NET RFID 通信库</span>',
          'hero.desc': '用 C# 连接读写器、盘点、改配置、读写标签；覆盖 LLRP 1.0.1 / 1.1 / 2.0，附带可离线演练的 Rust 现场终端和虚拟读写器。',
          'hero.badgeDevices': 'R420 / FX9600 实测',
          'hero.ctaStart': '快速开始', 'hero.ctaDl': '下载发布包', 'hero.ctaCli': '无硬件？试 CLI',
          'hero.alt': 'LLRPCSharp SDK 盘点状态界面',
          'qs.title': '5 分钟跑通第一次盘点',
          'qs.desc': '三步拿到第一张标签报告；没有硬件也可以先用模拟模式体验完整终端。',
          'qs.s1': '安装 SDK', 'qs.p1': '.NET 10 项目直接引用，没有额外原生依赖。',
          'qs.s2': '连接并开始盘点', 'qs.p2': '用 InventorySettings 描述天线、时长和上报方式，SDK 负责生成并托管 ROSpec / AccessSpec。',
          'qs.s2link': '查看完整 C# 代码',
          'qs.s3': '读取标签报告', 'qs.p3': 'TagReport 带 EPC、天线、RSSI、时间戳等字段，可直接接入业务。',
          'qs.simDesc': '没有读写器也能试：模拟模式内置虚拟标签，F2 打开 Dashboard，/diagnostics 查看抓包与帧解码。',
          'qs.simBtn': '看 CLI 界面',
          'tabs.sdk': 'LlrpSdk（.NET SDK）', 'tabs.cli': 'llrp.exe（读写器 CLI）', 'tabs.aria': '产品切换',
          'sdk.desc': '面向现代 .NET 的托管 RFID 读写器 API，封装连接生命周期、能力发现、配置意图、流式盘存与标准 C1G2 标签访问。',
          'sdk.cap1': '连接 / Keepalive', 'sdk.cap2': '流式盘存', 'sdk.cap3': 'C1G2 读写/锁/灭活', 'sdk.cap4': 'GPI / 天线事件',
          'sdk.f1t': '多版本统一 API',
          'sdk.f1': 'LlrpReader 统一封装连接、Keepalive、流式盘存与 C1G2 标签操作；LLRP 1.0.1（42 消息 / 111 参数）到 1.1 / 2.0 的差异收敛在适配器后。',
          'sdk.f2t': '托管资源安全',
          'sdk.f2': '托管模式（默认 PreserveForeign）保留外部任务，重连不重放写操作；专家模式可通过 RoSpecs、AccessSpecs 与 Protocol 直发协议。',
          'sdk.f3t': '厂商扩展可选装',
          'sdk.f3': 'Impinj（10.58 全量：4 消息 / 104 参数 / 49 枚举）与 Zebra 扩展包按设备身份自动激活，注入强类型设置与报告字段；核心 SDK 保持无厂商耦合。',
          'sdk.f4t': 'LTK.NET 的现代化选择',
          'sdk.f4': '1.0.1 消息/参数/枚举与官方 LTKNET 同名同数，客户端事务、事件与自定义扩展钩子一一对应；另加 1.1 / 2.0、高层 SDK 与 Rust 终端。',
          'sdk.btnGuide': 'SDK 完整指南', 'sdk.btnApi': 'API 声明',
          'sdk.tInv': '盘点', 'sdk.tCfg': '改配置', 'sdk.tTag': '读标签', 'sdk.tExt': '厂商扩展',
          'sdk.outLabel': '运行结果',
          'out.inventory': 'EPC=E28011710000020D056E9D0E  Antenna=1  RSSI=-52 dBm\nReads=1  FirstSeen=04:36:12 UTC',
          'out.config': 'Applied: Keepalive = Periodic (5000 ms) · GPO 1 = High',
          'out.tag': 'TID=E28011710000020D056E9D0E...  User[0..2]=3008',
          'out.vendor': 'Connected · LLRP 1.0.1 · Impinj extension active',
          'cli.title': 'Rust 读写器终端（llrp.exe）',
          'cli.desc': '开箱即用的现场调试终端，内置 .NET Host 无需额外安装环境。解压后保留同级 <code>host/</code> 目录，支持先用 <code>--sim</code> 模拟演练再连真机。',
          'cli.k1': '盘点仪表盘（跟踪至多 10,000 EPC）', 'cli.k2': 'SDK 模式抓包、过滤与帧解码', 'cli.k3': '双语交互界面',
          'cli.btnDl': '下载 Windows x64 ZIP', 'cli.btnGuide': 'CLI 使用手册',
          'cli.alt': 'llrp.exe F2 Dashboard 标签列表（模拟模式）',
          'compat.title': '兼容性与 LTK.NET 迁移',
          'compat.desc': '协议面按 LLRP 规范逐项生成，1.0.1 与官方 LTK.NET 同名同数；真机结论只适用于记录过的型号、固件与操作。',
          'compat.th1': '能力', 'compat.th2': '覆盖情况',
          'compat.r1': '42 消息 / 111 参数 / 42 枚举 / 14 choice，与官方 LTKNET 逐一对应；Impinj R420、Zebra FX9600 真机只读实测',
          'compat.r2': 'GET_SUPPORTED_VERSION / SET_PROTOCOL_VERSION 协商与虚拟端点互操作；不宣称真机认证',
          'compat.r3': '10.58 定义全量：4 消息 / 104 参数 / 49 枚举，UseImpinj() 自动激活',
          'compat.r4': '4 消息 / 74 参数，UseZebra() 按设备身份激活',
          'compat.r5k': '自定义扩展',
          'compat.r5': '直接导入 LTK XML 定义生成代码；Codec Registry 注册自定义消息/参数',
          'compat.mTitle': '从 LTK.NET 迁移',
          'compat.m1': '1.0.1 协议面与官方 LTKNET 逐项同名同数（42 消息 / 111 参数 / 42 枚举 / 14 choice）',
          'compat.m2': 'LLRPClient 的事务、事件、原始帧与自定义消息/参数钩子都有对应实现',
          'compat.m3': '多出 1.1 / 2.0、托管式高层 SDK、Rust 现场终端与虚拟读写器',
          'compat.m4': 'MIT 许可，.NET 10；SDK、CLI 与虚拟设备同仓开源',
          'compat.note': '此快照面向 V3.0.1。真机证据仅适用于记录中的型号、固件及操作；R420 长压异常未解决；1.1 / 2.0 仅经虚拟互操作验收。',
          'compat.linkCompat': '兼容性矩阵', 'compat.linkAcceptance': '真机验收记录',
          'docs.title': '文档与资源',
          'docs.desc': '按任务找到对应的指南、示例与验收记录。',
          'docs.sdkTitle': 'SDK 完整指南', 'docs.sdkDesc': '连接、配置、盘点与标签操作的指南与示例。',
          'docs.apiTitle': 'V3 公开 API 声明', 'docs.apiDesc': 'V3 公开类型与成员的完整声明索引。',
          'docs.cliTitle': 'CLI 使用手册', 'docs.cliDesc': 'llrp.exe 的连接、命令、Dashboard 与诊断用法。',
          'more.vTitle': '虚拟读写器', 'more.vDesc': '无硬件联调与自动化测试，支持进程内托管与命令行启动。',
          'more.dDesc': 'Windows 桌面参考源码，演示参数盘点与任务冲突保护。',
          'more.cTitle': '兼容性矩阵', 'more.cDesc': '支持版本、协议能力与真机验收范围。',
          'faq.title': '常见问题',
          'faq.q1': '没有硬件能先试吗？',
          'faq.a1': '能。运行 <code>.\\llrp.exe --sim</code> 打开内置模拟读写器，用 F2 Dashboard 看盘点、<code>/diagnostics</code> 看帧解码；SDK 测试可直接用虚拟读写器 LlrpDevice.Virtual.Hosting。',
          'faq.q2': '支持哪些读写器和协议版本？',
          'faq.a2': 'LLRP 1.0.1 / 1.1 / 2.0。1.0.1 在 Impinj R420 与 Zebra FX9600 上有只读真机证据；1.1 / 2.0 目前经虚拟端点互操作验证。',
          'faq.q3': '和 LTK.NET 是什么关系？',
          'faq.a3': 'LLRPCSharp 提供现代 .NET 替代方案：1.0.1 协议定义及 Impinj 10.58 扩展生成覆盖，并提供事务、事件、扩展钩子与高层 SDK。它不是 LTK.NET 二进制或源码兼容替换；需重新编译、适配 API 并验证设备行为。',
          'faq.q4': '能做哪些标签操作？',
          'faq.a4': '实现标准 C1G2 读、写、锁、灭活、块擦除及操作序列；具体操作取决于标签与读写器。一般真机写入、锁等不在 3.0.1 补丁真机验收范围内。对有副作用的操作先确认目标和读回结果，不盲目重试。',
          'faq.q5': '许可证是什么？',
          'faq.a5': 'MIT。SDK、CLI 与虚拟设备同仓开源。',
          'footer.privacy': '隐私政策', 'footer.snapshot': '3.0.1 文档快照', 'footer.docs': '文档源码', 'footer.releases': '发布页', 'common.copy': '复制',
          'download.title': "下载与版本",
          'download.desc': "3.0.1 资源可用后，以同版本升级 SDK 与扩展；TUI 与 C# CLI 须各自整目录替换。发布前请继续使用 3.0.0。",
          'download.sdk': "NuGet 包 · 3.0.1",
          'download.tui': "Rust Reader Console · Windows x64",
          'download.csharp': "C# CLI · 多平台",
          'download.resources': "文档与迁移",
          'download.docs': "文档 ZIP",
          'download.notes': "发布及升级说明",
          'download.previous': "上一版本 3.0.0",
          'download.migrate': "V2 → V3 迁移指南",
          'download.v2': "V2 历史文档",
          'download.sha': "SHA-256 校验",
          'download.csGuide': "C# CLI 指南",
          'download.demo': "WinForms / Console 源码示例",
          'download.all': "全部发布资源",
          'meta.sdk': 'NuGet · LlrpSdk', 'meta.cli': 'Windows x64 · host/ bundled'
        },
        en: {
          'meta.description': 'LLRPCSharp: a .NET 10 RFID LLRP SDK and field console for LLRP 1.0.1 / 1.1 / 2.0.',
          'nav.docs': 'Docs', 'nav.releases': 'Downloads', 'nav.aria': 'Main navigation',
          'hero.title': 'LLRPCSharp <span class="text-slate-500 font-medium">/</span> <span class="text-cyan-300">.NET RFID Library</span>',
          'hero.desc': 'Connect, configure, run inventory, and access tags from C# across LLRP 1.0.1 / 1.1 / 2.0 — with a self-contained Rust field console and virtual readers you can run without hardware.',
          'hero.badgeDevices': 'R420 / FX9600 tested',
          'hero.ctaStart': 'Quick Start', 'hero.ctaDl': 'Releases', 'hero.ctaCli': 'Try CLI without hardware',
          'hero.alt': 'LLRPCSharp SDK inventory status screen',
          'qs.title': 'Run your first inventory in 5 minutes',
          'qs.desc': 'Three steps to your first tag report — and a full simulated console you can try without hardware.',
          'qs.s1': 'Install the SDK', 'qs.p1': 'Reference it from any .NET 10 project; no native dependencies.',
          'qs.s2': 'Connect and start inventory', 'qs.p2': 'Describe antennas, duration and report mode with InventorySettings; the SDK builds and owns the ROSpec / AccessSpec.',
          'qs.s2link': 'See the full C# example',
          'qs.s3': 'Read tag reports', 'qs.p3': 'TagReport carries EPC, antenna, RSSI and timestamps, ready for your application.',
          'qs.simDesc': 'No reader? Simulation mode ships virtual tags. Press F2 for the Dashboard, or open /diagnostics for captures and frame decoding.',
          'qs.simBtn': 'View the CLI',
          'tabs.sdk': 'LlrpSdk (.NET SDK)', 'tabs.cli': 'llrp.exe (Reader CLI)', 'tabs.aria': 'Product switch',
          'sdk.desc': 'Managed .NET RFID reader API covering connection lifecycle, capabilities, configuration intent, streamed inventory, and standard C1G2 Tag Access.',
          'sdk.cap1': 'Session / Keepalive', 'sdk.cap2': 'Streamed Inventory', 'sdk.cap3': 'C1G2 Read/Write/Lock/Kill', 'sdk.cap4': 'GPI / Antenna Events',
          'sdk.f1t': 'Multi-version API',
          'sdk.f1': 'LlrpReader wraps sessions, keepalive, streamed inventory and C1G2 Tag Access; LLRP 1.0.1 (42 messages / 111 parameters) through 1.1 / 2.0 are unified behind version adapters.',
          'sdk.f2t': 'Managed resource safety',
          'sdk.f2': 'Managed mode preserves foreign tasks (PreserveForeign by default) and never replays writes on reconnect; expert mode reaches RoSpecs, AccessSpecs and Protocol directly.',
          'sdk.f3t': 'Optional vendor extensions',
          'sdk.f3': 'Optional Impinj (10.58 full: 4 messages / 104 parameters / 49 enums) and Zebra packages activate on matching reader identity, adding typed settings and report fields without coupling the core SDK.',
          'sdk.f4t': 'Modern alternative to LTK.NET',
          'sdk.f4': 'LLRP 1.0.1 messages, parameters and enums match the official LTK.NET one-for-one, with matching client transactions, events and custom-extension hooks — plus 1.1 / 2.0, a high-level SDK and a Rust console.',
          'sdk.btnGuide': 'SDK Guide', 'sdk.btnApi': 'API Index',
          'sdk.tInv': 'Inventory', 'sdk.tCfg': 'Config', 'sdk.tTag': 'Read Tag', 'sdk.tExt': 'Extensions',
          'sdk.outLabel': 'SAMPLE OUTPUT',
          'out.inventory': 'EPC=E28011710000020D056E9D0E  Antenna=1  RSSI=-52 dBm\nReads=1  FirstSeen=04:36:12 UTC',
          'out.config': 'Applied: Keepalive = Periodic (5000 ms) · GPO 1 = High',
          'out.tag': 'TID=E28011710000020D056E9D0E...  User[0..2]=3008',
          'out.vendor': 'Connected · LLRP 1.0.1 · Impinj extension active',
          'cli.title': 'Rust Reader Console (llrp.exe)',
          'cli.desc': 'Self-contained field console for Windows x64 with a bundled .NET Host. Keep <code>host/</code> next to <code>llrp.exe</code> and start with <code>--sim</code>.',
          'cli.k1': 'Live dashboard (up to 10,000 EPCs)', 'cli.k2': 'SDK wire capture, filter & decode', 'cli.k3': 'ZH / EN UI',
          'cli.btnDl': 'Download Win x64 ZIP', 'cli.btnGuide': 'CLI Guide',
          'cli.alt': 'llrp.exe F2 Dashboard tag list in simulation mode',
          'compat.title': 'Compatibility and LTK.NET migration',
          'compat.desc': 'Generated item-by-item from the LLRP definitions; 1.0.1 matches the official LTK.NET name-for-name, and hardware results apply only to the recorded models, firmware and operations.',
          'compat.th1': 'Capability', 'compat.th2': 'Coverage',
          'compat.r1': '42 messages / 111 parameters / 42 enums / 14 choices matching official LTK.NET; read-only hardware runs on Impinj R420 and Zebra FX9600',
          'compat.r2': 'GET_SUPPORTED_VERSION / SET_PROTOCOL_VERSION negotiation and virtual-endpoint interop; no hardware certification claimed',
          'compat.r3': 'Full 10.58 definitions: 4 messages / 104 parameters / 49 enums, activated by UseImpinj()',
          'compat.r4': '4 messages / 74 parameters, activated by UseZebra() on matching devices',
          'compat.r5k': 'Custom extensions',
          'compat.r5': 'Generate code directly from LTK XML definitions; register custom messages/parameters in the Codec Registry',
          'compat.mTitle': 'Migrating from LTK.NET',
          'compat.m1': '1.0.1 protocol surface matches official LTK.NET name-for-name and count-for-count (42 messages / 111 parameters / 42 enums / 14 choices)',
          'compat.m2': 'LLRPClient transactions, events, raw frames and custom message/parameter hooks all have equivalents',
          'compat.m3': 'Adds 1.1 / 2.0, a managed high-level SDK, a Rust field console and virtual readers',
          'compat.m4': 'MIT licensed on .NET 10; SDK, CLI and virtual device live in one open-source repo',
          'compat.note': 'This snapshot targets V3.0.1. Hardware evidence is limited to the recorded models, firmware and operations; the R420 sustained-load incident remains unresolved; 1.1 / 2.0 are validated only through virtual interoperability.',
          'compat.linkCompat': 'Compatibility matrix', 'compat.linkAcceptance': 'Hardware acceptance record',
          'docs.title': 'Documentation and resources',
          'docs.desc': 'Find the guide, sample or acceptance record for your task.',
          'docs.sdkTitle': 'SDK guide', 'docs.sdkDesc': 'Guided tutorial and examples for connecting, configuration, inventory and Tag Access.',
          'docs.apiTitle': 'V3 public API reference', 'docs.apiDesc': 'Complete declaration index of V3 public types and members.',
          'docs.cliTitle': 'CLI guide', 'docs.cliDesc': 'Using llrp.exe: connections, commands, Dashboard and diagnostics.',
          'more.vTitle': 'Virtual Reader', 'more.vDesc': 'Deterministic in-process and CLI virtual reader for testing without hardware.',
          'more.dDesc': 'Windows desktop reference sample with finite inventory and task protection.',
          'more.cTitle': 'Compatibility matrix', 'more.cDesc': 'Supported versions, protocol coverage and hardware acceptance scope.',
          'faq.title': 'FAQ',
          'faq.q1': 'Can I try it without hardware?',
          'faq.a1': 'Yes. Run <code>.\\llrp.exe --sim</code> for the built-in simulated reader, press F2 for the Dashboard and open <code>/diagnostics</code> for frame decoding. SDK tests can use the virtual reader in LlrpDevice.Virtual.Hosting.',
          'faq.q2': 'Which readers and protocol versions are supported?',
          'faq.a2': 'LLRP 1.0.1 / 1.1 / 2.0. Version 1.0.1 has read-only hardware evidence on Impinj R420 and Zebra FX9600; 1.1 / 2.0 are verified through virtual-endpoint interoperability.',
          'faq.q3': 'How does it relate to LTK.NET?',
          'faq.a3': 'LLRPCSharp is a modern .NET alternative with generated 1.0.1 and Impinj 10.58 definitions, transaction, event and extension hooks, and a managed SDK. It is not a binary- or source-compatible drop-in for LTK.NET; rebuild, adapt APIs and verify device behavior.',
          'faq.q4': 'Which tag operations are supported?',
          'faq.a4': 'Standard C1G2 read, write, lock, kill, block erase and operation sequences are implemented. Actual support depends on the tag and reader. General physical writes and locks are outside the 3.0.1 patch acceptance scope; verify targets and outcomes before retrying mutations.',
          'faq.q5': 'What is the license?',
          'faq.a5': 'MIT. The SDK, CLI and virtual device are in one open-source repository.',
          'footer.privacy': 'Privacy Policy', 'footer.snapshot': '3.0.1 documentation snapshot', 'footer.docs': 'Docs Source', 'footer.releases': 'Releases', 'common.copy': 'Copy',
          'download.title': "Downloads and versions",
          'download.desc': "Once 3.0.1 assets are available, upgrade SDK and extensions at matching versions; replace the TUI and C# CLI as separate complete directories. Use 3.0.0 before publication.",
          'download.sdk': "NuGet packages · 3.0.1",
          'download.tui': "Rust Reader Console · Windows x64",
          'download.csharp': "C# CLI · multi-platform",
          'download.resources': "Documentation and migration",
          'download.docs': "Documentation ZIP",
          'download.notes': "Release and upgrade notes",
          'download.previous': "Previous version 3.0.0",
          'download.migrate': "V2 → V3 migration guide",
          'download.v2': "V2 historical documentation",
          'download.sha': "SHA-256 checksum",
          'download.csGuide': "C# CLI guide",
          'download.demo': "WinForms / Console source samples",
          'download.all': "All release assets",
          'meta.sdk': 'NuGet · LlrpSdk', 'meta.cli': 'Windows x64 · host/ bundled'
        }
      };

      function showToast(msg) {
        const el = document.getElementById('toast');
        el.textContent = msg;
        el.classList.remove('opacity-0', 'translate-y-2');
        el.classList.add('opacity-100', 'translate-y-0');
        clearTimeout(showToast._t);
        showToast._t = setTimeout(() => {
          el.classList.add('opacity-0', 'translate-y-2');
          el.classList.remove('opacity-100', 'translate-y-0');
        }, 1500);
      }

      function flashButtonCopied(btn) {
        const copyIco = btn.querySelector('.copy-ico');
        const checkIco = btn.querySelector('.check-ico');
        if (!copyIco || !checkIco) return;
        copyIco.classList.add('hidden');
        checkIco.classList.remove('hidden');
        clearTimeout(btn._t);
        btn._t = setTimeout(() => {
          copyIco.classList.remove('hidden');
          checkIco.classList.add('hidden');
        }, 1500);
      }

      function copyText(str, btn) {
        const msg = state.lang === 'zh' ? '已复制到剪贴板' : 'Copied to clipboard';
        const onSuccess = () => {
          showToast(msg);
          if (btn) flashButtonCopied(btn);
        };
        if (navigator.clipboard && navigator.clipboard.writeText) {
          navigator.clipboard.writeText(str).then(onSuccess).catch(() => fallbackCopy(str, onSuccess));
        } else {
          fallbackCopy(str, onSuccess);
        }
      }

      function fallbackCopy(str, onSuccess) {
        const ta = document.createElement('textarea');
        ta.value = str;
        ta.style.position = 'fixed';
        ta.style.opacity = '0';
        document.body.appendChild(ta);
        ta.select();
        try { document.execCommand('copy'); onSuccess(); } catch (e) {}
        document.body.removeChild(ta);
      }

      function updateTabMeta() {
        const dict = i18n[state.lang];
        document.getElementById('tabMeta').textContent = state.mainTab === 'sdk' ? dict['meta.sdk'] : dict['meta.cli'];
      }

      function setMainTab(tab) {
        state.mainTab = tab;
        document.getElementById('panelSdk').classList.toggle('hidden', tab !== 'sdk');
        document.getElementById('panelCli').classList.toggle('hidden', tab !== 'cli');
        document.querySelectorAll('[data-main-tab]').forEach(btn => {
          btn.setAttribute('aria-selected', btn.dataset.mainTab === tab ? 'true' : 'false');
        });
        updateTabMeta();
      }

      function updateCodeOutput() {
        const dict = i18n[state.lang];
        const output = document.getElementById('sdkCodeOutput');
        if (output) output.textContent = dict['out.' + state.sdkCode] || '';
      }

      function renderSdkCode() {
        const raw = sdkSnippets[state.sdkCode];
        const el = document.getElementById('sdkCodeEl');
        el.dataset.raw = raw;
        const lines = raw.split('\n');
        el.innerHTML = lines.map((line, i) => `
          <div class="code-line">
            <span class="code-ln">${i + 1}</span>
            <span class="whitespace-pre">${highlightLine(line) || '&nbsp;'}</span>
          </div>
        `).join('');
        document.getElementById('codeFileLabel').textContent = fileLabels[state.sdkCode] || 'Program.cs';
        document.querySelectorAll('[data-sdk-code]').forEach(btn => {
          btn.setAttribute('aria-selected', btn.dataset.sdkCode === state.sdkCode ? 'true' : 'false');
        });
        updateCodeOutput();
      }

      function renderLang() {
        const dict = i18n[state.lang];
        document.documentElement.lang = state.lang === 'zh' ? 'zh-CN' : 'en';
        document.title = state.lang === 'zh' ? 'LLRPCSharp — .NET 10 RFID LLRP 通信库' : 'LLRPCSharp — .NET 10 RFID LLRP Library';
        const meta = document.querySelector('meta[name="description"]');
        if (meta && dict['meta.description']) meta.setAttribute('content', dict['meta.description']);
        document.getElementById('langLabel').textContent = state.lang === 'zh' ? 'English' : '中文';
        document.querySelectorAll('[data-i18n]').forEach(el => {
          const k = el.getAttribute('data-i18n');
          if (dict[k] !== undefined) el.innerHTML = dict[k];
        });
        document.querySelectorAll('[data-i18n-alt]').forEach(el => {
          const k = el.getAttribute('data-i18n-alt');
          if (dict[k] !== undefined) el.setAttribute('alt', dict[k]);
        });
        document.querySelectorAll('[data-i18n-aria]').forEach(el => {
          const k = el.getAttribute('data-i18n-aria');
          if (dict[k] !== undefined) el.setAttribute('aria-label', dict[k]);
        });
        updateTabMeta();
        updateCodeOutput();
      }

      document.getElementById('langBtn').addEventListener('click', () => {
        state.lang = state.lang === 'zh' ? 'en' : 'zh';
        try { window.localStorage.setItem('llrpDocsLang', state.lang); } catch (e) {}
        try {
          const url = new URL(window.location.href);
          if (state.lang === 'en') url.searchParams.set('lang', 'en');
          else url.searchParams.delete('lang');
          window.history.replaceState(null, '', url.toString());
        } catch (e) {}
        renderLang();
      });

      document.querySelectorAll('[data-main-tab]').forEach(btn => {
        btn.addEventListener('click', () => setMainTab(btn.dataset.mainTab));
      });

      document.querySelectorAll('[data-jump-tab]').forEach(btn => {
        btn.addEventListener('click', () => {
          setMainTab(btn.dataset.jumpTab);
          document.getElementById('showcase').scrollIntoView({ behavior: 'smooth' });
        });
      });

      document.querySelectorAll('[data-sdk-code]').forEach(btn => {
        btn.addEventListener('click', () => {
          state.sdkCode = btn.dataset.sdkCode;
          renderSdkCode();
        });
      });

      document.getElementById('copyInstallBtn').addEventListener('click', function () {
        copyText(document.getElementById('installCmd').textContent, this);
      });
      const quickCopy = document.getElementById('copyQuickInstallBtn');
      if (quickCopy) {
        quickCopy.addEventListener('click', function () {
          copyText(document.getElementById('installCmd').textContent, this);
        });
      }
      document.getElementById('copySdkCodeBtn').addEventListener('click', function () {
        copyText(document.getElementById('sdkCodeEl').dataset.raw, this);
      });

      setMainTab('sdk');
      renderSdkCode();
      renderLang();
    })();
