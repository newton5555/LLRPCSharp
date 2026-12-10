param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [string]$RepositoryRoot = (Join-Path $PSScriptRoot '..')
)
$ErrorActionPreference = 'Stop'
# Stable versions and explicitly supported preview/rc labels only.
if ($Tag -cnotmatch '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-(preview|rc)\.[1-9][0-9]*)?$') {
    throw "Invalid release tag '$Tag'. Expected vMAJOR.MINOR.PATCH or a -preview.N/-rc.N suffix."
}
$version = $Tag.Substring(1)
$root = (Resolve-Path $RepositoryRoot).Path
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
$versions = @($props.SelectNodes('/Project/PropertyGroup/Version'))
if ($versions.Count -ne 1 -or $versions[0].InnerText -cne $version) {
    throw "Tag '$Tag' does not match the single Version in Directory.Build.props."
}
$doc = "docs/releases/$Tag.md"
if (!(Test-Path -LiteralPath (Join-Path $root $doc) -PathType Leaf)) {
    throw "Missing release notes: $doc"
}
[pscustomobject]@{
    Tag = $Tag
    Version = $version
    ReleaseDoc = $doc
    Prerelease = $version.Contains('-')
}
