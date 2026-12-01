function Get-CiVerificationScope {
    param([string]$EventName, [string]$BaseRevision, [string]$HeadRevision, [string]$CheckoutRevision)

    if ($EventName -cne 'pull_request' -or $BaseRevision -cnotmatch '^[0-9a-f]{40}$' -or
        $HeadRevision -cnotmatch '^[0-9a-f]{40}$' -or $CheckoutRevision -cnotmatch '^[0-9a-f]{40}$') { return 'full' }

    try {
        $checkout = git rev-parse --verify HEAD 2>$null
        if ($LASTEXITCODE -ne 0 -or $checkout -cne $CheckoutRevision) { return 'full' }
        $parents = git show -s --format='%P' $CheckoutRevision -- 2>$null
        if ($LASTEXITCODE -ne 0 -or $parents -cne "$BaseRevision $HeadRevision") { return 'full' }
        $paths = @(git -c core.quotePath=true diff --name-only --no-renames --no-ext-diff --ignore-submodules=none $BaseRevision $CheckoutRevision -- 2>$null)
        if ($LASTEXITCODE -ne 0 -or $paths.Count -eq 0) { return 'full' }
    }
    catch { return 'full' }

    foreach ($path in $paths) {
        if ($path -imatch '(^|/)AGENTS\.md$' -or $path -ieq 'src/Workbench.Client/src/api/generated.ts') { return 'full' }
        if ($path -ceq 'README.md' -or $path -cmatch '^docs/([-A-Za-z0-9_]+/)*[A-Za-z0-9_][-A-Za-z0-9_.]*\.md$' -or
            $path -cmatch '^src/Workbench\.Client/src/([-A-Za-z0-9_]+/)*[A-Za-z0-9_][-A-Za-z0-9_.]*\.(ts|tsx|css)$') { continue }
        return 'full'
    }
    return 'source-release'
}
