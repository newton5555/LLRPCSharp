# C# CLI (`LlrpCli`, V3)

The C# command-line client is a separate executable from the Rust [Reader Console](reader-console.md). It is useful for command-line and scripted reader operations. It is not the virtual-device server.

## Downloads

The [V3.0.0 release](https://github.com/newton5555/LLRPCSharp/releases/tag/v3.0.0) provides self-contained client archives:

| Platform | Archive |
|---|---|
| Windows x64 | [ZIP](https://github.com/newton5555/LLRPCSharp/releases/download/v3.0.0/LlrpCli-v3.0.0-win-x64.zip) |
| Linux x64 | [ZIP](https://github.com/newton5555/LLRPCSharp/releases/download/v3.0.0/LlrpCli-v3.0.0-linux-x64.zip) |
| macOS Intel x64 | [ZIP](https://github.com/newton5555/LLRPCSharp/releases/download/v3.0.0/LlrpCli-v3.0.0-osx-x64.zip) |
| macOS ARM64 | [ZIP](https://github.com/newton5555/LLRPCSharp/releases/download/v3.0.0/LlrpCli-v3.0.0-osx-arm64.zip) |

Extract the entire archive and retain its runtime files. From the extracted directory, inspect the version and command help before running operations.

```powershell
.\LlrpCli.exe --version
.\LlrpCli.exe --help
```

```sh
./LlrpCli --version
./LlrpCli --help
```

Use a dedicated test reader and confirm operation-specific help before issuing commands that change device state. The Rust TUI is distributed separately as Windows x64 only, with a bundled Host. For a TCP test endpoint use the [Virtual Device SDK and CLI](virtual-device-cli.md). For protocol and hardware limits see the [compatibility matrix](compatibility.md).
