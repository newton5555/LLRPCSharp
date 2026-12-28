# Developer Tools & Utility Scripts

V3.0.x 维护基线；当前源码面向 3.0.1。完整验收顺序见 [测试指南](../tests/README.md)。

本目录包含 `LLRPCSharp` 仓库的开发辅助工具、自动化脚本与测试验证小工具。

## 脚本与工具清单

| 文件 / 目录 | 类型 | 说明 | 常用命令 |
|---|---|---|---|
| `Generate-ProtocolCode.ps1` | PowerShell 脚本 | 自动化触发 `LlrpNet.ProtocolGenerator.Tool` 重新生成 LLRP 1.0.1/1.1/Impinj/2.0 的 `.g.cs` 协议代码；Impinj 生成资产写入独立的 `LlrpNet.Protocol.Impinj`。 | `./tools/Generate-ProtocolCode.ps1` |
| `Verify-SourceEncoding.ps1` | PowerShell 脚本 | 检查协议生成的 `.g.cs` 文件编码和换行，确保遵守仓库规范（UTF-8 无 BOM、CRLF）；CI 和 Release 会自动执行。 | `./tools/Verify-SourceEncoding.ps1` |
| `Publish-InlineTui.ps1` | PowerShell 脚本 | 构建 Windows x64 Rust Reader Console 与自包含 .NET Host，生成带 `build-manifest.json` 的发布目录；读取 Cargo 实际产出的可执行文件路径。 | `./tools/Publish-InlineTui.ps1 -UseEnvironmentRust -OutputDirectory <new-directory>` |
| `Package-InlineTuiMsix.ps1` | PowerShell 脚本 | 将自包含的 Windows x64 Reader Console 发布产物打包为 Microsoft Store 提交用 MSIX；校验发布清单、版本匹配与文件完整性；归属信息可通过参数覆盖。 | `./tools/Package-InlineTuiMsix.ps1` |
| `Test-InlineTui.ps1` | PowerShell 脚本 | 构建 Host 并运行 Rust TUI 默认与 no-default-features 测试；默认使用 PATH 中的 Rust，也可指定 `-RustRoot` 或 `-UseEnvironmentRust`。 | `./tools/Test-InlineTui.ps1` |
| `Test-NuGetConsumer.ps1` | PowerShell 脚本 | 使用本地 NuGet 包运行隔离消费者，验证虚拟 1.0.1/1.1/2.0 连接、盘点与资源清理。 | `./tools/Test-NuGetConsumer.ps1 -PackageDirectory <dir> -Version <exact-version>` |
| `LlrpSdk.LiveSmoke/` | 控制台工具 | 读写器实机/烟雾测试实用小工具，用于快速连接硬件并验证端到端盘点与事件流。 | `dotnet run --project tools/LlrpSdk.LiveSmoke` |

---

## 协议代码生成 (`Generate-ProtocolCode.ps1`) 详细用法

在仓库根目录下运行该脚本：

```powershell
# 1. 重新生成全部代码（LLRP 1.0.1、1.1 以及 Impinj 扩展）
./tools/Generate-ProtocolCode.ps1

# 2. 仅重新生成 LLRP 1.0.1 标准代码
./tools/Generate-ProtocolCode.ps1 -Target 1.0.1

# 3. 仅重新生成 LLRP 1.1 代码
./tools/Generate-ProtocolCode.ps1 -Target 1.1

# 4. 仅重新生成 Impinj 厂商扩展代码
./tools/Generate-ProtocolCode.ps1 -Target Impinj

# 5. 生成 LLRP 2.0 增量代码
./tools/Generate-ProtocolCode.ps1 -Target 2.0

# 6. 校验模式（仅检查生成的代码是否最新，不修改磁盘文件，适用于 CI）
./tools/Generate-ProtocolCode.ps1 -Verify
```

## NuGet consumer acceptance

After packing the four release packages into a local directory, run `./tools/Test-NuGetConsumer.ps1 -PackageDirectory ./artifacts/nupkgs -Version <exact-version>`. The script restores an isolated package-only consumer, runs all three protocol versions, and removes its temporary workspace on success. A failed run keeps the workspace for inspection; pass `-KeepWorkspace` to keep a successful workspace as well. Use `-DependencySource <local-cache-path>` for an offline dependency source. It never publishes packages or connects to hardware.

## Release reference validation

Run `./tools/Test-ReleaseVersion.ps1` and `./tools/Test-ReleaseRef.ps1` for the local release contracts. `./tools/Assert-ReleaseRef.ps1 -Tag v<version>` additionally requires the exact existing Git tag to resolve to the checked-out commit. Both the release preflight and publication job use this guard; no tag is created by the validation script.

## Windows Rust Reader Console packaging

`./tools/Publish-InlineTui.ps1 -UseEnvironmentRust -OutputDirectory <new-directory>` builds the Windows x64 Rust front end and self-contained Host using the environment Rust installation. The script reads the built `llrp-tui` executable path reported by Cargo, so a custom `CARGO_TARGET_DIR` is respected instead of reading a stale default target path. The output directory contains `build-manifest.json` with the package `version`, source `commit`, `dirty` working-tree flag, `runtime`, `selfContained` flag and SHA-256 hashes for every published file; `README.txt` carries the current version and matches the self-contained or framework-dependent mode. Pass `-RequireClean` to reject a dirty working tree before and after the build; the release workflow uses it for tagged builds, and a HEAD change during the build is always rejected. Keep the output together. The same package is tested by `Test-InlineTuiLanguagePty.py` and `Test-InlineTuiPackagePty.py`; see the [test guide](../tests/README.md) for the exact commands. Linux/macOS C# CLI archives are independent of this Rust package. Do not treat `LlrpSdk.LiveSmoke` as full hardware acceptance or publish from these local scripts.

`./tools/Test-InlineTui.ps1` builds the Host and runs both Rust test configurations. It uses `cargo` from `PATH` when available, falls back to `F:\Tools\RustToolchain` only when no `cargo` is on `PATH`, and accepts `-UseEnvironmentRust` or `-RustRoot <path>` explicitly.

### Microsoft Store MSIX packaging

`./tools/Package-InlineTuiMsix.ps1` packs the self-contained output of `Publish-InlineTui.ps1` into a Windows x64 `.msix` using `packaging/msix/Package.appxmanifest`, the Store assets under `packaging/msix/Assets/`, and the Windows SDK `makeappx.exe`. Before staging, it requires `build-manifest.json` and rejects a missing or malformed manifest, non-self-contained or non-`win-x64` output, a version mismatch between the manifest and the MSIX version, missing or unrelated extra files in the publish directory, reparse points (junctions/symlinks) in the input or output path, and an output path nested inside the input publish directory. Files are copied to a private staging directory first, then the staged payload is re-verified against the manifest hashes before `makeappx` runs, so the packed content matches the verified content. It produces an unsigned package that Microsoft Store re-signs; `-PackageName`, `-Publisher`, `-PublisherDisplayName`, and `-Version` override the Partner Center identity values. See [packaging/msix/README.md](../packaging/msix/README.md).

## Local output retention

Follow the [local artifact policy](../docs/agents/local-artifact-policy.md) for root `artifacts/` staging, evidence retention and safe cleanup. This convention does not change existing script output paths or release asset names. Root `Directory.Build.props` adds `artifacts/**` to `DefaultItemExcludes` so project-local temporary files are never included in default compile or content items.
