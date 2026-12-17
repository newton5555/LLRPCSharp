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

function Assert-NoReparsePointInPath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $current = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Path))
    while ($current) {
        if ([IO.File]::Exists($current) -or [IO.Directory]::Exists($current)) {
            $item = Get-Item -LiteralPath $current -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Unsupported reparse point (junction or symlink) in path: $current"
            }
        }
        $parent = Split-Path $current -Parent
        if (-not $parent -or $parent -eq $current) { break }
        $current = $parent
    }
}

if (-not $InputDirectory) {
    $InputDirectory = Join-Path $root 'artifacts\llrp-tui\win-x64'
}
$InputDirectory = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($InputDirectory))
if (-not (Test-Path -LiteralPath $InputDirectory -PathType Container)) {
    throw "Missing self-contained publish directory: $InputDirectory. Run tools/Publish-InlineTui.ps1 without -FrameworkDependent first."
}
Assert-NoReparsePointInPath $InputDirectory

$manifestPath = Join-Path $InputDirectory 'build-manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
    throw "Missing build-manifest.json in $InputDirectory. Republish with tools/Publish-InlineTui.ps1 before packaging."
}
try {
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
} catch {
    throw "Invalid build-manifest.json in ${InputDirectory}: $($_.Exception.Message)"
}
if ($manifest.version -isnot [string] -or $manifest.version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$') {
    throw "build-manifest.json version must be MAJOR.MINOR.PATCH (got '$($manifest.version)')."
}
if ($manifest.commit -isnot [string] -or $manifest.commit -notmatch '^[0-9a-f]{40}$') {
    throw 'build-manifest.json commit must be a 40-character lowercase hexadecimal Git SHA.'
}
if ($null -eq $manifest.dirty -or $manifest.dirty -isnot [bool]) {
    throw 'build-manifest.json dirty must be true or false.'
}
if ($manifest.runtime -isnot [string] -or $manifest.runtime -cne 'win-x64') {
    throw "build-manifest.json runtime must be win-x64 (got '$($manifest.runtime)')."
}
if ($manifest.selfContained -isnot [bool] -or -not $manifest.selfContained) {
    throw 'build-manifest.json selfContained must be true for MSIX packaging.'
}
$manifestMap = @{}
foreach ($entry in @($manifest.files.PSObject.Properties)) {
    $relative = [string]$entry.Name
    if ([string]::IsNullOrWhiteSpace($relative) -or [IO.Path]::IsPathRooted($relative) -or
        $relative -match '\\' -or $relative -match '(^|/)\.\.(/|$)' -or $relative -eq 'build-manifest.json') {
        throw "Invalid manifest file path: '$relative'."
    }
    $expectedHash = [string]$entry.Value
    if ($expectedHash -notmatch '^[0-9a-f]{64}$') {
        throw "Invalid SHA-256 value for '$relative' in build-manifest.json."
    }
    if ($manifestMap.ContainsKey($relative)) {
        throw "Duplicate manifest entry: '$relative'."
    }
    $manifestMap[$relative] = $expectedHash
}
if ($manifestMap.Count -eq 0) {
    throw 'build-manifest.json files is empty.'
}
foreach ($required in @('llrp.exe', 'host/LlrpCli.Host.exe', 'host/coreclr.dll')) {
    if (-not $manifestMap.ContainsKey($required)) {
        throw "build-manifest.json does not list required file $required."
    }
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
$versionBase = ($Version.Split('.')[0..2] -join '.')
if ($versionBase -cne $manifest.version) {
    throw "MSIX version $Version does not match build-manifest.json version $($manifest.version). Rebuild the publish directory or pass a matching -Version."
}

if (-not $OutputPath) {
    $OutputPath = Join-Path $root "artifacts\msix\LlrpTui-$Version-x64.msix"
}
$OutputPath = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($OutputPath))
if ([IO.Directory]::Exists($OutputPath)) {
    throw "Output path is a directory: $OutputPath"
}
if ($OutputPath.Equals($InputDirectory, [StringComparison]::OrdinalIgnoreCase) -or
    $OutputPath.StartsWith($InputDirectory + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Output path must not be inside the input publish directory: $OutputPath"
}
$outputDir = Split-Path $OutputPath -Parent
if ([IO.File]::Exists($outputDir)) {
    throw "Output directory path is a file: $outputDir"
}
Assert-NoReparsePointInPath $outputDir
if ([IO.File]::Exists($OutputPath)) {
    $existingOutput = Get-Item -LiteralPath $OutputPath -Force
    if (($existingOutput.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "Output path must not be a reparse point: $OutputPath"
    }
}
New-Item -ItemType Directory -Path $outputDir -Force | Out-Null

$inputEntries = @(Get-ChildItem -LiteralPath $InputDirectory -Recurse -Force)
foreach ($entry in $inputEntries) {
    if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        $relativeEntry = [IO.Path]::GetRelativePath($InputDirectory, $entry.FullName).Replace('\', '/')
        throw "Unsupported reparse point in publish directory: $relativeEntry"
    }
}
$inputFiles = @($inputEntries | Where-Object { -not $_.PSIsContainer })
$listed = @{}
foreach ($file in $inputFiles) {
    $relative = [IO.Path]::GetRelativePath($InputDirectory, $file.FullName).Replace('\', '/')
    if ($relative -eq 'build-manifest.json') { continue }
    if (-not $manifestMap.ContainsKey($relative)) {
        throw "Unexpected file in publish directory not listed in build-manifest.json: $relative"
    }
    $listed[$relative] = $true
}
foreach ($relative in $manifestMap.Keys) {
    if (-not $listed.ContainsKey($relative)) {
        throw "Missing file listed in build-manifest.json: $relative"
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
    foreach ($file in $inputFiles) {
        $relative = [IO.Path]::GetRelativePath($InputDirectory, $file.FullName).Replace('\', '/')
        if ($relative -eq 'build-manifest.json') { continue }
        $destination = Join-Path $stage ($relative.Replace('/', '\'))
        $destinationParent = Split-Path $destination -Parent
        if (-not (Test-Path -LiteralPath $destinationParent -PathType Container)) {
            New-Item -ItemType Directory -Path $destinationParent -Force | Out-Null
        }
        Copy-Item -LiteralPath $file.FullName -Destination $destination
    }
    Copy-Item -LiteralPath (Join-Path $root 'packaging\msix\Assets') -Destination (Join-Path $stage 'Assets') -Recurse -Force

    [xml]$manifestXml = Get-Content -LiteralPath (Join-Path $root 'packaging\msix\Package.appxmanifest') -Raw
    $ns = New-Object System.Xml.XmlNamespaceManager($manifestXml.NameTable)
    $ns.AddNamespace('f', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
    $ns.AddNamespace('uap', 'http://schemas.microsoft.com/appx/manifest/uap/windows10')
    $identity = $manifestXml.SelectSingleNode('/f:Package/f:Identity', $ns)
    $properties = $manifestXml.SelectSingleNode('/f:Package/f:Properties', $ns)
    $visual = $manifestXml.SelectSingleNode('/f:Package/f:Applications/f:Application/uap:VisualElements', $ns)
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
    try { $manifestXml.Save($writer) } finally { $writer.Dispose() }

    foreach ($relative in $manifestMap.Keys) {
        $stagedPath = Join-Path $stage ($relative.Replace('/', '\'))
        if (-not (Test-Path -LiteralPath $stagedPath -PathType Leaf)) {
            throw "Missing file in staging directory: $relative"
        }
        $stagedHash = (Get-FileHash -LiteralPath $stagedPath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($stagedHash -cne $manifestMap[$relative]) {
            throw "Staged file hash mismatch for $relative. Republish the Reader Console instead of modifying the publish directory."
        }
    }
    $allowed = @{}
    foreach ($relative in $manifestMap.Keys) { $allowed[$relative] = $true }
    $allowed['AppxManifest.xml'] = $true
    foreach ($stagedFile in @(Get-ChildItem -LiteralPath $stage -Recurse -File -Force)) {
        $relative = [IO.Path]::GetRelativePath($stage, $stagedFile.FullName).Replace('\', '/')
        if ($relative.StartsWith('Assets/', [StringComparison]::OrdinalIgnoreCase)) { continue }
        if (-not $allowed.ContainsKey($relative)) {
            throw "Unexpected file in staging directory: $relative"
        }
    }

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
