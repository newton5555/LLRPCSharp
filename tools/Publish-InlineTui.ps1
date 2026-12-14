param(
    [string]$RustRoot = 'F:\Tools\RustToolchain',
    [string]$VisualStudio = '',
    [string]$OutputDirectory = '',
    [string]$RuntimeFrameworkVersion = '',
    [switch]$FrameworkDependent,
    [switch]$UseEnvironmentRust,
    [switch]$Offline
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$defaultOutput = [IO.Path]::GetFullPath((Join-Path $root 'artifacts\llrp-tui\win-x64'))
if (-not $OutputDirectory) { $OutputDirectory = $defaultOutput }
$OutputDirectory = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($OutputDirectory))
if ($OutputDirectory -ne $defaultOutput -and (Test-Path -LiteralPath $OutputDirectory)) {
    throw "Output already exists: $OutputDirectory. Use a new output directory."
}
$parent = Split-Path $OutputDirectory -Parent
New-Item -ItemType Directory -Path $parent -Force | Out-Null
$stage = Join-Path $parent ('.staging-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
if (-not $UseEnvironmentRust) {
    $env:RUSTUP_HOME = Join-Path $RustRoot 'rustup'
    $env:CARGO_HOME = Join-Path $RustRoot 'cargo'
    $env:PATH = (Join-Path $env:CARGO_HOME 'bin') + ';' + $env:PATH
}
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
Use Ctrl+P to discover commands and F1 for keyboard shortcuts.
F2 opens the reader Dashboard. F3 expands an open block viewer.
With an empty prompt F4 opens the latest result. With a recognized parameter F4 prepares a draft.
F2 then Tab opens Tags. SDK mode can filter, sort and copy all tracked EPCs (up to 10,000).
Stopping retains the list until the next run or disconnect. /tags uses only the latest sample.
Use /language zh-CN or /language en-US to save a preference. --lang overrides it for one launch.
/diagnostics opens the event viewer. Press c to start or stop capture. Esc leaves it running.
Capture can include sensitive bytes. Press x to clear, / to filter, Enter for detail, t for fields.
Inventory takeover can remove listed resources. Review the full preview and cancel if unsure.
Candidate for physical-reader acceptance, not a production release.
Vendor-specific completion and PCAPNG integration are deferred.
"@ | Set-Content -LiteralPath (Join-Path $stage 'README.txt') -Encoding UTF8
    & (Join-Path $stage 'llrp.exe') --help
    if ($LASTEXITCODE -ne 0) { throw 'Launcher help failed' }
    $backup = $null
    if ($OutputDirectory -eq $defaultOutput -and [IO.Directory]::Exists($defaultOutput)) {
        $existing = Get-Item -LiteralPath $defaultOutput -Force
        if ($existing.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Cannot replace linked directory: $defaultOutput"
        }
        $backup = Join-Path $parent ('.previous-' + [guid]::NewGuid().ToString('N'))
        try {
            [IO.Directory]::Move($defaultOutput, $backup)
        } catch [IO.IOException] {
            throw "Could not replace $defaultOutput. Close any llrp session using this folder and retry. $($_.Exception.Message)"
        }
    }
    try {
        [IO.Directory]::Move($stage, $OutputDirectory)
    } catch {
        if ($backup) { [IO.Directory]::Move($backup, $defaultOutput) }
        throw
    }
    if ($backup) {
        $resolved = (Resolve-Path -LiteralPath $backup).ProviderPath
        if ((Split-Path $resolved -Parent) -ne (Split-Path $defaultOutput -Parent) -or
            (Split-Path $resolved -Leaf) -notmatch '^\.previous-[0-9a-f]{32}$') {
            throw "Unexpected backup path: $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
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
