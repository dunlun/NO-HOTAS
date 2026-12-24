param([string]$Game = 'E:\SteamLibrary\steamapps\common\Nuclear Option')
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot\build.ps1" -Game $Game
[void][Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$Game\BepInEx\core\Mono.Cecil.dll"))
$gameAsm = [Mono.Cecil.AssemblyDefinition]::ReadAssembly("$Game\NuclearOption_Data\Managed\Assembly-CSharp.dll")
try {
    $method = $gameAsm.MainModule.GetType('PilotPlayerState').Methods | Where-Object Name -eq PlayerControls
    $il = $method.Body.Instructions
    $hits = @($il | Where-Object { $_.OpCode.Name -eq 'ldstr' -and $_.Operand -eq 'Countermeasures' -and
        $_.Next.Operand.FullName -eq 'System.Boolean Rewired.Player::GetButton(System.String)' })
    if ($hits.Count -ne 1) { throw "Expected one trigger query, found $($hits.Count)" }
    Write-Output 'Pilot trigger query matched once.'
    $menu = $gameAsm.MainModule.GetType('SettingsMenu')
    $tab = $gameAsm.MainModule.GetType('SettingsMenuButton')
    $open = $menu.Methods | Where-Object Name -eq OpenMenu
    if ('Start' -notin $menu.Methods.Name -or $open.Parameters[0].ParameterType.FullName -ne 'SettingsMenuButton' -or
        'MenuPrefab' -notin $tab.Fields.Name -or 'menu' -notin $tab.Fields.Name) { throw 'Settings API changed' }
    $plugin = [Mono.Cecil.AssemblyDefinition]::ReadAssembly("$PSScriptRoot\bin\BepInEx\plugins\NO-HOTAS\NoHotas.dll")
    try {
        $methods = $plugin.MainModule.GetType('NoHotas.Plugin').Methods.Name
        if ('AddTab' -notin $methods -or 'OnGUI' -in $methods -or
            'UnityEngine.IMGUIModule' -in $plugin.MainModule.AssemblyReferences.Name) { throw 'Unexpected UI build' }
        Write-Output 'Settings API matched; plugin has no IMGUI dependency.'
    } finally { $plugin.Dispose() }
} finally { $gameAsm.Dispose() }
$exe = "$PSScriptRoot\bin\Checks.exe"
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$exe" "$PSScriptRoot\Runtime\Direct.cs" "$PSScriptRoot\Tests.cs"
if ($LASTEXITCODE) { throw 'Test compilation failed' }
& $exe
if ($LASTEXITCODE) { throw 'Simulation failed' }
