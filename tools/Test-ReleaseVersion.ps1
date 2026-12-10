$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ('llrp-release-version-test-' + [Guid]::NewGuid().ToString('N'))
$notes = Join-Path $root 'docs/releases'
New-Item -ItemType Directory -Path $notes -Force | Out-Null
$validator = Join-Path $PSScriptRoot 'Get-ReleaseVersion.ps1'
function Set-Fixture([string]$version, [bool]$withNotes = $true) {
    Set-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Value "<Project><PropertyGroup><Version>$version</Version></PropertyGroup></Project>"
    if ($withNotes) { Set-Content -LiteralPath (Join-Path $notes "v$version.md") -Value '# Fixture' }
}
function Assert-Rejected([string]$tag) {
    $rejected = $false
    try { $null = & $validator -Tag $tag -RepositoryRoot $root }
    catch { $rejected = $true }
    if (!$rejected) { throw "Unexpected acceptance: $tag" }
}
try {
    foreach ($version in @('2.0.6', '3.0.0-preview.1', '3.0.0-rc.2', '3.0.0')) {
        Set-Fixture $version
        $result = & $validator -Tag "v$version" -RepositoryRoot $root
        if ($result.Version -cne $version -or $result.Prerelease -ne $version.Contains('-') -or $result.ReleaseDoc -cne "docs/releases/v$version.md") {
            throw "Incorrect output for $version"
        }
    }
    foreach ($tag in @('3.0.0', 'v03.0.0', 'v3.0.0-preview.0', 'v3.0.0-preview.01', 'v3.0.0-PREVIEW.1', 'v3.0.0-beta.1', 'v3.0.0+build', 'v3.0.0/../x', 'v3.0.0-preview.1')) {
        Assert-Rejected $tag
    }
    Set-Fixture '3.0.0-preview.99' $false
    Assert-Rejected 'v3.0.0-preview.99'
    Write-Output 'Release version contract: 14/14 passed'
}
finally { Remove-Item -LiteralPath $root -Recurse -Force }
