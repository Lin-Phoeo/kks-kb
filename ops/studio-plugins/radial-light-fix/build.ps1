param(
    [Parameter(Mandatory=$true)][string]$GameRoot,
    [string]$SdkRoot = 'C:/Program Files/dotnet/sdk/10.0.204'
)
$ErrorActionPreference = 'Stop'
function Sha([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function JsonFile([string]$Path, $Data) { $Data | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $Path -Encoding UTF8 }
$lock = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'source-lock.json') -Raw | ConvertFrom-Json
foreach ($source in $lock.sources) {
    if ((Sha (Join-Path $PSScriptRoot $source.path)) -ne $source.sha256) { throw "Source hash mismatch: $($source.path)" }
}
$upstream = Join-Path $GameRoot $lock.upstream.path
if ((Sha $upstream) -ne $lock.upstream.sha256) { throw 'Unsupported original RadialMenu DLL' }
$managed = Join-Path $GameRoot 'CharaStudio_Data/Managed'
$referenceFiles = @('mscorlib','netstandard','System','System.Core','UnityEngine','UnityEngine.CoreModule','UnityEngine.UIModule' | ForEach-Object { Join-Path $managed "$_.dll" })
$referenceFiles += @((Join-Path $GameRoot 'BepInEx/core/BepInEx.dll'), (Join-Path $GameRoot 'BepInEx/core/0Harmony.dll'))
$references = @($referenceFiles | ForEach-Object { if (!(Test-Path -LiteralPath $_ -PathType Leaf)) { throw "Missing reference: $_" }; "/r:$_" })
$compiler = Join-Path $SdkRoot 'Roslyn/bincore/csc.dll'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) { throw "Missing Roslyn compiler: $compiler" }
$work = Join-Path $PSScriptRoot '.build'
$package = Join-Path $PSScriptRoot 'dist/Codex.RadialMenuLightFix-1.0.0'
$plugins = Join-Path $package 'BepInEx/plugins'
$sources = Join-Path $package 'source'
foreach ($folder in @($work, $plugins, $sources)) { New-Item -ItemType Directory -Path $folder -Force | Out-Null }
$output = Join-Path $plugins 'Codex.RadialMenuLightFix.dll'
$oldEnv = @{}
foreach ($name in @('TEMP','TMP','DOTNET_CLI_HOME','DOTNET_SKIP_FIRST_TIME_EXPERIENCE','DOTNET_CLI_TELEMETRY_OPTOUT')) { $oldEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
try {
    $env:TEMP = $work
    $env:TMP = $work
    $env:DOTNET_CLI_HOME = $work
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $arguments = @('/nologo','/noconfig','/nostdlib+','/target:library','/optimize+','/warn:4','/warnaserror+','/deterministic+','/langversion:6',"/pathmap:$PSScriptRoot=/_/Codex.RadialMenuLightFix", "/out:$output")
    $arguments += $references
    $arguments += @((Join-Path $PSScriptRoot 'RadialLightFix.cs'), (Join-Path $PSScriptRoot 'AssemblyInfo.cs'))
    $messages = & dotnet exec $compiler @arguments 2>&1
    $exit = $LASTEXITCODE
    @($messages | ForEach-Object { $_.ToString() }) | Set-Content -LiteralPath (Join-Path $work 'compile.log') -Encoding UTF8
    $messages | Write-Output
    if ($exit -ne 0) { throw "Plugin compilation failed: $exit" }
}
finally {
    foreach ($name in $oldEnv.Keys) { [Environment]::SetEnvironmentVariable($name, $oldEnv[$name], 'Process') }
}
$identity = [Reflection.AssemblyName]::GetAssemblyName($output)
if ($identity.Name -ne 'Codex.RadialMenuLightFix' -or $identity.Version.ToString() -ne '1.0.0.0') { throw 'Unexpected deployable assembly identity' }
$sourceNames = @('RadialLightFix.cs','AssemblyInfo.cs','source-lock.json','build.ps1','verify-package.ps1','README.md','VALIDATION.md')
foreach ($name in $sourceNames) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $sources $name) -Force }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README.md') -Destination (Join-Path $package 'README.md') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'verify-package.ps1') -Destination (Join-Path $package 'verify-package.ps1') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'VALIDATION.md') -Destination (Join-Path $package 'VALIDATION.md') -Force
$payloadNames = @('BepInEx/plugins/Codex.RadialMenuLightFix.dll','README.md','verify-package.ps1','VALIDATION.md') + @($sourceNames | ForEach-Object { "source/$_" })
$payload = @($payloadNames | Sort-Object | ForEach-Object { [ordered]@{ path=$_; sha256=(Sha (Join-Path $package $_)); bytes=(Get-Item -LiteralPath (Join-Path $package $_)).Length } })
$manifest = [ordered]@{
    name='Radial Menu KKS Light Fix'; version='1.0.0'; status='release-build-awaiting-final-cold-start'
    plugin_guid='codex.radialmenu.lightfix'; dependency_guid='com.yourname.radialmenu'; process='CharaStudio'
    incompatible_guids=@('local.studiofocus.radial-light-fix')
    runtime_executed=$false; installed=$false; prior_candidate_runtime_AB='passed'
    runtime_AB_candidate_sha256='043acee9199a6cbbfb39358d397917d3033b85f3873f3f9966d409d646811177'
    upstream=$lock.upstream; sources=$lock.sources
    compiler=[ordered]@{sdk=(Split-Path $SdkRoot -Leaf); sha256=(Sha $compiler); deterministic=$true; language='C# 6'; warnings_as_errors=$true}
    references=@($referenceFiles | ForEach-Object { [ordered]@{ name=(Split-Path $_ -Leaf); sha256=(Sha $_) } })
    files=$payload
}
JsonFile (Join-Path $package 'package-manifest.json') $manifest
$archiveNames = $payloadNames + @('package-manifest.json')
$sums = @($archiveNames | Sort-Object | ForEach-Object { (Sha (Join-Path $package $_)) + '  ' + $_ })
$sums | Set-Content -LiteralPath (Join-Path $package 'SHA256SUMS.txt') -Encoding ASCII
& (Join-Path $PSScriptRoot 'verify-package.ps1') -PackageRoot $package -GameRoot $GameRoot
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zipPath = Join-Path $PSScriptRoot 'dist/Codex.RadialMenuLightFix-1.0.0.zip'
$stream = [IO.File]::Open($zipPath, [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::None)
try {
    $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
    try {
        foreach ($relative in (($archiveNames + @('SHA256SUMS.txt')) | Sort-Object)) {
            $entry = $zip.CreateEntry($relative, [IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
            $target = $entry.Open()
            try { $sourceStream = [IO.File]::OpenRead((Join-Path $package $relative)); try { $sourceStream.CopyTo($target) } finally { $sourceStream.Dispose() } }
            finally { $target.Dispose() }
        }
    }
    finally { $zip.Dispose() }
}
finally { $stream.Dispose() }
$zipHash = Sha $zipPath
($zipHash + '  Codex.RadialMenuLightFix-1.0.0.zip') | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'dist/Codex.RadialMenuLightFix-1.0.0.zip.sha256') -Encoding ASCII
JsonFile (Join-Path $PSScriptRoot 'build-result.json') ([ordered]@{
    compiled=$true; runtime_executed=$false; installed=$false; assembly=$identity.FullName
    source_sha256=(Sha (Join-Path $PSScriptRoot 'RadialLightFix.cs')); dll_sha256=(Sha $output)
    zip_sha256=$zipHash; package='dist/Codex.RadialMenuLightFix-1.0.0.zip'; prior_candidate_runtime_AB='passed'
})
Write-Output 'Release 1.0.0 packaged and hash-verified. No lab/daily installation; final cold start pending.'
