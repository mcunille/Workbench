$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../../scripts/ci-verification-scope.ps1"

function Invoke-ScopeTestGit {
    $result = git @args
    if ($LASTEXITCODE -ne 0) { throw 'Test Git command failed.' }
    return $result
}

function Assert-Scope([string]$Expected, [string]$Event, [string]$Base, [string]$Head, [string]$Checkout) {
    $actual = Get-CiVerificationScope -EventName $Event -BaseRevision $Base -HeadRevision $Head -CheckoutRevision $Checkout
    if ($actual -cne $Expected) { throw "Expected verification scope '$Expected', got '$actual'." }
}

function Assert-MergeScope([string]$Expected, [scriptblock]$Change) {
    $base = Invoke-ScopeTestGit rev-parse HEAD
    & $Change
    Invoke-ScopeTestGit add --all
    Invoke-ScopeTestGit -c user.name=Verification -c user.email=verification@example.test commit -qm 'Change' --allow-empty
    $head = Invoke-ScopeTestGit rev-parse HEAD
    $tree = Invoke-ScopeTestGit rev-parse 'HEAD^{tree}'
    $merge = Invoke-ScopeTestGit -c user.name=Verification -c user.email=verification@example.test commit-tree $tree -p $base -p $head -m 'Candidate merge'
    Invoke-ScopeTestGit -c advice.detachedHead=false checkout --quiet $merge
    Assert-Scope $Expected pull_request $base $head $merge
    Assert-Scope full push $base $head $merge
    Assert-Scope full pull_request ('0' * 40) $head $merge
    Assert-Scope full pull_request $base ('0' * 40) $merge
    Assert-Scope full pull_request $base $head $head
    Invoke-ScopeTestGit checkout --quiet main
}

$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$root = Join-Path $tempRoot "verification-scope-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $root | Out-Null
Push-Location -LiteralPath $root
try {
    Invoke-ScopeTestGit init --quiet --initial-branch=main
    New-Item -ItemType Directory -Path 'docs', 'src/Workbench.Client/src/api', 'src/Workbench.Server' -Force | Out-Null
    Set-Content docs/Guide.md 'Guide'
    Set-Content docs/Other.md 'Other guide'
    Set-Content src/Workbench.Server/Schema.sql 'Schema'
    Invoke-ScopeTestGit add --all
    Invoke-ScopeTestGit -c user.name=Verification -c user.email=verification@example.test commit -qm 'Base'

    Assert-MergeScope source-release { Add-Content docs/Guide.md 'Documented behavior' }
    Assert-MergeScope source-release { Set-Content src/Workbench.Client/src/View.tsx 'View' }
    Assert-MergeScope source-release { Remove-Item -LiteralPath docs/Guide.md }
    Assert-MergeScope full { Set-Content src/Workbench.Client/src/api/generated.ts 'API contract' }
    Assert-MergeScope full { Set-Content src/Workbench.Client/package-lock.json 'Build dependency' }
    Assert-MergeScope full { Set-Content docs/AGENTS.md 'Workflow guidance' }
    Assert-MergeScope full { Set-Content mystery.md 'Unknown input' }
    Assert-MergeScope full {
        Set-Content src/Workbench.Client/src/View.css 'View style'
        Add-Content src/Workbench.Server/Schema.sql 'New schema'
    }
    Assert-MergeScope full { Move-Item src/Workbench.Server/Schema.sql docs/Relocated.md }
    Assert-MergeScope full { }
}
finally {
    Pop-Location
    $resolved = (Resolve-Path -LiteralPath $root).Path
    if ([IO.Path]::GetDirectoryName($resolved) -ne $tempRoot.TrimEnd([IO.Path]::DirectorySeparatorChar)) {
        throw 'Unexpected verification scope fixture path.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
Write-Host 'Verification scope contracts passed.'
