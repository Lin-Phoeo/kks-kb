[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$GameRoot,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'build')
)

$ErrorActionPreference = 'Stop'
$game = (Get-Item -LiteralPath $GameRoot).FullName
$managed = Join-Path $game 'CharaStudio_Data/Managed'
$core = Join-Path $game 'BepInEx/core'

$sdkVersion = & dotnet --version
if ($LASTEXITCODE -ne 0) { throw 'Install a .NET SDK with Roslyn.' }
$sdkPattern = '^' + [regex]::Escape($sdkVersion) + ' \[(.+)\]$'
$sdk = & dotnet --list-sdks | Select-String -Pattern $sdkPattern | Select-Object -First 1
if (-not $sdk) { throw "Cannot locate the active .NET SDK $sdkVersion." }
$sdkRoot = $sdk.Matches[0].Groups[1].Value
$compiler = (Get-Item -LiteralPath (Join-Path $sdkRoot "$sdkVersion/Roslyn/bincore/csc.dll")).FullName

$refs = foreach ($name in 'mscorlib','System','System.Core','UnityEngine','UnityEngine.CoreModule','netstandard') {
    '/reference:' + (Get-Item -LiteralPath (Join-Path $managed "$name.dll")).FullName
}
$refs += foreach ($name in 'BepInEx','0Harmony') {
    '/reference:' + (Get-Item -LiteralPath (Join-Path $core "$name.dll")).FullName
}
$imageConversion = (Get-Item -LiteralPath (Join-Path $managed 'UnityEngine.ImageConversionModule.dll')).FullName
$output = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)).FullName
$options = '/nologo','/noconfig','/nostdlib+','/target:library','/optimize+','/deterministic+','/langversion:7.3','/warnaserror+'
$options += "/pathmap:$PSScriptRoot=src"

$targets = @(
    @{ Source = 'color-fix/StraightAlpha.cs'; Output = 'KKS.FyuvStraightAlpha.dll'; References = $refs }
    @{ Source = 'codec-fix/AemeathExrFix.cs'; Output = 'KKS.AemeathExrFix.dll'; References = $refs + "/reference:$imageConversion" }
)
foreach ($target in $targets) {
    $dll = Join-Path $output $target.Output
    $references = $target.References
    & dotnet $compiler @options @references "/out:$dll" (Join-Path $PSScriptRoot $target.Source)
    if ($LASTEXITCODE -ne 0) { throw "Could not build $($target.Output) (compiler exit $LASTEXITCODE)." }
    Get-FileHash -Algorithm SHA256 -LiteralPath $dll
}
