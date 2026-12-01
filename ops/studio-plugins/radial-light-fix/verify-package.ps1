param([string]$PackageRoot = $PSScriptRoot, [string]$GameRoot = '')
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($PackageRoot).TrimEnd('\','/')
function Checked-Path([string]$Relative) {
    if ([IO.Path]::IsPathRooted($Relative)) { throw "Absolute package path: $Relative" }
    $path = [IO.Path]::GetFullPath((Join-Path $root $Relative))
    if (!$path.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw "Path outside package: $Relative" }
    return $path
}
function Sha([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
$sums = @{}
foreach ($line in (Get-Content -LiteralPath (Join-Path $root 'SHA256SUMS.txt'))) {
    if ($line -notmatch '^([0-9a-f]{64})  (.+)$') { throw "Invalid SHA256SUMS entry: $line" }
    $hash = $Matches[1]; $name = $Matches[2]
    if ($sums.ContainsKey($name)) { throw "Duplicate checksum path: $name" }
    if ((Sha (Checked-Path $name)) -ne $hash) { throw "Package hash mismatch: $name" }
    $sums[$name] = $hash
}
if (!$sums.ContainsKey('package-manifest.json')) { throw 'Manifest checksum missing' }
$manifest = Get-Content -LiteralPath (Join-Path $root 'package-manifest.json') -Raw | ConvertFrom-Json
foreach ($file in $manifest.files) {
    $path = Checked-Path $file.path
    if (!$sums.ContainsKey($file.path) -or $sums[$file.path] -ne $file.sha256 -or (Get-Item -LiteralPath $path).Length -ne $file.bytes) { throw "Manifest mismatch: $($file.path)" }
}
$lock = Get-Content -LiteralPath (Join-Path $root 'source/source-lock.json') -Raw | ConvertFrom-Json
foreach ($source in $lock.sources) {
    $entry = @($manifest.sources | Where-Object { $_.path -eq $source.path })
    if ($entry.Count -ne 1 -or $entry[0].sha256 -ne $source.sha256 -or (Sha (Checked-Path "source/$($source.path)")) -ne $source.sha256) { throw "Source lock mismatch: $($source.path)" }
}
if ($lock.upstream.sha256 -ne $manifest.upstream.sha256) { throw 'Upstream lock mismatch' }
if ($GameRoot) {
    $original = Join-Path $GameRoot $lock.upstream.path
    if ((Sha $original) -ne $lock.upstream.sha256) { throw 'Target original RadialMenu DLL hash does not match' }
}
$identity = [Reflection.AssemblyName]::GetAssemblyName((Checked-Path 'BepInEx/plugins/Codex.RadialMenuLightFix.dll'))
if ($identity.Name -ne 'Codex.RadialMenuLightFix' -or $identity.Version.ToString() -ne '1.0.0.0') { throw 'Unexpected plugin assembly identity' }
Write-Output "Verified $($sums.Count) checksums, locked sources and plugin identity. Read-only; no installation."
