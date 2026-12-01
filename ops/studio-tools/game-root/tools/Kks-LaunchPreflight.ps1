[CmdletBinding()]
param(
    [string]$GameRoot = (Split-Path $PSScriptRoot -Parent),
    [string]$InstallRoot = $GameRoot,
    [ValidateSet('InitSetting.exe','CharaStudio.exe','KoikatsuSunshine.exe','KoikatsuSunshine_VR.exe')]
    [string[]]$Entry = @('CharaStudio.exe'),
    [switch]$CheckOnly
)
$ErrorActionPreference = 'Stop'
$pins = @{
    'InitSetting.exe' = '47494e4476b21badfc5f1765fb84651dba90d4d24dd52b66332823526566a113'
    'CharaStudio.exe' = 'c2c39a809e308c809f4143ff2a175f2d9b4c58d7997cafb9546132e796a957d3'
    'KoikatsuSunshine.exe' = '738755c7d380c6635ffbd55b1ee6b193f776e06d3bbddbc9ec49d7bba20e0d54'
    'KoikatsuSunshine_VR.exe' = '738755c7d380c6635ffbd55b1ee6b193f776e06d3bbddbc9ec49d7bba20e0d54'
    'UnityPlayer.dll' = '0d1c5b318c1e77cbb845b77b65e7bcd5bd86248467267e1f02ea5d0e1d10de2f'
}
$anchor = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent)).TrimEnd('\')
$root = [IO.Path]::GetFullPath($GameRoot).TrimEnd('\')
$install = [IO.Path]::GetFullPath($InstallRoot).TrimEnd('\')
if ($root -ne $anchor -or ($install -ne $root -and !$install.StartsWith("$root\.scratch\", [StringComparison]::OrdinalIgnoreCase))) {
    throw 'Expected this game installation or a private copy in its .scratch directory.'
}
function Assert-PlainPath([string]$path) {
    for ($p = $path; $p; $p = [IO.Path]::GetDirectoryName($p)) {
        if (([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Refusing a link or junction in the launch path: $p"
        }
        if ($p -eq $root) { return }
    }
    throw "Path is not under the game root: $path"
}
function Get-KksDigest($stream) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $stream.Position = 0; return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant() }
    finally { $sha.Dispose() }
}
function Read-KksLabel($stream) {
    $label = [KksFileSecurity]::Descriptor($stream.SafeFileHandle,16)
    # LABEL_SECURITY_INFORMATION can render an absent mandatory label as a null SACL.
    if ($label -cin @('S:NO_ACCESS_CONTROL','S:AINO_ACCESS_CONTROL')) { return 'implicit-medium' }
    if ($label -notmatch '\(' -and $label -match '^(S:[A-Z]*)?$') { return 'implicit-medium' }
    if ($label -cmatch '^S:[A-Z]*\(ML;[A-Z]*;NW;;;ME\)$') { return 'medium' }
    if ($label -cmatch '^S:[A-Z]*\(ML;ID;NW;;;LW\)$') { return 'inherited-low' }
    throw "Unrecognized or intentionally assigned mandatory label; review it manually: $label"
}
if (-not ('KksFileSecurity' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'KksFileSecurity.cs') }
$dll = Join-Path $install 'UnityPlayer.dll'
Assert-PlainPath $dll
if ((Get-FileHash -LiteralPath $dll).Hash -ne $pins['UnityPlayer.dll']) { throw "Unexpected UnityPlayer.dll in $install. No repair attempted." }
$handles = @{}
try {
    # Check every selected binary before changing any of them; keep their identities stable throughout.
    $targets = foreach ($name in ($Entry | Select-Object -Unique)) {
        $file = Join-Path $install $name
        Assert-PlainPath $file
        $stream = [IO.File]::Open($file, 'Open', 'Read', 'Read')
        $handles[$name] = $stream
        $digest = Get-KksDigest $stream
        if ($digest -ne $pins[$name]) { throw "Unexpected $name hash. Verify the new build before changing the launch manifest." }
        $initial = Read-KksLabel $stream
        if ($initial -eq 'inherited-low' -and [KksFileSecurity]::Links($stream.SafeFileHandle) -ne 1) {
            throw "Refusing to relabel a hard-linked executable: $file"
        }
        [pscustomobject]@{ Name=$name; File=$file; Hash=$digest; Before=$initial }
    }
    foreach ($t in $targets) {
        $stream = $handles[$t.Name]
        $after = $t.Before; $action = 'unchanged'; $receipt = $null
        if ($t.Before -eq 'inherited-low') {
            $action = 'repair-needed'
            if (!$CheckOnly) {
                $security = [KksFileSecurity]::Descriptor($stream.SafeFileHandle,7)
                $history = Join-Path $root '.scratch\launch-preflight'
                foreach ($dir in @((Join-Path $root '.scratch'),$history)) {
                    if (!(Test-Path -LiteralPath $dir)) { [IO.Directory]::CreateDirectory($dir) | Out-Null }
                    Assert-PlainPath $dir
                }
                $receipt = Join-Path $history (([Guid]::NewGuid()).ToString('N') + '.before.json')
                $record = [ordered]@{ file=$t.File; sha256=$t.Hash; utc=[DateTime]::UtcNow.ToString('o')
                    ownerGroupDacl=$security; label=[KksFileSecurity]::Descriptor($stream.SafeFileHandle,16) }
                [IO.File]::WriteAllText($receipt, ($record | ConvertTo-Json))
                $icacls = Join-Path ([Environment]::SystemDirectory) 'icacls.exe'
                $out = & $icacls $t.File /setintegritylevel M 2>&1
                if ($LASTEXITCODE -ne 0) { throw "Windows could not repair $($t.File): $out. Backup: $receipt" }
                $after = Read-KksLabel $stream
                if ($after -ne 'medium' -or [KksFileSecurity]::Descriptor($stream.SafeFileHandle,7) -cne $security -or (Get-KksDigest $stream) -ne $t.Hash) {
                    throw "Post-repair validation failed; launch stopped. Backup: $receipt"
                }
                $action = 'repaired'
            }
        }
        [pscustomobject]@{ entry=$t.Name; path=$t.File; sha256=$t.Hash; before=$t.Before; after=$after; action=$action; backup=$receipt }
    }
} finally { foreach ($h in $handles.Values) { $h.Dispose() } }
