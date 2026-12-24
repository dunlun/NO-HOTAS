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
} finally { $gameAsm.Dispose() }
$exe = "$PSScriptRoot\bin\Checks.exe"
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$exe" "$PSScriptRoot\Runtime\Direct.cs" "$PSScriptRoot\Tests.cs"
if ($LASTEXITCODE) { throw 'Test compilation failed' }
& $exe
if ($LASTEXITCODE) { throw 'Simulation failed' }
