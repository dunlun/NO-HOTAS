param([string]$Game = 'E:\SteamLibrary\steamapps\common\Nuclear Option')
$ErrorActionPreference = 'Stop'
$managed = "$Game\NuclearOption_Data\Managed"
$bep = "$Game\BepInEx"
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$modules = 'mscorlib','System','System.Core','netstandard','UnityEngine','UnityEngine.CoreModule',
    'UnityEngine.InputLegacyModule','UnityEngine.UI','UnityEngine.UIModule','UnityEngine.TextRenderingModule',
    'Unity.TextMeshPro','UnityEngine.TextCoreFontEngineModule','UnityEngine.TextCoreTextEngineModule',
    'Mirage','Mirage.SocketLayer','UniTask','Assembly-CSharp','Rewired_Core'
$refs = $modules | ForEach-Object { "/reference:$managed\$_.dll" }
$refs += "/reference:$bep\core\BepInEx.dll","/reference:$bep\core\0Harmony.dll","/reference:$bep\plugins\CNO-EVIL\CNOEVIL.dll"
$out = New-Item -ItemType Directory -Force "$PSScriptRoot\bin\BepInEx\plugins\NO-HOTAS"
$sources = (Get-ChildItem "$PSScriptRoot\Runtime\*.cs").FullName
& $compiler /nologo /noconfig /nostdlib /target:library /optimize+ /codepage:65001 "/out:$out\NoHotas.dll" @refs @sources
if ($LASTEXITCODE) { throw 'Build failed' }
Compress-Archive -Path "$PSScriptRoot\bin\BepInEx","$PSScriptRoot\README.md" -DestinationPath "$PSScriptRoot\NO-HOTAS-0.2.0-test.zip" -Force
