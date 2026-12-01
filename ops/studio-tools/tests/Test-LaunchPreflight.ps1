[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne 'Win32NT') { throw 'This regression requires Windows and an NTFS temporary directory.' }

function Get-MandatoryLabel([string]$Path) {
    $handle = [IO.File]::OpenRead($Path)
    try { [KksFileSecurity]::Descriptor($handle.SafeFileHandle, 16) }
    finally { $handle.Dispose() }
}

function Assert-Refused([string]$ScriptPath, [string]$Entry, [string]$Reason) {
    try { $null = & $ScriptPath -Entry $Entry }
    catch {
        if ($_.Exception.Message.StartsWith($Reason, [StringComparison]::Ordinal)) { return }
        throw
    }
    throw "Preflight accepted the fixture for $Entry."
}

$packageTools = Join-Path (Split-Path $PSScriptRoot -Parent) 'game-root\tools'
$temp = Get-Item -LiteralPath ([IO.Path]::GetTempPath())
$name = 'kks-preflight-' + [Guid]::NewGuid().ToString('N')
$fixture = New-Item -ItemType Directory -Path (Join-Path $temp.FullName $name)
try {
    $game = (New-Item -ItemType Directory -Path (Join-Path $fixture.FullName 'synthetic game')).FullName
    $tools = (New-Item -ItemType Directory -Path (Join-Path $game 'tools')).FullName
    foreach ($file in 'Kks-LaunchPreflight.ps1', 'KksFileSecurity.cs') {
        Copy-Item -LiteralPath (Join-Path $packageTools $file) -Destination $tools
    }
    $preflight = Join-Path $tools 'Kks-LaunchPreflight.ps1'
    $dll = Join-Path $game 'UnityPlayer.dll'
    [IO.File]::WriteAllText($dll, 'synthetic Unity dependency')
    Assert-Refused $preflight 'InitSetting.exe' 'Unexpected UnityPlayer.dll in '

    # Bind only the DLL dependency to fixture bytes. The original EXE pins and hash comparisons run as shipped.
    $source = [IO.File]::ReadAllText($preflight)
    $dllPin = [regex]"(?m)^([ \t]*'UnityPlayer\.dll'[ \t]*=[ \t]*)'[0-9a-fA-F]{64}'(?=\r?$)"
    if ($dllPin.Matches($source).Count -ne 1) { throw 'Expected one UnityPlayer.dll pin in the shipped manifest.' }
    $fixtureHash = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash.ToLowerInvariant()
    $fixturePreflight = Join-Path $tools 'Fixture-Preflight.ps1'
    [IO.File]::WriteAllText($fixturePreflight, $dllPin.Replace($source, ('${1}' + "'$fixtureHash'")))

    $stubSource = Join-Path $fixture.FullName 'Fixture.cs'
    $stubExe = Join-Path $fixture.FullName 'Fixture.exe'
    [IO.File]::WriteAllText($stubSource, 'class Fixture { static void Main() {} }')
    $framework = Get-ItemPropertyValue -LiteralPath 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -Name InstallPath
    & (Join-Path $framework 'csc.exe') /nologo /target:exe "/out:$stubExe" $stubSource
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the inert test executable.' }
    $stubBytes = [IO.File]::ReadAllBytes($stubExe)
    $stubHash = (Get-FileHash -LiteralPath $stubExe).Hash

    # A label-only descriptor may explicitly report NO_ACCESS_CONTROL after a local label is removed.
    $knownExe = Join-Path $game 'CharaStudio.exe'
    [IO.File]::WriteAllBytes($knownExe, $stubBytes)
    if (-not ('LaunchFixtureSecurity' -as [type])) {
        Add-Type -TypeDefinition @'
using System.Runtime.InteropServices;
public static class LaunchFixtureSecurity {
    [DllImport("advapi32.dll", EntryPoint="SetFileSecurityW", CharSet=CharSet.Unicode, SetLastError=true)]
    public static extern bool SetFileSecurity(string path, uint information, byte[] descriptor);
}
'@
    }
    $sd = [Security.AccessControl.RawSecurityDescriptor]::new('S:')
    $buffer = New-Object byte[] $sd.BinaryLength
    $sd.GetBinaryForm($buffer, 0)
    if (-not [LaunchFixtureSecurity]::SetFileSecurity($knownExe, 16, $buffer)) {
        throw "Could not create null-label fixture: $([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
    }
    $labelBefore = Get-MandatoryLabel $knownExe
    if ($labelBefore -cnotmatch 'NO_ACCESS_CONTROL$') { throw "Unexpected fixture label: $labelBefore" }
    $entryPin = [regex]"(?m)^([ \t]*'CharaStudio\.exe'[ \t]*=[ \t]*)'[0-9a-fA-F]{64}'(?=\r?$)"
    $pinnedSource = [IO.File]::ReadAllText($fixturePreflight)
    if ($entryPin.Matches($pinnedSource).Count -ne 1) { throw 'Expected one Studio entry pin.' }
    $knownPreflight = Join-Path $tools 'Known-Preflight.ps1'
    [IO.File]::WriteAllText($knownPreflight, $entryPin.Replace($pinnedSource, ('${1}' + "'$stubHash'")))
    $result = & $knownPreflight -Entry 'CharaStudio.exe'
    if ($result.before -ne 'implicit-medium' -or $result.action -ne 'unchanged' -or (Get-MandatoryLabel $knownExe) -cne $labelBefore) {
        throw 'Preflight did not preserve the default label on a known executable.'
    }

    # Create new files after setting inheritance. Explicit Low follows a different preflight branch.
    & (Join-Path ([Environment]::SystemDirectory) 'icacls.exe') $game /setintegritylevel '(OI)(CI)L' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not set Low inheritance on the synthetic game directory.' }
    $userData = (New-Item -ItemType Directory -Path (Join-Path $game 'UserData')).FullName
    $sentinel = Join-Path $userData 'InitSetting.exe'
    [IO.File]::WriteAllText($sentinel, 'synthetic user data')
    $sentinelHash = (Get-FileHash -LiteralPath $sentinel).Hash
    $guard = [IO.File]::Open($sentinel, 'Open', 'Read', 'None')
    try {
        foreach ($entry in 'InitSetting.exe', 'CharaStudio.exe', 'KoikatsuSunshine.exe', 'KoikatsuSunshine_VR.exe') {
            $file = Join-Path $game $entry
            [IO.File]::WriteAllBytes($file, $stubBytes)
            $before = Get-MandatoryLabel $file
            if ($before -cnotmatch '\(ML;ID;NW;;;LW\)$') { throw "$entry did not inherit Low integrity." }
            Assert-Refused $fixturePreflight $entry "Unexpected $entry hash."
            if ((Get-MandatoryLabel $file) -cne $before -or (Get-FileHash -LiteralPath $file).Hash -ne $stubHash) {
                throw "Preflight changed the label or contents of unknown $entry."
            }
        }
    } finally { $guard.Dispose() }
    if ((Get-FileHash -LiteralPath $sentinel).Hash -ne $sentinelHash) { throw 'Synthetic user data changed.' }
    if (Test-Path -LiteralPath (Join-Path $game '.scratch\launch-preflight')) { throw 'Unexpected repair history.' }
} finally {
    $target = Get-Item -LiteralPath $fixture.FullName
    if ($target.Parent.FullName.TrimEnd('\') -ne $temp.FullName.TrimEnd('\') -or $target.Name -cne $name -or
            $target.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected fixture location during cleanup.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
Write-Output 'PASS: default local label accepted on a known executable; unknown DLL and all four EXE identities rejected; synthetic user data preserved.'
