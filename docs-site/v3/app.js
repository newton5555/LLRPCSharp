(function () {
      const state = {
        lang: 'zh',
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
          'nav.docs': '文档', 'nav.releases': '下载',
          'hero.title': 'LLRPCSharp <span class="text-slate-500 font-medium">/</span> <span class="text-cyan-300">.NET RFID 通信库</span>',
          'hero.desc': '用 C# 连接读写器、盘点、改配置、读写标签，附带开箱即用的现场调试终端。',
          'hero.ctaStart': '快速开始', 'hero.ctaDl': '下载发布包',
          'ph.heroTitle': '主视觉图片占位', 'ph.heroDesc': '可替换为实机盘点界面、WinForms 截图或架构示意图',
          'ph.cliTitle': 'Rust CLI 界面截图占位', 'ph.cliDesc': '建议放 F2 盘点仪表盘（跟踪至多 10,000 EPC）或 /diagnostics 报文解码界面的高清截图',
          'tabs.sdk': 'LlrpSdk（.NET SDK）', 'tabs.cli': 'llrp.exe（读写器 CLI）',
          'sdk.desc': '面向现代 .NET 的托管 RFID 读写器 API，封装连接生命周期、能力发现、配置意图、流式盘存与标准 C1G2 标签访问。',
          'sdk.cap1': '连接 / Keepalive', 'sdk.cap2': '流式盘存', 'sdk.cap3': 'C1G2 读写/锁/灭活', 'sdk.cap4': 'GPI / 天线事件',
          'sdk.f1': 'LlrpReader 统一封装连接、Keepalive、流式盘存与 C1G2 标签操作；LLRP 1.0.1 / 1.1 / 2.0 差异收敛在适配器后，业务不碰版本生成类型。',
          'sdk.f2': '托管模式默认保留外部任务（PreserveForeign）且重连不重放写操作；专家模式可通过 RoSpecs、AccessSpecs 与 Protocol 直发协议。',
          'sdk.f3': '可选安装 Impinj / Zebra 扩展包，仅在设备身份匹配时自动激活并注入强类型设置与报告字段，核心 SDK 保持无厂商耦合。',
          'sdk.f4': '底层由 LlrpNet.Core 与 LlrpNet.Protocol 驱动，提供 TCP 分帧、事务超时、原始帧观测与完整编解码，可替代传统 LTK.NET。',
          'sdk.btnGuide': 'SDK 完整指南', 'sdk.btnApi': 'API 声明',
          'sdk.tInv': '盘点', 'sdk.tCfg': '改配置', 'sdk.tTag': '读标签', 'sdk.tExt': '厂商扩展',
          'cli.title': 'Rust 读写器终端（llrp.exe）',
          'cli.desc': '开箱即用的现场调试终端，内置 .NET Host 无需额外安装环境。解压后保留同级 <code>host/</code> 目录，支持先用 <code>--sim</code> 模拟演练再连真机。',
          'cli.k1': '盘点仪表盘（跟踪至多 10,000 EPC）', 'cli.k2': 'SDK 模式抓包、过滤与帧解码', 'cli.k3': '双语交互界面',
          'cli.btnDl': '下载 Windows x64 ZIP', 'cli.btnGuide': 'CLI 使用手册',
          'more.vTitle': '虚拟读写器', 'more.vDesc': '无硬件联调与自动化测试，支持进程内托管与命令行启动。',
          'more.dDesc': 'Windows 桌面参考源码，演示参数盘点与任务冲突保护。',
          'more.cTitle': '兼容性与实机记录', 'more.cDesc': 'Impinj R420、Zebra FX9600 只读实机证据，以及 LLRP 1.1 / 2.0 虚拟验证范围。',
          'footer.docs': '文档源码', 'footer.releases': '发布页', 'common.copy': '复制',
          'meta.sdk': 'NuGet · LlrpSdk', 'meta.cli': 'Windows x64 · host/ bundled'
        },
        en: {
          'nav.docs': 'Docs', 'nav.releases': 'Downloads',
          'hero.title': 'LLRPCSharp <span class="text-slate-500 font-medium">/</span> <span class="text-cyan-300">.NET RFID Library</span>',
          'hero.desc': 'Connect, configure, run inventory, and access RFID tags from C#, paired with a self-contained field console.',
          'hero.ctaStart': 'Quick Start', 'hero.ctaDl': 'Releases',
          'ph.heroTitle': 'Hero Visual Placeholder', 'ph.heroDesc': 'Suggested: live inventory screenshot, WinForms UI, or architecture graphic',
          'ph.cliTitle': 'Rust CLI Screenshot Placeholder', 'ph.cliDesc': 'Suggested: F2 live dashboard or /diagnostics decoded frame view',
          'tabs.sdk': 'LlrpSdk (.NET SDK)', 'tabs.cli': 'llrp.exe (Reader CLI)',
          'sdk.desc': 'Managed .NET RFID reader API covering connection lifecycle, capabilities, configuration intent, streamed inventory, and standard C1G2 Tag Access.',
          'sdk.cap1': 'Session / Keepalive', 'sdk.cap2': 'Streamed Inventory', 'sdk.cap3': 'C1G2 Read/Write/Lock/Kill', 'sdk.cap4': 'GPI / Antenna Events',
          'sdk.f1': 'LlrpReader handles sessions, keepalive, streamed inventory, and C1G2 Tag Access behind version-neutral models for LLRP 1.0.1 / 1.1 / 2.0.',
          'sdk.f2': 'Managed plane preserves foreign tasks (PreserveForeign) and never replays writes on reconnect; expert plane exposes RoSpecs, AccessSpecs, and Protocol.',
          'sdk.f3': 'Optional Impinj and Zebra packages activate only on matching reader identity, adding typed settings and report fields without coupling the core SDK.',
          'sdk.f4': 'Powered by LlrpNet.Core and LlrpNet.Protocol for TCP framing, transactions, frame inspection, and generated wire codecs as a modern LTK.NET replacement.',
          'sdk.btnGuide': 'SDK Guide', 'sdk.btnApi': 'API Index',
          'sdk.tInv': 'Inventory', 'sdk.tCfg': 'Config', 'sdk.tTag': 'Read Tag', 'sdk.tExt': 'Extensions',
          'cli.title': 'Rust Reader Console (llrp.exe)',
          'cli.desc': 'Self-contained field console for Windows x64 with a bundled .NET Host. Keep <code>host/</code> next to <code>llrp.exe</code> and start with <code>--sim</code>.',
          'cli.k1': 'Live dashboard (up to 10,000 EPCs)', 'cli.k2': 'SDK wire capture, filter & decode', 'cli.k3': 'ZH / EN UI',
          'cli.btnDl': 'Download Win x64 ZIP', 'cli.btnGuide': 'CLI Guide',
          'more.vTitle': 'Virtual Reader', 'more.vDesc': 'Deterministic in-process and CLI virtual reader for testing without hardware.',
          'more.dDesc': 'Windows desktop reference sample with finite inventory and task protection.',
          'more.cTitle': 'Compatibility & Evidence', 'more.cDesc': 'Impinj R420 & Zebra FX9600 read-only evidence plus LLRP 1.1 / 2.0 virtual scope.',
          'footer.docs': 'Docs Source', 'footer.releases': 'Releases', 'common.copy': 'Copy',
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
      }

      function renderLang() {
        document.documentElement.lang = state.lang === 'zh' ? 'zh-CN' : 'en';
        document.title = state.lang === 'zh' ? 'LLRPCSharp — .NET 10 RFID LLRP 通信库' : 'LLRPCSharp — .NET 10 RFID LLRP Library';
        document.getElementById('langLabel').textContent = state.lang === 'zh' ? 'English' : '中文';
        const dict = i18n[state.lang];
        document.querySelectorAll('[data-i18n]').forEach(el => {
          const k = el.getAttribute('data-i18n');
          if (dict[k] !== undefined) el.innerHTML = dict[k];
        });
        updateTabMeta();
      }

      document.getElementById('langBtn').addEventListener('click', () => {
        state.lang = state.lang === 'zh' ? 'en' : 'zh';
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
      document.getElementById('copySdkCodeBtn').addEventListener('click', function () {
        copyText(document.getElementById('sdkCodeEl').dataset.raw, this);
      });

      setMainTab('sdk');
      renderSdkCode();
      renderLang();
    })();
