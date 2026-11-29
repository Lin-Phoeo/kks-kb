param(
    [Parameter(Mandatory=$true)][string]$DressUpPath,
    [Parameter(Mandatory=$true)][string]$MakeUpPath,
    [Parameter(Mandatory=$true)][string]$PushupPath,
    [Parameter(Mandatory=$true)][string]$GameRoot,
    [Parameter(Mandatory=$true)][string]$CecilPath,
    [Parameter(Mandatory=$true)][string]$ArtifactsPath,
    [string]$FrameworkCompilerPath
)
$ErrorActionPreference='Stop'
$dress=(Resolve-Path -LiteralPath $DressUpPath).Path
$makeup=(Resolve-Path -LiteralPath $MakeUpPath).Path
$pushup=(Resolve-Path -LiteralPath $PushupPath).Path
$game=(Resolve-Path -LiteralPath $GameRoot).Path
$cecil=(Resolve-Path -LiteralPath $CecilPath).Path
$artifacts=[IO.Path]::GetFullPath($ArtifactsPath)
if(Test-Path -LiteralPath $artifacts){throw 'ArtifactsPath must not already exist.'}
foreach($protectedRoot in @($PSScriptRoot,(Join-Path $game 'BepInEx'),(Join-Path $game 'UserData'))){
    if($artifacts.StartsWith([IO.Path]::GetFullPath($protectedRoot)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Keep artifacts outside source, plugins/config and user content.'}
}
$inputs=@(
    @{path=$dress;hash='6961ec6cc0dcc52b0f593dde2f4034056f6734c3ad40420c721b37b7f467b91e'},
    @{path=$makeup;hash='6f4271ccb0d92b6745f1cdce91c415d87da224d5a81e758395a43d1538fdc222'},
    @{path=$pushup;hash='5ef927a965f5088f357c4003153fee94f4f3c1b103e11270a6a235332a0b3bb5'}
)
foreach($inputFile in $inputs){if((Get-FileHash -LiteralPath $inputFile.path).Hash.ToLowerInvariant() -ne $inputFile.hash){throw 'Unsupported input identity.'}}
New-Item -ItemType Directory -Path $artifacts,(Join-Path $artifacts 'helper') | Out-Null
if(!$FrameworkCompilerPath){$FrameworkCompilerPath=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'}
$helper=Join-Path $artifacts 'helper/PushupIdentity.dll'
& $FrameworkCompilerPath /nologo /target:library /optimize+ /langversion:5 "/out:$helper" (Join-Path $PSScriptRoot 'PushupIdentity.cs')
if($LASTEXITCODE -ne 0){throw 'Identity helper build failed.'}
& dotnet build (Join-Path $PSScriptRoot 'tool/Patcher.csproj') -c Release "-p:CecilPath=$cecil" --artifacts-path (Join-Path $artifacts 'tool-build') --nologo
if($LASTEXITCODE -ne 0){throw 'Patcher build failed.'}
& dotnet build (Join-Path $PSScriptRoot 'pushup-tests/Probe.csproj') -c Release --artifacts-path (Join-Path $artifacts 'probe-build') --nologo
if($LASTEXITCODE -ne 0){throw 'Fixture build failed.'}
$tool=Join-Path $artifacts 'tool-build/bin/Patcher/release/Patcher.dll'
$fixture=Join-Path $artifacts 'probe-build/bin/Probe/release/KKS_Pushup.dll'
$items=@(
    @{label='dressup';input=$dress;file='KKS_F604DressUp.dll';sha='8dd22f7e7abab63ef52ad60bad3e11120ffb4bae385af25adfa7ca9d3efd625d'},
    @{label='makeup';input=$makeup;file='KKS_F604MakeUp.dll';sha='11eb04c6446f3290267bb8bd2cd99d9300c5efe578465a2bc3fc409272f7188d'}
)
$scenarios=@('current','legacy','legacy-revision','legacy-four-part','unknown-hash','hash-error','wrong-guid','future','metadata-revision','wrong-assembly','assembly-version','missing-base','readonly-base','missing-dictionary','missing-recalculate','private-body-setter','missing-cloth-property','null-plugin','null-metadata','null-version','missing-component')
$reports=@();$receipts=@()
foreach($item in $items){
    $candidate=Join-Path $artifacts $item.file
    & dotnet $tool --patch-pushup $item.input $pushup $helper $candidate $game
    if($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $candidate).Hash.ToLowerInvariant() -ne $item.sha){throw 'Patch generation or expected candidate identity failed.'}
    $receipts+=Get-Content -LiteralPath ($candidate+'.receipt.json') -Raw | ConvertFrom-Json
    $repeat=Join-Path $artifacts ('determinism/'+$item.file)
    & dotnet $tool --patch-pushup $item.input $pushup $helper $repeat $game *> (Join-Path $artifacts ($item.label+'-repeat.log'))
    if($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $candidate).Hash -ne (Get-FileHash -LiteralPath $repeat).Hash){throw 'Candidate bytes not deterministic.'}
    foreach($mode in @('control','candidate')){
        $vanity=if($mode -eq 'control'){$item.input}else{$candidate}
        foreach($scenario in $scenarios){
            $probe=Join-Path $artifacts ($item.label+'-'+$mode+'-'+$scenario+'/KKS_Pushup.dll')
            & dotnet $tool --extract-pushup $vanity $fixture $probe $scenario
            if($LASTEXITCODE -ne 0){throw 'Bridge CIL extraction failed.'}
            Copy-Item -LiteralPath ([IO.Path]::ChangeExtension($fixture,'runtimeconfig.json')) -Destination ([IO.Path]::ChangeExtension($probe,'runtimeconfig.json'))
            $report=Join-Path $artifacts ($item.label+'-'+$mode+'-'+$scenario+'.json')
            & dotnet $probe $mode $scenario $report
            if($LASTEXITCODE -ne 0){throw "Bridge behavior failed: $($item.label) $mode $scenario"}
            $reports+=Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
        }
    }
}
$refusals=@()
foreach($case in @('unknown-vanity','unknown-pushup','existing-output','input-output-same')){
    $inputDll=if($case -eq 'unknown-vanity'){$helper}else{$dress}
    $target=if($case -eq 'unknown-pushup'){$helper}else{$pushup}
    $output=if($case -eq 'existing-output'){Join-Path $artifacts 'KKS_F604DressUp.dll'}elseif($case -eq 'input-output-same'){$dress}else{Join-Path $artifacts ($case+'.dll')}
    & dotnet $tool --patch-pushup $inputDll $target $helper $output $game *> (Join-Path $artifacts ($case+'.log'))
    if($LASTEXITCODE -eq 0){throw "Expected refusal missing: $case"}
    if($case.StartsWith('unknown') -and (Test-Path -LiteralPath $output)){throw 'Refusal created output.'}
    $refusals+=@{case=$case;refused=$true}
}
foreach($inputFile in $inputs){if((Get-FileHash -LiteralPath $inputFile.path).Hash.ToLowerInvariant() -ne $inputFile.hash){throw 'Input bytes changed.'}}
$summary=[ordered]@{passed=$true;receipts=$receipts;scenarioRuns=$reports.Count;checks=($reports|Measure-Object -Property checks -Sum).Sum;results=$reports;refusals=$refusals;deterministicCandidates=$true;inputsUnchanged=$true;installed=$false;scope='Actual bridge CIL and embedded guard with synthetic Unity/BepInEx/Pushup members and filesystem-identity seam. Exact installed Pushup metadata checked without executing it. No real scene/card, serializer, advanced clothing geometry or Unity lifecycle verification.'}
[IO.File]::WriteAllText((Join-Path $artifacts 'verification-summary.json'),($summary|ConvertTo-Json -Depth 12),[Text.UTF8Encoding]::new($false))
Write-Output ('PASS: '+$summary.scenarioRuns+' runs, '+$summary.checks+' checks, four patch refusals; deterministic candidates; inputs unchanged; not installed.')
$global:LASTEXITCODE=0
