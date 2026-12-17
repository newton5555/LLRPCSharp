param(
    [string]$RustRoot = '',
    [string]$VisualStudio = '',
    [switch]$UseEnvironmentRust,
    [switch]$Vendor
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if ($UseEnvironmentRust) {
    if (-not (Get-Command cargo -ErrorAction SilentlyContinue)) {
        throw 'cargo not found on PATH. Install Rust or pass -RustRoot <path>.'
    }
} elseif ($RustRoot) {
    if (-not (Test-Path -LiteralPath $RustRoot -PathType Container)) {
        throw "RustRoot not found: $RustRoot"
    }
    $env:RUSTUP_HOME = Join-Path $RustRoot 'rustup'
    $env:CARGO_HOME = Join-Path $RustRoot 'cargo'
    $env:PATH = (Join-Path $env:CARGO_HOME 'bin') + ';' + $env:PATH
} elseif (Get-Command cargo -ErrorAction SilentlyContinue) {
    # Use the Rust toolchain already available on PATH.
} elseif (Test-Path -LiteralPath 'F:\Tools\RustToolchain' -PathType Container) {
    $RustRoot = 'F:\Tools\RustToolchain'
    $env:RUSTUP_HOME = Join-Path $RustRoot 'rustup'
    $env:CARGO_HOME = Join-Path $RustRoot 'cargo'
    $env:PATH = (Join-Path $env:CARGO_HOME 'bin') + ';' + $env:PATH
} else {
    throw 'Rust toolchain not found. Add cargo to PATH, pass -UseEnvironmentRust, or pass -RustRoot <path>.'
}
$env:CARGO_HTTP_MULTIPLEXING = 'false'
$env:CARGO_HTTP_TIMEOUT = '120'
$env:CARGO_HTTP_LOW_SPEED_LIMIT = '1'
$env:CARGO_NET_RETRY = '2'
if (-not $VisualStudio) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path $vswhere) {
        $VisualStudio = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    }
}
if ($VisualStudio) {
    Import-Module (Join-Path $VisualStudio 'Common7\Tools\Microsoft.VisualStudio.DevShell.dll')
    Enter-VsDevShell -VsInstallPath $VisualStudio -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64'
}
Push-Location $root
try {
    dotnet build src/LlrpCli.Host/LlrpCli.Host.csproj --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Host build failed' }
    cargo test --manifest-path src/LlrpCli.Tui/Cargo.toml
    if ($LASTEXITCODE -ne 0) { throw 'TUI tests failed' }
    cargo test --no-default-features --manifest-path src/LlrpCli.Tui/Cargo.toml
    if ($LASTEXITCODE -ne 0) { throw 'Stock Ratatui tests failed' }
    cargo build --manifest-path src/LlrpCli.Tui/Cargo.toml
    if ($LASTEXITCODE -ne 0) { throw 'Default TUI build failed' }
    if ($Vendor) {
        cargo test --manifest-path src/LlrpCli.Tui/vendor/xai-ratatui-inline/Cargo.toml
        if ($LASTEXITCODE -ne 0) { throw 'Vendored renderer tests failed' }
    }
}
finally { Pop-Location }