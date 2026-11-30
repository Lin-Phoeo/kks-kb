param([string]$Game = (Resolve-Path "$PSScriptRoot/../..").Path)
$ErrorActionPreference = 'Stop'
$managed = Join-Path $Game 'CharaStudio_Data/Managed'
$assemblies = 'mscorlib','netstandard','System','System.Core','UnityEngine','UnityEngine.CoreModule','UnityEngine.UI','UnityEngine.UIModule','UnityEngine.TextRenderingModule','Unity.TextMeshPro','Assembly-CSharp'
$refs = @($assemblies | ForEach-Object { "/r:$managed\$_.dll" })
$refs += "/r:$Game\BepInEx\core\BepInEx.dll", "/r:$Game\BepInEx\core\0Harmony.dll"
$compiler = "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
& $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /codepage:65001 @refs "/out:$PSScriptRoot\KKS.StudioItemSort.dll" "$PSScriptRoot\ItemSort.cs"
exit $LASTEXITCODE
