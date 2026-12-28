param([string]$Game = 'E:\SteamLibrary\steamapps\common\Nuclear Option')
$ErrorActionPreference = 'Stop'
$managed = "$Game\NuclearOption_Data\Managed"
$bep = "$Game\BepInEx"
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$modules = 'mscorlib','System','System.Core','netstandard','UnityEngine','UnityEngine.CoreModule',
    'UnityEngine.InputLegacyModule','UnityEngine.UI','UnityEngine.UIModule','UnityEngine.TextRenderingModule','UnityEngine.JSONSerializeModule',
    'Unity.TextMeshPro','UnityEngine.TextCoreFontEngineModule','UnityEngine.TextCoreTextEngineModule',
    'Mirage','Mirage.SocketLayer','UniTask','Assembly-CSharp','Assembly-CSharp-firstpass','Rewired_Core'
$refs = $modules | ForEach-Object { "/reference:$managed\$_.dll" }
$refs += "/reference:$bep\core\BepInEx.dll","/reference:$bep\core\0Harmony.dll"
$out = New-Item -ItemType Directory -Force "$PSScriptRoot\bin\BepInEx\plugins\NO-HOTAS"
$sources = (Get-ChildItem "$PSScriptRoot\Runtime\*.cs").FullName
& $compiler /nologo /noconfig /nostdlib /target:library /optimize+ /codepage:65001 "/out:$out\NoHotas.dll" @refs @sources
if ($LASTEXITCODE) { throw 'Build failed' }
Compress-Archive -Path "$PSScriptRoot\bin\BepInEx","$PSScriptRoot\README.md","$PSScriptRoot\docs" -DestinationPath "$PSScriptRoot\NO-HOTAS-0.14.0.zip" -Force
