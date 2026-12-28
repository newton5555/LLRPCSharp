# Reader CLI (`llrp`, V3)

Reader Console is the Rust-based reader command-line interface for LLRPCSharp V3. The currently distributed Rust CLI package is Windows x64 only; Linux and macOS are not qualified for this CLI. The Console and its .NET Host are distributed together, not as a NuGet package. For the separate C# client distributed on Windows, Linux and macOS, see [C# CLI](csharp-cli.md).

## Start the console

For this 3.0.1 snapshot, download **LlrpTui-v3.0.1-win-x64.zip** from the [3.0.1 release](https://github.com/newton5555/LLRPCSharp/releases/tag/v3.0.1) once available. Until then use the [previous published 3.0.0 assets](https://github.com/newton5555/LLRPCSharp/releases/tag/v3.0.0). Verify the ZIP against its accompanying SHA-256 file. Extract the whole archive to a new directory; keep the `host/` directory next to `llrp.exe`. The self-contained package does not require a separate .NET installation. Do not replace only the launcher or mix Host versions. Keep the old directory for rollback; your saved language preference needs no manual migration. See [patch upgrade notes](../releases/v3.0.1.md#upgrade-from-300).

~~~powershell
.\llrp.exe --sim
.\llrp.exe --sdk --lang zh-CN
~~~

SIM is useful for testing navigation and reports without touching a reader. SDK mode is disconnected at startup. In SDK mode:

~~~text
reader connect 192.0.2.10 5084
reader status
rospec list
inventory start
inventory stop
reader disconnect
~~~

Use your dedicated test reader's real address instead of the example address. Inventory start can offer a review if the default ROSpec/AccessSpec IDs conflict. Cancel if the task is not yours or the proposed removal is not intended. To inspect an existing running ROSpec use the corresponding attach operation, which observes without stopping the reader task. Explicit reconnect opens a fresh connection. If the peer drops the connection during version negotiation, it can try once more. It does not restart inventory or replay writes.

## Safe operation

A successful connection is not proof that resources belong to the application. Inspect ROSpec/AccessSpec definitions before confirming takeover. The default managed policy preserves foreign resources. A timeout or disconnection may leave device-side changes; reconnect and inspect rather than blindly repeating a mutation. SIM is a local UI rehearsal, not a TCP virtual-reader certification. For TCP tests use the [Virtual Device SDK and CLI](virtual-device-cli.md).

## Inventory and diagnostics

- **F2** opens Dashboard. **Tab** opens Tags there, with a filtered view of tracked EPCs (up to 10,000). The inline sample and /tags picker are smaller. Copy formats include TSV, CSV, HTML and Markdown when available. Untracked EPCs cannot be reconstructed from the view.
- **Ctrl+P** lists commands and **F1** shows keyboard shortcuts. **F4** opens recent results or prepares a field draft. A draft does not send a request until submitted.
- **/diagnostics** opens the real SDK-mode wire viewer. Press **c** to start/stop local capture. Esc leaves the view but does not stop capture. Use **/** for filters (for example, rx type=61 or id=5), Enter for header/hex, **t** for decoded fields, **l** for matching request/response candidates and **x** to clear retained data.
- Capture is bounded and off by default. Capture evictions and SDK report loss are separate counts. Frames may contain tag payloads or credentials. There is no built-in PCAPNG export.
- Use **/language zh-CN** or **/language en-US** to save a preference; --lang overrides one launch. Command tokens and literal protocol values remain unchanged. Some raw Host or third-party text stays in its original language.

See [platform and device compatibility](compatibility.md) and [diagnostics details](../agents/v3-tui-diagnostics.md). R420 real operation was checked; not all readers, firmwares and terminal environments are qualified.
