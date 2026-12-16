param(
    [string]$InputDirectory = '',
    [string]$OutputPath = '',
    [string]$PackageName = 'LLRPCSharp.ReaderConsole',
    [string]$Publisher = 'CN=LLRPCSharp',
    [string]$PublisherDisplayName = 'LLRPCSharp',
    [string]$DisplayName = 'LLRP TUI',
    [string]$Version = '',
    [string]$MakeAppx = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $InputDirectory) {
    $InputDirectory = Join-Path $root 'artifacts\llrp-tui\win-x64'
}
$InputDirectory = [IO.Path]::GetFullPath($InputDirectory)
if (-not (Test-Path -LiteralPath $InputDirectory -PathType Container)) {
    throw "Missing self-contained publish directory: $InputDirectory. Run tools/Publish-InlineTui.ps1 without -FrameworkDependent first."
}
if (-not $Version) {
    [xml]$props = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
    $versions = @($props.SelectNodes('/Project/PropertyGroup/Version'))
    if ($versions.Count -ne 1) { throw 'Expected a single Version in Directory.Build.props.' }
    $baseVersion = $versions[0].InnerText
    if ($baseVersion -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$') {
        throw "Version '$baseVersion' is not a stable MAJOR.MINOR.PATCH version. Pass -Version as four numeric parts."
    }
    $Version = "$baseVersion.0"
}
if ($Version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$') {
    throw "MSIX Version must have four numeric parts, for example 3.0.0.0 (got '$Version')."
}
if (-not $OutputPath) {
    $OutputPath = Join-Path $root "artifacts\msix\LlrpTui-$Version-x64.msix"
}
$OutputPath = [IO.Path]::GetFullPath($OutputPath)
$outputDir = Split-Path $OutputPath -Parent
New-Item -ItemType Directory -Path $outputDir -Force | Out-Null

$required = @('llrp.exe', 'host\LlrpCli.Host.exe', 'host\coreclr.dll')
foreach ($relative in $required) {
    if (-not (Test-Path -LiteralPath (Join-Path $InputDirectory $relative) -PathType Leaf)) {
        throw "Missing $relative in $InputDirectory. The MSIX package requires a self-contained Host publish."
    }
}

if ($MakeAppx) {
    $makeAppxPath = [IO.Path]::GetFullPath($MakeAppx)
} else {
    $makeAppxPath = $null
    $kitsBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (Test-Path -LiteralPath $kitsBin -PathType Container) {
        $candidates = Get-ChildItem -LiteralPath $kitsBin -Directory |
            Sort-Object { try { [version]$_.Name } catch { [version]'0.0' } } -Descending |
            ForEach-Object { Join-Path $_.FullName 'x64\makeappx.exe' } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Leaf }
        $makeAppxPath = $candidates | Select-Object -First 1
    }
}
if (-not $makeAppxPath -or -not (Test-Path -LiteralPath $makeAppxPath -PathType Leaf)) {
    throw 'makeappx.exe not found. Install the Windows 10/11 SDK or pass -MakeAppx <path>.'
}

$stage = Join-Path $outputDir ('.msix-stage-' + [guid]::NewGuid().ToString('N'))
$tempOutput = Join-Path $outputDir ('.llrp-tui-' + [guid]::NewGuid().ToString('N') + '.msix')
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    Copy-Item -Path (Join-Path $InputDirectory '*') -Destination $stage -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $root 'packaging\msix\Assets') -Destination (Join-Path $stage 'Assets') -Recurse -Force

    [xml]$manifest = Get-Content -LiteralPath (Join-Path $root 'packaging\msix\Package.appxmanifest') -Raw
    $ns = New-Object System.Xml.XmlNamespaceManager($manifest.NameTable)
    $ns.AddNamespace('f', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
    $ns.AddNamespace('uap', 'http://schemas.microsoft.com/appx/manifest/uap/windows10')
    $identity = $manifest.SelectSingleNode('/f:Package/f:Identity', $ns)
    $properties = $manifest.SelectSingleNode('/f:Package/f:Properties', $ns)
    $visual = $manifest.SelectSingleNode('/f:Package/f:Applications/f:Application/uap:VisualElements', $ns)
    if (-not $identity -or -not $properties -or -not $visual) {
        throw 'Package.appxmanifest is missing Identity, Properties or VisualElements.'
    }
    $identity.SetAttribute('Name', $PackageName)
    $identity.SetAttribute('Publisher', $Publisher)
    $identity.SetAttribute('Version', $Version)
    $properties.SelectSingleNode('f:DisplayName', $ns).InnerText = $DisplayName
    $properties.SelectSingleNode('f:PublisherDisplayName', $ns).InnerText = $PublisherDisplayName
    $visual.SetAttribute('DisplayName', $DisplayName)

    $settings = New-Object System.Xml.XmlWriterSettings
    $settings.Encoding = New-Object System.Text.UTF8Encoding($false)
    $settings.Indent = $true
    $writer = [System.Xml.XmlWriter]::Create((Join-Path $stage 'AppxManifest.xml'), $settings)
    try { $manifest.Save($writer) } finally { $writer.Dispose() }

    & $makeAppxPath pack /d $stage /p $tempOutput /o
    if ($LASTEXITCODE -ne 0) { throw 'MakeAppx failed' }
    Move-Item -LiteralPath $tempOutput -Destination $OutputPath -Force
    $size = (Get-Item -LiteralPath $OutputPath).Length
    Write-Output "PACKAGED: $OutputPath"
    Write-Output "VERSION: $Version"
    Write-Output "SELF_CONTAINED: True"
    Write-Output "BYTES: $size"
}
finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
    if (Test-Path -LiteralPath $tempOutput) { Remove-Item -LiteralPath $tempOutput -Force }
}
