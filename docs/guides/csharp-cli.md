# C# CLI (`LlrpCli`, V3)

The C# command-line client is a separate executable from the Rust [Reader Console](reader-console.md). It is useful for command-line and scripted reader operations. It is not the virtual-device server.

## Downloads

The following self-contained client archives target the [V3.0.1 release](https://github.com/newton5555/LLRPCSharp/releases/tag/v3.0.1). Use them once published; the [V3.0.0 release](https://github.com/newton5555/LLRPCSharp/releases/tag/v3.0.0) remains the preceding published baseline:

| Platform | Archive |
|---|---|
| Windows x64 | [ZIP](https://github.com/newton5555/LLRPCSharp/releases/download/v3.0.1/LlrpCli-v3.0.1-win-x64.zip) |
| Linux x64 | [ZIP](https://github.com/newton5555/LLRPCSharp/releases/download/v3.0.1/LlrpCli-v3.0.1-linux-x64.zip) |
| macOS Intel x64 | [ZIP](https://github.com/newton5555/LLRPCSharp/releases/download/v3.0.1/LlrpCli-v3.0.1-osx-x64.zip) |
| macOS ARM64 | [ZIP](https://github.com/newton5555/LLRPCSharp/releases/download/v3.0.1/LlrpCli-v3.0.1-osx-arm64.zip) |

Extract the entire archive to a new directory and retain its runtime files without mixing versions. Keep the old directory for rollback. From the extracted directory, inspect the version (expected `3.0.1` for the new archive) and command help before running operations. See the [patch upgrade notes](../releases/v3.0.1.md#upgrade-from-300).

```powershell
.\LlrpCli.exe --version
.\LlrpCli.exe --help
```

```sh
./LlrpCli --version
./LlrpCli --help
```

## Choose an operation

The C# client exposes `status`, `caps`, `inventory` and resource/tag operations for online use; `inspect`, `decode`, `validate` and `encode` are offline protocol tools. Start by inspecting `status --help` and `caps --help` (append these arguments to the extracted executable). The status command connects, reports negotiated identity and version, and disconnects. Inventory and mutations require independent review of resource ownership. Command-specific help is the authoritative list of parameters and version/vendor options; do not assume Rust TUI interaction or option syntax applies.

Use a dedicated test reader and confirm operation-specific help before issuing commands that change device state. The Rust TUI is distributed separately as Windows x64 only, with a bundled Host. For a TCP test endpoint use the [Virtual Device SDK and CLI](virtual-device-cli.md). For protocol and hardware limits see the [compatibility matrix](compatibility.md).
