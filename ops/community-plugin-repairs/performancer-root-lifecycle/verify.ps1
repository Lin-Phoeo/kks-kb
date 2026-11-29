param(
    [Parameter(Mandatory=$true)][string]$InputPath,
    [Parameter(Mandatory=$true)][string]$GameAssemblyPath,
    [Parameter(Mandatory=$true)][string]$CecilPath,
    [Parameter(Mandatory=$true)][string]$ArtifactsPath,
    [string]$AlternateGameAssemblyPath
)
$ErrorActionPreference='Stop'
$source=[IO.Path]::GetFullPath($PSScriptRoot)
$out=[IO.Path]::GetFullPath($ArtifactsPath)
$original=(Resolve-Path -LiteralPath $InputPath).Path
$game=(Resolve-Path -LiteralPath $GameAssemblyPath).Path
$cecil=(Resolve-Path -LiteralPath $CecilPath).Path
$originalHash='bace0307c112620e864d549b5898243e95ffa479b377f3cc1d2767bc3a189c66'
$candidateHash='2a7f1e66eccd0b9e886b9df86cc221fa5bf46e85649d25817893d22dba30eceb'
$studioHash='ef0896bfc9ec4475825d3003281b699be3c21f54f3cfea77a0f2b622a3c29b89'
$mainHash='d6a1fc24375fdc05165dfd268f524df373a844ef43847dd5818e13b0c7dd9924'
function Hash([string]$p){(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant()}
if(Test-Path -LiteralPath $out){throw 'Use a new artifacts directory'}
if((Hash $original) -ne $originalHash){throw 'Unsupported original hash'}
if((Hash $cecil) -ne '7ae470288fff4a402899c254d0a76cefef55877f5c54f96e83c797cc5bb6e2f6'){throw 'Use reviewed BepInEx Mono.Cecil 0.10.4 bytes'}
if(@($studioHash,$mainHash) -notcontains (Hash $game)){throw 'Unsupported game assembly hash'}
# Keep all builds/probes outside repositories and runtime/content directories.
for($d=[IO.DirectoryInfo]::new($out);$null -ne $d;$d=$d.Parent){
    if($d.Exists -and (($d.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'Linked output denied'}
    if((Test-Path -LiteralPath (Join-Path $d.FullName '.git')) -or @('BepInEx','UserData','mods','abdata') -contains $d.Name -or $d.Name.EndsWith('_Data',[StringComparison]::OrdinalIgnoreCase)){throw 'Repository/runtime output denied'}
    if(Test-Path -LiteralPath (Join-Path $d.FullName 'CharaStudio.exe')){
        if(!$out.StartsWith((Join-Path $d.FullName '.scratch')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Game output must be private scratch'}
    }
}
New-Item -ItemType Directory -Path $out | Out-Null
& dotnet build "$source/tool/Patcher.csproj" -c Release --nologo "-p:CecilPath=$cecil" --artifacts-path "$out/tool-build" > "$out/tool-build.txt"
if($LASTEXITCODE -ne 0){throw 'Tool build failed; see tool-build.txt'}
& dotnet build "$source/tests/Probe.csproj" -c Release --nologo --artifacts-path "$out/fixture-build" > "$out/fixture-build.txt"
if($LASTEXITCODE -ne 0){throw 'Fixture build failed; see fixture-build.txt'}
$tool="$out/tool-build/bin/Patcher/release/Patcher.dll"
$template="$out/fixture-build/bin/Probe/release/Probe.dll"
$candidate="$out/candidate/Performancer.KoikatsuSunshine.dll"
& dotnet $tool patch $original $game $candidate > "$out/patch-console.json"
if($LASTEXITCODE -ne 0){throw 'Patch failed'}
if((Hash $candidate) -ne $candidateHash){throw 'Candidate differs from frozen reviewed bytes'}
$matrix=@()
foreach($mode in @('original','candidate')){
    $probeInput=if($mode -eq 'original'){$original}else{$candidate}
    $probe="$out/$mode-probe/Probe.dll"
    & dotnet $tool probe $probeInput $game $template $probe
    if($LASTEXITCODE -ne 0){throw 'Actual CIL extraction failed'}
    Copy-Item "$out/fixture-build/bin/Probe/release/Probe.runtimeconfig.json" "$out/$mode-probe/Probe.runtimeconfig.json"
    & dotnet $probe "$out/$mode-probe/result.json" > "$out/$mode-probe/console.txt"
    $code=$LASTEXITCODE
    $report=Get-Content "$out/$mode-probe/result.json" -Raw | ConvertFrom-Json
    $failed=@($report.results | Where-Object {-not $_.passed})
    $expected=if($mode -eq 'original'){36}else{0}
    if($report.checks -ne 100 -or $report.failures -ne $expected -or $code -ne [int]($expected -gt 0)){throw "Unexpected checks/failures: $mode"}
    if($mode -eq 'original' -and (@($failed | Where-Object {-not $_.regression}).Count -ne 0 -or @($report.results | Where-Object {$_.regression -and $_.passed}).Count -ne 0)){throw 'Baseline failures must be exactly named regression cases'}
    $matrix+=@{mode=$mode;checks=$report.checks;failures=$report.failures;expected=$true}
}
& dotnet $tool audit $original $candidate $game "$out/metadata-audit.json"
if($LASTEXITCODE -ne 0){throw 'Metadata/CIL audit failed'}
& dotnet $tool audit-tests $original $candidate $game "$out/audit-negative-tests.json"
if($LASTEXITCODE -ne 0){throw 'Metadata mutation rejection failed'}
$repeat="$out/deterministic/Performancer.KoikatsuSunshine.dll"
& dotnet $tool patch $original $game $repeat > "$out/deterministic-console.json"
if($LASTEXITCODE -ne 0 -or (Hash $repeat) -ne $candidateHash){throw 'Repeated generation differs'}
$alternateVerified=$false
if($AlternateGameAssemblyPath){
    $alternate=(Resolve-Path -LiteralPath $AlternateGameAssemblyPath).Path
    $studio=if((Hash $game) -eq $studioHash){$game}else{$alternate}
    $main=if((Hash $game) -eq $mainHash){$game}else{$alternate}
    & dotnet $tool compare-native $studio $main "$out/native-assembly-comparison.json"
    if($LASTEXITCODE -ne 0){throw 'Native assembly comparison failed'}
    & dotnet $tool patch $original $alternate "$out/alternate/Performancer.KoikatsuSunshine.dll" > "$out/alternate-console.json"
    if($LASTEXITCODE -ne 0 -or (Hash "$out/alternate/Performancer.KoikatsuSunshine.dll") -ne $candidateHash){throw 'Alternate dependency generation differs'}
    $alternateVerified=$true
}
$guards=@()
$guardCases=@(
    @{name='unknown-input';input=$template;game=$game;output="$out/unknown.dll"},
    @{name='patched-input';input=$candidate;game=$game;output="$out/repatch.dll"},
    @{name='wrong-game';input=$original;game=$template;output="$out/wrong-game.dll"},
    @{name='same-input-output';input=$original;game=$game;output=$original},
    @{name='existing-output';input=$original;game=$game;output=$candidate},
    @{name='runtime-output';input=$original;game=$game;output="$out/BepInEx/plugins/rejected.dll"},
    @{name='repository-output';input=$original;game=$game;output="$source/rejected.dll"}
)
foreach($guard in $guardCases){
    $before=if(Test-Path -LiteralPath $guard.output){Hash $guard.output}else{$null}
    # ProcessStartInfo avoids Windows PowerShell 5 treating expected stderr as a terminating error.
    $psi=[Diagnostics.ProcessStartInfo]::new('dotnet')
    $items=@($tool,'patch',$guard.input,$guard.game,$guard.output)
    $psi.Arguments=($items | ForEach-Object {'"'+$_.Replace('"','\"')+'"'}) -join ' '
    $psi.UseShellExecute=$false; $psi.CreateNoWindow=$true; $psi.RedirectStandardOutput=$true; $psi.RedirectStandardError=$true
    $process=[Diagnostics.Process]::Start($psi)
    $stdout=$process.StandardOutput.ReadToEnd(); $stderr=$process.StandardError.ReadToEnd(); $process.WaitForExit()
    $stderr | Set-Content "$out/refusal-$($guard.name).txt" -Encoding UTF8
    $after=if(Test-Path -LiteralPath $guard.output){Hash $guard.output}else{$null}
    if($process.ExitCode -ne 2 -or $before -ne $after -or (Test-Path -LiteralPath ($guard.output+'.receipt.json')) -and $guard.name -ne 'existing-output'){throw "Refusal failed: $($guard.name)"}
    $guards+=@{name=$guard.name;rejected=$true;outputUnchanged=$true}
    $process.Dispose()
}
$sourceFiles=Get-ChildItem -LiteralPath $source -File -Recurse
if(@($sourceFiles | Where-Object {$_.Extension -in @('.dll','.exe','.pdb') -or $_.FullName -match '[\\/](bin|obj)[\\/]'}).Count -gt 0){throw 'Generated binary/build artifacts entered public source'}
if((Hash $original) -ne $originalHash -or (Hash $candidate) -ne $candidateHash){throw 'Input/candidate changed during verification'}
$summary=@{passed=$true;candidateSha256=$candidateHash;originalSha256=$originalHash;localBepInExVersion='1.2.6.12';gameAssemblySha256=(Hash $game);matrix=$matrix;candidateChecks=100;originalChecks=100;originalExpectedFailures=36;refusalChecks=$guards;auditMutationChecks=12;deterministicRegeneration=$true;alternateNativeAssemblyVerified=$alternateVerified;completeExtractedPluginMethods=5;nativeGuardSlices=3;installed=$false;scope='Extracted complete prefix/postfix and three collider predicates; actual native root guard slices with synthetic Unity/dependency boundaries. No game or performance claim.'}
$summary | ConvertTo-Json -Depth 8 | Set-Content "$out/verification-summary.json" -Encoding UTF8
Write-Output 'PASS: candidate 100/100; baseline 36 expected failures / 100; 7 refusals; 12 audit mutations; deterministic frozen SHA256.'
$global:LASTEXITCODE=0
