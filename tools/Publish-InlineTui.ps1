param(
    [string]$RustRoot = 'F:\Tools\RustToolchain',
    [string]$VisualStudio = '',
    [string]$OutputDirectory = '',
    [string]$RuntimeFrameworkVersion = '',
    [switch]$FrameworkDependent,
    [switch]$Offline
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $root ('artifacts\llrp-tui\win-x64-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) {
    throw "Output already exists: $OutputDirectory. Use a new output directory."
}
$parent = Split-Path $OutputDirectory -Parent
New-Item -ItemType Directory -Path $parent -Force | Out-Null
$stage = Join-Path $parent ('.staging-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
$env:RUSTUP_HOME = Join-Path $RustRoot 'rustup'
$env:CARGO_HOME = Join-Path $RustRoot 'cargo'
$env:PATH = (Join-Path $env:CARGO_HOME 'bin') + ';' + $env:PATH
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
    $cargoArgs = @('build','--release','--locked','--manifest-path','src/LlrpCli.Tui/Cargo.toml','--target','x86_64-pc-windows-msvc')
    if ($Offline) { $cargoArgs += '--offline' }
    & cargo @cargoArgs
    if ($LASTEXITCODE -ne 0) { throw 'Rust publish build failed' }
    $publishArgs = @('publish','src/LlrpCli.Host/LlrpCli.Host.csproj','-c','Release','-r','win-x64',
        '--self-contained',(-not $FrameworkDependent).ToString().ToLowerInvariant(),
        '-o',(Join-Path $stage 'host'),'-p:PublishTrimmed=false','-p:DebugType=None','-p:DebugSymbols=false','--nologo')
    if ($RuntimeFrameworkVersion) {
        $publishArgs += "-p:RuntimeFrameworkVersion=$RuntimeFrameworkVersion"
    }
    if ($Offline) {
        $publishArgs += '-p:RestoreIgnoreFailedSources=true'
        $publishArgs += '-p:NuGetAudit=false'
        # Restrict restore to the local package cache; don't change machine NuGet sources.
        $publishArgs += @('--source',(Join-Path $env:USERPROFILE '.nuget\packages'))
    }
    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) { throw 'Host publish failed' }
    $exe = Join-Path $root 'src\LlrpCli.Tui\target\x86_64-pc-windows-msvc\release\llrp-tui.exe'
    Copy-Item -LiteralPath $exe -Destination (Join-Path $stage 'llrp.exe')
    $hostExe = Join-Path $stage 'host\LlrpCli.Host.exe'
    if (-not (Test-Path $hostExe)) { throw 'Missing Host apphost' }
    if (-not $FrameworkDependent -and -not (Test-Path (Join-Path $stage 'host\coreclr.dll'))) {
        throw 'Missing self-contained .NET runtime'
    }
    Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $stage 'LICENSE')
    $licenses = Join-Path $stage 'licenses'
    New-Item -ItemType Directory -Path $licenses | Out-Null
    $ui = Join-Path $root 'src\LlrpCli.Tui'
    foreach ($dir in @('src\grok_ui','vendor\xai-ratatui-inline','vendor\xai-ratatui-textarea','vendor\nucleo-matcher')) {
        $name = Split-Path $dir -Leaf
        $dest = Join-Path $licenses $name
        New-Item -ItemType Directory -Path $dest | Out-Null
        Get-ChildItem (Join-Path $ui $dir) -File | Where-Object { $_.Name -match '^(LICENSE|NOTICE|THIRD-PARTY-NOTICES|NUCLEO-LICENSE|UPSTREAM.md)' } |
            Copy-Item -Destination $dest
    }
    @"
LLRPCSharp V3 TUI acceptance candidate
Run llrp.exe to start SDK mode. No device is connected automatically.
Run llrp.exe --sim for simulation.
Keep the host folder with the executable.
Use help or Ctrl+P to discover commands. F6 prepares a connection draft on the welcome screen.
F2 expands telemetry; F5 opens the temporary RFID sample monitor; F3 opens fullscreen block details.
F4 fills one recognized parameter; monitor tag actions prepare drafts only.
If default inventory resources conflict, inventory start previews the conflict; select Yes, continue and press Enter to apply the scoped takeover.
Candidate for physical-reader acceptance, not a production release.
Vendor-specific completion and PCAPNG integration are deferred.
"@ | Set-Content -LiteralPath (Join-Path $stage 'README.txt') -Encoding UTF8
    & (Join-Path $stage 'llrp.exe') --help
    if ($LASTEXITCODE -ne 0) { throw 'Launcher help failed' }
    if (Test-Path -LiteralPath $OutputDirectory) { throw 'Output appeared during publish' }
    Move-Item -LiteralPath $stage -Destination $OutputDirectory
    $bytes = (Get-ChildItem -LiteralPath $OutputDirectory -Recurse -File | Measure-Object Length -Sum).Sum
    Write-Output "PUBLISHED: $OutputDirectory"
    Write-Output "SELF_CONTAINED: $(-not $FrameworkDependent)"
    Write-Output "BYTES: $bytes"
}
finally {
    Pop-Location
    if (Test-Path -LiteralPath $stage) {
        # Only remove this invocation's newly created staging directory.
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}