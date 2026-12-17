# Reader Console MSIX packaging

Self-contained Windows x64 MSIX payload for the Rust Reader Console (`llrp.exe`) and its bundled .NET Host (`host/`).

## Contents

- `Package.appxmanifest` - package identity, console subsystem, `llrp.exe` execution alias, `runFullTrust`, network capabilities.
- `Assets/` - Store and tile logos derived from `Assets/llrpcsharp-icon.png`.

## Build

From the repository root:

```powershell
./tools/Publish-InlineTui.ps1 -UseEnvironmentRust -OutputDirectory ./artifacts/llrp-tui/win-x64
./tools/Package-InlineTuiMsix.ps1
```

The default output is `artifacts/msix/LlrpTui-3.0.0.0-x64.msix`. The package script requires a self-contained Host publish (`host/coreclr.dll` must exist) and fails for `-FrameworkDependent` output. Version defaults to the four-part form of `Version` in `Directory.Build.props`. Before staging, it verifies `build-manifest.json` from `Publish-InlineTui.ps1`: the manifest version must match the first three MSIX version parts, every published file must match its recorded SHA-256, and extra or missing files, non-`win-x64` or non-self-contained input, and output paths inside the input directory are rejected. Republish instead of editing files in the publish directory.

Before Store submission, replace the placeholder identity values with the values shown in Partner Center **Product identity**:

```powershell
./tools/Package-InlineTuiMsix.ps1 `
  -PackageName '<Package/Identity/Name>' `
  -Publisher 'CN=<Publisher>' `
  -PublisherDisplayName '<Publisher display name>' `
  -Version 3.0.0.0
```

## Store notes

- Microsoft Store re-signs submitted MSIX packages; the local script produces an unsigned `.msix`. For local install testing, sign it with a development certificate whose subject matches `Publisher`.
- Minimum OS is Windows 10 1809 (`10.0.17763.0`), x64 only. ARM64 is not packaged yet; Windows 11 ARM64 can run the x64 package through emulation.
- The Store requires a privacy policy URL for Win32/Desktop Bridge apps: use the [published LLRP-TUI privacy policy](https://yankai0227.me/LLRPCSharp/privacy.html). It also requires screenshots, and the reserved app name. Certification testers have no LLRP reader, so describe `llrp.exe --sim` and disconnected SDK-mode startup in the submission notes.
- Keep `llrp.exe`, `host/`, and `licenses/` together; the launcher resolves `host\LlrpCli.Host.exe` relative to its own directory.
