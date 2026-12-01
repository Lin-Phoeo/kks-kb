param([string]$DotnetRoot = 'C:/Program Files/dotnet')

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$testRoot = [IO.Path]::GetFullPath($PSScriptRoot)
$sourceRoot = Split-Path -Parent $testRoot
$outputRoot = Join-Path $testRoot '.output'
$runName = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$runRoot = Join-Path $outputRoot $runName
$tempRoot = Join-Path $runRoot 'temp'
[IO.Directory]::CreateDirectory($tempRoot) | Out-Null
$utf8 = New-Object Text.UTF8Encoding($false)
$oldEnvironment = @{}
$summary = [ordered]@{
    schema_version = 1
    scope = 'synthetic-production-source'
    status = 'error'
    stage = 'preflight'
    total = 0
    passed = 0
    failed = 0
    skipped = 0
    game_runtime_executed = $false
    third_party_dlls_used = $false
    run_directory = $runRoot
}
$exitCode = 1

function Sha([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Write-Json([string]$Path, $Value) {
    [IO.File]::WriteAllText($Path, ($Value | ConvertTo-Json -Depth 12) + [Environment]::NewLine, $utf8)
}

function Compile([string]$Name, [string]$Target, [string[]]$Sources, [string[]]$ExtraReferences) {
    $assembly = Join-Path $runRoot ($Name + '.dll')
    $response = Join-Path $runRoot ($Name + '.rsp')
    $arguments = @('/nologo', '/nostdlib+', '/optimize+', '/warn:4', '/warnaserror+',
        '/langversion:6', '/deterministic+', ('/target:' + $Target), ('/out:"' + $assembly + '"'))
    $arguments += @($referenceFiles + $ExtraReferences | ForEach-Object { '/reference:"' + $_ + '"' })
    $arguments += @($Sources | ForEach-Object { '"' + $_ + '"' })
    [IO.File]::WriteAllLines($response, [string[]]$arguments, $utf8)
    $messages = @(& $dotnet exec $compiler /noconfig ('@' + $response) 2>&1)
    $compilerExit = $LASTEXITCODE
    [IO.File]::WriteAllLines((Join-Path $runRoot ($Name + '.compile.log')),
        [string[]]@($messages | ForEach-Object { $_.ToString() }), $utf8)
    if ($compilerExit -ne 0) { throw "Roslyn failed for $Name ($compilerExit); see $Name.compile.log" }
    return $assembly
}

try {
    foreach ($name in @('TEMP', 'TMP', 'DOTNET_CLI_HOME', 'DOTNET_SKIP_FIRST_TIME_EXPERIENCE',
        'DOTNET_CLI_TELEMETRY_OPTOUT', 'DOTNET_NOLOGO')) {
        $oldEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    }
    $env:TEMP = $tempRoot
    $env:TMP = $tempRoot
    $env:DOTNET_CLI_HOME = $tempRoot
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'

    $sourceNames = @('RadialLightFix.cs', 'AssemblyInfo.cs', 'source-lock.json')
    $before = @{}
    foreach ($name in $sourceNames) { $before[$name] = Sha (Join-Path $sourceRoot $name) }
    $lock = Get-Content -LiteralPath (Join-Path $sourceRoot 'source-lock.json') -Raw | ConvertFrom-Json
    foreach ($name in @('RadialLightFix.cs', 'AssemblyInfo.cs')) {
        $entry = @($lock.sources | Where-Object { $_.path -eq $name })
        if ($entry.Count -ne 1 -or $entry[0].sha256 -ne $before[$name]) { throw "Source lock mismatch: $name" }
    }
    $summary.sources = @($sourceNames | ForEach-Object { [ordered]@{ path = $_; sha256 = $before[$_] } })

    $dotnet = Join-Path $DotnetRoot 'dotnet.exe'
    if (!(Test-Path -LiteralPath $dotnet -PathType Leaf)) { throw "Missing dotnet host: $dotnet" }
    $sdks = @(Get-ChildItem -LiteralPath (Join-Path $DotnetRoot 'sdk') -Directory |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' } | Sort-Object { [Version]$_.Name } -Descending)
    $sdk = $sdks | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'Roslyn/bincore/csc.dll') } | Select-Object -First 1
    if ($null -eq $sdk) { throw 'No installed Roslyn compiler found' }
    $compiler = Join-Path $sdk.FullName 'Roslyn/bincore/csc.dll'
    $packs = @(Get-ChildItem -LiteralPath (Join-Path $DotnetRoot 'packs/Microsoft.NETCore.App.Ref') -Directory |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' } | Sort-Object { [Version]$_.Name } -Descending)
    $pack = $packs | Where-Object {
        Test-Path -LiteralPath (Join-Path $DotnetRoot ('shared/Microsoft.NETCore.App/' + $_.Name))
    } | Select-Object -First 1
    if ($null -eq $pack) { throw 'No matching installed .NET reference pack and runtime found' }
    $frameworkVersion = [Version]$pack.Name
    $tfm = 'net' + $frameworkVersion.Major + '.' + $frameworkVersion.Minor
    $referenceRoot = Join-Path $pack.FullName ('ref/' + $tfm)
    $referenceFiles = @(Get-ChildItem -LiteralPath $referenceRoot -Filter '*.dll' -File | Sort-Object Name | ForEach-Object { $_.FullName })
    if ($referenceFiles.Count -eq 0) { throw "No framework references: $referenceRoot" }
    $summary.compiler = [ordered]@{ sdk = $sdk.Name; runtime = $pack.Name; language = 'C# 6'; warnings_as_errors = $true }

    $summary.stage = 'compile'
    $stubs = Compile 'SyntheticApi' 'library' @((Join-Path $testRoot 'SyntheticApi.cs')) @()
    $plugin = Compile 'Codex.RadialMenuLightFix' 'library' @(
        (Join-Path $sourceRoot 'RadialLightFix.cs'), (Join-Path $sourceRoot 'AssemblyInfo.cs')) @($stubs)
    $runner = Compile 'BoundaryTests' 'exe' @((Join-Path $testRoot 'BoundaryTests.cs')) @($stubs, $plugin)
    Write-Json (Join-Path $runRoot 'BoundaryTests.runtimeconfig.json') ([ordered]@{
        runtimeOptions = [ordered]@{
            tfm = $tfm
            framework = [ordered]@{ name = 'Microsoft.NETCore.App'; version = $pack.Name }
        }
    })
    $summary.stage = 'tests'
    $detailPath = Join-Path $runRoot 'test-results.json'
    $console = @(& $dotnet exec $runner $detailPath 2>&1)
    $testExit = $LASTEXITCODE
    [IO.File]::WriteAllLines((Join-Path $runRoot 'console.log'),
        [string[]]@($console | ForEach-Object { $_.ToString() }), $utf8)
    if (!(Test-Path -LiteralPath $detailPath -PathType Leaf)) { throw "Test runner produced no results (exit $testExit)" }
    $details = Get-Content -LiteralPath $detailPath -Raw | ConvertFrom-Json
    foreach ($name in @('total', 'passed', 'failed', 'skipped', 'groups')) { $summary[$name] = $details.$name }
    $summary.results = $detailPath
    if ($details.total -le 0 -or $details.skipped -ne 0 -or $details.total -ne $details.passed + $details.failed) {
        throw 'Invalid or incomplete test counts'
    }
    foreach ($name in $sourceNames) {
        if ((Sha (Join-Path $sourceRoot $name)) -ne $before[$name]) { throw "Source changed during test run: $name" }
    }
    $summary.source_lock_verified = $true
    $summary.sources_unchanged = $true
    $summary.stage = 'complete'
    if ($testExit -eq 0 -and $details.failed -eq 0 -and $details.status -eq 'passed') {
        $summary.status = 'passed'
        $exitCode = 0
    }
    else { $summary.status = 'failed' }
}
catch {
    $summary.error = $_.Exception.Message
}
finally {
    foreach ($name in $oldEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $oldEnvironment[$name], 'Process')
    }
}

Write-Json (Join-Path $runRoot 'result.json') $summary
Write-Json (Join-Path $outputRoot 'result.json') $summary
$compact = [ordered]@{
    status = $summary.status; total = $summary.total; passed = $summary.passed
    failed = $summary.failed; skipped = $summary.skipped; result = (Join-Path $outputRoot 'result.json')
}
if ($summary.Contains('error')) { $compact.error = $summary.error }
$compact | ConvertTo-Json -Compress -Depth 5
exit $exitCode
