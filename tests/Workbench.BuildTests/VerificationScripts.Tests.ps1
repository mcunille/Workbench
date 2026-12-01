[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$verifyScript = Join-Path $repositoryRoot 'scripts/verify.ps1'
$global:workbenchNpmCalls = [Collections.Generic.List[string]]::new()
$global:workbenchDotnetCalls = [Collections.Generic.List[string]]::new()
$global:workbenchSqlcmdCalls = [Collections.Generic.List[string]]::new()
$global:workbenchForceTestFailure = $false
$global:workbenchNodeVersion = 'v26.8.1'
$global:workbenchNodeExitCode = 0
$global:workbenchNpmVersion = '11.19.0'
$global:workbenchNpmExitCode = 0

function global:node {
    if ($args.Count -eq 1 -and $args[0] -eq '--version') { $global:workbenchNodeVersion }
    $global:LASTEXITCODE = $global:workbenchNodeExitCode
}

function global:npm {
    if ($args.Count -eq 1 -and $args[0] -eq '--version') {
        $global:workbenchNpmVersion
        $global:LASTEXITCODE = $global:workbenchNpmExitCode
        return
    }
    else {
        $global:workbenchNpmCalls.Add(($args -join ' '))
    }
    $global:LASTEXITCODE = 0
}

function global:dotnet {
    $arguments = $args -join ' '
    $global:workbenchDotnetCalls.Add($arguments)
    if ($args.Count -eq 1 -and $args[0] -eq '--version') {
        '10.0.402'
        $global:LASTEXITCODE = 0
        return
    }

    $global:LASTEXITCODE = if ($global:workbenchForceTestFailure -and $args[0] -eq 'test') { 1 } else { 0 }
}

function global:git {
    $global:LASTEXITCODE = 0
}

function global:sqlcmd {
    # GIVEN a privileged backup SQL call
    # WHEN the script passes the connection policy to the client
    # THEN encryption and certificate validation are mandatory; credentials stay out of argv.
    if ($args -cnotcontains '-N' -or $args -ccontains '-C' -or $args -ccontains '-P') {
        throw 'Privileged SQL calls must require encryption and certificate validation without password arguments.'
    }
    $arguments = $args -join ' '
    $global:workbenchSqlcmdCalls.Add($arguments)
    $global:LASTEXITCODE = 0
}

try {
    if ((dotnet --version) -ne '10.0.402' -or
        (node --version) -ne 'v26.8.1' -or
        (npm --version) -ne '11.19.0') {
        throw 'Command shims did not return the expected tool versions.'
    }

    # GIVEN the full gate, with partition inventory replacing an unfiltered server run
    # WHEN inspecting the orchestration contract (runtime failures are tested in VerificationStages.Tests.ps1)
    $verifyContent = Get-Content -LiteralPath $verifyScript -Raw
    # THEN one compatible Release build produces OpenAPI, all partitions run, and children share current-run artifacts.
    foreach ($required in @('test-server-partitions.ps1', '-NoBuild', 'Complete-VerificationStages',
        'Publish-VerificationArtifacts', 'New-VerificationBuildReceipt', 'OpenApiDocumentsDirectory',
        'WORKBENCH_VERIFICATION_MANIFEST', 'WORKBENCH_VERIFICATION_RUN')) {
        if (-not $verifyContent.Contains($required)) { throw "Full verification missing required contract: $required" }
    }
    if ([regex]::Matches($verifyContent, '(?m)^\s*dotnet build ').Count -ne 1 -or
        $verifyContent -match '(?m)^\s*dotnet test ' -or $verifyContent -match 'dotnet run') {
        throw 'Full verification must build once and delegate the complete test inventory to isolated processes.'
    }
    # GIVEN client tests sharing the gate runner with .NET formatting and compilation
    $tokens = $null; $parseErrors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile($verifyScript, [ref]$tokens, [ref]$parseErrors)
    # GIVEN installed Node releases on either side of the supported range, including invalid output
    # AND the real prerequisite functions and Node invocation from the verification entry point
    foreach ($functionName in @('Assert-NativeCommandSucceeded', 'Assert-ToolVersion')) {
        $definition = $ast.Find({
            param($node)
            $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $functionName
        }, $true)
        . ([scriptblock]::Create($definition.Extent.Text))
    }
    $nodeCheck = $ast.Find({
        param($node)
        $node -is [Management.Automation.Language.CommandAst] -and
        $node.GetCommandName() -eq 'Assert-ToolVersion' -and
        @($node.CommandElements | Where-Object { $_ -is [Management.Automation.Language.StringConstantExpressionAst] -and $_.Value -eq 'Node.js' }).Count -eq 1
    }, $true)
    foreach ($case in @(
        @{ Version = 'v26.8.0'; ExitCode = 0; Accepted = $true },
        @{ Version = 'v26.8.1'; ExitCode = 0; Accepted = $true },
        @{ Version = 'v26.9.0'; ExitCode = 0; Accepted = $true },
        @{ Version = 'v26.99.99'; ExitCode = 0; Accepted = $true },
        @{ Version = 'v26.7.99'; ExitCode = 0; Accepted = $false },
        @{ Version = 'v25.99.99'; ExitCode = 0; Accepted = $false },
        @{ Version = 'v27.0.0'; ExitCode = 0; Accepted = $false },
        @{ Version = 'v26.8.0-rc.1'; ExitCode = 0; Accepted = $false },
        @{ Version = 'invalid'; ExitCode = 0; Accepted = $false },
        @{ Version = 'v26.8.1'; ExitCode = 1; Accepted = $false }
    )) {
        $global:workbenchNodeVersion = $case.Version
        $global:workbenchNodeExitCode = $case.ExitCode
        $accepted = $true
        # WHEN verification checks the installed Node version
        try { & ([scriptblock]::Create($nodeCheck.Extent.Text)) }
        catch { $accepted = $false }
        # THEN stable v26 releases from 26.8.0 are admitted and all other cases are rejected.
        if ($accepted -ne $case.Accepted) {
            throw "Unexpected Node admission for $($case.Version) (exit $($case.ExitCode)): accepted=$accepted."
        }
    }
    $global:workbenchNodeVersion = 'v26.8.1'
    $global:workbenchNodeExitCode = 0
    $global:LASTEXITCODE = 0
    # GIVEN bundled npm 11, stable npm 12, and unsupported or invalid versions
    $npmCheck = $ast.Find({
        param($node)
        $node -is [Management.Automation.Language.CommandAst] -and
        $node.GetCommandName() -eq 'Assert-ToolVersion' -and
        @($node.CommandElements | Where-Object { $_ -is [Management.Automation.Language.StringConstantExpressionAst] -and $_.Value -eq 'npm' }).Count -eq 1
    }, $true)
    foreach ($case in @(
        @{ Version = '11.19.0'; ExitCode = 0; Accepted = $true },
        @{ Version = '11.20.0'; ExitCode = 0; Accepted = $true },
        @{ Version = '11.99.99'; ExitCode = 0; Accepted = $true },
        @{ Version = '11.18.99'; ExitCode = 0; Accepted = $false },
        @{ Version = '10.99.99'; ExitCode = 0; Accepted = $false },
        @{ Version = '12.0.0'; ExitCode = 0; Accepted = $true },
        @{ Version = '12.2.3'; ExitCode = 0; Accepted = $true },
        @{ Version = '13.0.0'; ExitCode = 0; Accepted = $false },
        @{ Version = '12.2.3-rc.1'; ExitCode = 0; Accepted = $false },
        @{ Version = 'invalid'; ExitCode = 0; Accepted = $false },
        @{ Version = '11.19.0'; ExitCode = 1; Accepted = $false }
    )) {
        $global:workbenchNpmVersion = $case.Version
        $global:workbenchNpmExitCode = $case.ExitCode
        $accepted = $true
        # WHEN verification checks the installed npm version
        try { & ([scriptblock]::Create($npmCheck.Extent.Text)) }
        catch { $accepted = $false }
        # THEN stable npm releases from 11.19.0 through the 12.x series are accepted.
        if ($accepted -ne $case.Accepted) {
            throw "Unexpected npm admission for $($case.Version) (exit $($case.ExitCode)): accepted=$accepted."
        }
    }
    $global:workbenchNpmVersion = '11.19.0'
    $global:workbenchNpmExitCode = 0
    $global:LASTEXITCODE = 0
    $clientStage = $ast.Find({
        param($node)
        $node -is [Management.Automation.Language.CommandAst] -and
        $node.GetCommandName() -eq 'Start-VerificationStage' -and
        @($node.CommandElements | Where-Object { $_ -is [Management.Automation.Language.StringConstantExpressionAst] -and $_.Value -eq 'client' }).Count -eq 1
    }, $true)
    $action = @($clientStage.CommandElements | Where-Object { $_ -is [Management.Automation.Language.ScriptBlockExpressionAst] })
    if ($action.Count -ne 1) { throw 'Expected one executable client verification stage.' }
    # The function shim consumes --, but native npm needs it to forward Vitest options.
    $testCommand = $action[0].ScriptBlock.Find({
        param($node)
        $node -is [Management.Automation.Language.CommandAst] -and $node.GetCommandName() -eq 'npm' -and
        @($node.CommandElements | Where-Object { $_ -is [Management.Automation.Language.StringConstantExpressionAst] -and $_.Value -eq 'test:run' }).Count -eq 1
    }, $true)
    if ($null -eq $testCommand -or $testCommand.CommandElements[-2].Extent.Text -cne '--' -or
        $testCommand.CommandElements[-1].Extent.Text -cne '--maxWorkers=1') {
        throw 'The client worker budget must be forwarded to Vitest through the npm -- separator.'
    }
    $global:workbenchNpmCalls.Clear()
    # WHEN the real stage action invokes the client runner through the command boundary
    & ($action[0].ScriptBlock.GetScriptBlock()) 'client-fixture'
    $clientTestCalls = @($global:workbenchNpmCalls | Where-Object { $_ -like 'run test:run *' })
    # THEN exactly one test run receives a single-worker budget, without retries or relaxed timeouts.
    # PowerShell consumes the native -- separator when npm is replaced by the function shim.
    if ($clientTestCalls.Count -ne 1 -or $clientTestCalls[0] -cne 'run test:run --prefix client-fixture --maxWorkers=1') {
        throw "Concurrent client tests must receive a single-worker budget without retries or relaxed timeouts; received: $($clientTestCalls -join ' | ')."
    }

    # GIVEN an operator requesting an individual migration drill
    foreach ($scenario in @('Clean', 'Upgrade', 'ReversibleRollback', 'RestoreRollback')) {
        $global:workbenchDotnetCalls.Clear()
        # WHEN the standalone scenario is invoked
        & (Join-Path $repositoryRoot 'scripts/verify-migrations.ps1') -Scenario $scenario
        # THEN it still runs a filtered integration test command.
        if ($global:workbenchDotnetCalls.Count -ne 1 -or
            $global:workbenchDotnetCalls[0] -notmatch '^test .*Workbench\.Server\.IntegrationTests\.csproj .*--filter FullyQualifiedName~') {
            throw "Standalone migration scenario '$scenario' did not run its filtered integration tests."
        }
    }

    $restoreTestRoot = Join-Path ([IO.Path]::GetTempPath()) "workbench-restore-$([Guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $restoreTestRoot | Out-Null
    $connectionFile = Join-Path $restoreTestRoot 'connection.txt'
    Set-Content -LiteralPath $connectionFile -NoNewline `
        'Server=fake;Database=master;User ID=operator;Password=Fake-Restore-Password-1!;Encrypt=False;TrustServerCertificate=True'
    try {
        # GIVEN a remote connection file requesting weaker TLS and an existing password environment
        # WHEN a backup is requested with the required confirmation
        # THEN the command boundary enforces TLS and restores the caller's password environment.
        $priorPassword = $env:SQLCMDPASSWORD
        $env:SQLCMDPASSWORD = 'test-only-environment-sentinel'
        try {
            & (Join-Path $repositoryRoot 'scripts/backup-database.ps1') `
                -ConnectionFile $connectionFile -Database WorkbenchRestoreTest `
                -Destination '/fake/backup.bak' -Confirmation 'BACKUP WorkbenchRestoreTest'
            if ($global:workbenchSqlcmdCalls.Count -ne 1 -or
                $global:workbenchSqlcmdCalls[0] -notmatch 'WITH COPY_ONLY, CHECKSUM, INIT' -or
                $env:SQLCMDPASSWORD -cne 'test-only-environment-sentinel') {
                throw 'Backup did not preserve its SQL batch or password environment.'
            }
        }
        finally { $env:SQLCMDPASSWORD = $priorPassword }
    }
    finally {
        Remove-Item -LiteralPath $restoreTestRoot -Recurse -Force
    }

    # Expected native failures above must not become GitHub Actions' step exit code.
    # Reset only after all assertions pass; unexpected failures still throw.
    $global:LASTEXITCODE = 0
    Write-Host 'Verification script command boundaries passed.'
}
finally {
    Remove-Item Function:\node -ErrorAction SilentlyContinue
    Remove-Item Function:\npm -ErrorAction SilentlyContinue
    Remove-Item Function:\dotnet -ErrorAction SilentlyContinue
    Remove-Item Function:\git -ErrorAction SilentlyContinue
    Remove-Item Function:\sqlcmd -ErrorAction SilentlyContinue
    Remove-Variable workbenchNpmCalls -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable workbenchDotnetCalls -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable workbenchSqlcmdCalls -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable workbenchForceTestFailure -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable workbenchNodeVersion -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable workbenchNodeExitCode -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable workbenchNpmVersion -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable workbenchNpmExitCode -Scope Global -ErrorAction SilentlyContinue
}
