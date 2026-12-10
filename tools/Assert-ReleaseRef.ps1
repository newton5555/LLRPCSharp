param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [string]$RepositoryRoot = (Join-Path $PSScriptRoot '..')
)
$ErrorActionPreference = 'Stop'
$release = & (Join-Path $PSScriptRoot 'Get-ReleaseVersion.ps1') -Tag $Tag -RepositoryRoot $RepositoryRoot
$root = (Resolve-Path $RepositoryRoot).Path

# Resolve the exact existing tag, including annotated tags, to a commit.
$tagCommit = & git -C $root rev-parse --verify --quiet "refs/tags/$($release.Tag)^{commit}"
if ($LASTEXITCODE -ne 0 -or !$tagCommit) {
    throw "Release tag '$($release.Tag)' does not resolve to an existing commit."
}
$headCommit = & git -C $root rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0 -or !$headCommit -or $headCommit -cne $tagCommit) {
    throw "Release tag '$($release.Tag)' must point to the checked-out commit."
}
$release
