[CmdletBinding()]
param([ValidateSet('Launcher','Studio','DX12')][string]$Mode = 'Launcher')
$ErrorActionPreference = 'Stop'
$game = Split-Path $PSScriptRoot -Parent
try {
    $entries = @('CharaStudio.exe')
    $binary = 'CharaStudio.exe'
    if ($Mode -eq 'Launcher') {
        # InitSetting launches these children directly, without returning to this wrapper.
        $binary = 'InitSetting.exe'
        $entries = @('InitSetting.exe','CharaStudio.exe')
        foreach ($optional in 'KoikatsuSunshine.exe','KoikatsuSunshine_VR.exe') {
            if (Test-Path -LiteralPath (Join-Path $game $optional)) { $entries += $optional }
        }
    }
    & (Join-Path $PSScriptRoot 'Kks-LaunchPreflight.ps1') -GameRoot $game -Entry $entries | Out-Null
    $launch = @{ FilePath=(Join-Path $game $binary); WorkingDirectory=$game }
    if ($Mode -eq 'DX12') { $launch.ArgumentList = '-force-d3d12' }
    Start-Process @launch
} catch {
    Add-Type -AssemblyName System.Windows.Forms
    [Windows.Forms.MessageBox]::Show($_.Exception.Message,'KKS launch check','OK','Error') | Out-Null
    exit 1
}
