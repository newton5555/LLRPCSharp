$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ('llrp-release-ref-test-' + [Guid]::NewGuid().ToString('N'))
$validator = Join-Path $PSScriptRoot 'Assert-ReleaseRef.ps1'
$tag = 'v3.0.0-preview.1'
function Run-Git([string[]]$Arguments) {
    & git -C $root @Arguments | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Fixture git failed: $Arguments" }
}
function Assert-Rejected {
    $rejected = $false
    try { $null = & $validator -Tag $tag -RepositoryRoot $root }
    catch { $rejected = $true }
    if (!$rejected) { throw 'Unexpected acceptance of missing or mismatched release tag.' }
}
try {
    New-Item -ItemType Directory -Path (Join-Path $root 'docs/releases') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Value '<Project><PropertyGroup><Version>3.0.0-preview.1</Version></PropertyGroup></Project>'
    Set-Content -LiteralPath (Join-Path $root "docs/releases/$tag.md") -Value '# Fixture'
    Run-Git @('init','--quiet')
    Run-Git @('config','user.name','Release test')
    Run-Git @('config','user.email','release-test@example.invalid')
    Run-Git @('add','.')
    Run-Git @('commit','--quiet','-m','first')
    Assert-Rejected
    Run-Git @('tag','-a',$tag,'-m','candidate')
    $release = & $validator -Tag $tag -RepositoryRoot $root
    if ($release.Version -cne '3.0.0-preview.1') { throw 'Annotated tag rejected or wrong version.' }
    Run-Git @('commit','--allow-empty','--quiet','-m','second')
    Assert-Rejected
    Run-Git @('tag','-d',$tag)
    Run-Git @('tag',$tag)
    $release = & $validator -Tag $tag -RepositoryRoot $root
    if ($release.Tag -cne $tag) { throw 'Lightweight tag rejected.' }
    Write-Output 'Release ref contract: 4/4 passed'
}
finally { Remove-Item -LiteralPath $root -Recurse -Force }
