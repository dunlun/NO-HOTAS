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
        $type = $plugin.MainModule.GetType('NoHotas.Plugin')
        $button = $type.Methods | Where-Object Name -eq ButtonCell
        $ops = $button.Body.Instructions.Operand.FullName
        if (!($ops -match 'Button::get_onClick') -or !($ops -match 'UnityEvent::AddListener')) {
            throw 'Missing button click listener'
        }
        foreach ($row in 'GameRow','DirectRow','ModRow') {
            $callbacks = ($type.Methods | Where-Object Name -eq $row).Body.Instructions |
                Where-Object { $_.OpCode.Name -eq 'ldftn' }
            $capture = $callbacks | Where-Object { $_.Operand.Resolve().Body.Instructions.Operand.FullName -match 'Plugin::StartCapture' }
            if (!$capture) { throw "No capture callback for $row" }
        }
        Write-Output 'Binding button listeners and capture callbacks present.'
        if ($plugin.MainModule.AssemblyReferences.Name -match 'CNOEVIL|^Mirage|Steamworks') { throw 'Unexpected content/network dependency' }
        $calls = $plugin.MainModule.GetMemberReferences() | Where-Object { $_.DeclaringType.FullName -match '^(Mirage\.|Steamworks\.|NuclearOption\.Networking\.|ModLoaderDetector$)' }
        if ($calls) { throw "Unexpected network or loader API: $calls" }
        Write-Output 'No CNO-EVIL assembly dependency or direct network/loader detection calls.'
    } finally { $plugin.Dispose() }
} finally { $gameAsm.Dispose() }
$cnoPath = "$Game\BepInEx\plugins\CNO-EVIL\CNOEVIL.dll"
if (Test-Path -LiteralPath $cnoPath) {
    $cno = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($cnoPath)
    try {
        $api = @{
            'Core.CountermeasureProgram' = 'Runs:Aircraft'
            'Core.DecoyDispenserSetup' = 'IsDecoyIndex:CountermeasureManager,Int32'
            'Patches.CountermeasureManager_NextCountermeasure_Patch' = 'Blocked:CountermeasureManager,Int32'
            'Config.CnoEvilConfig' = 'get_IsModActive:'
        }
        foreach ($type in $api.Keys) {
            $methodName,$argsExpected = $api[$type].Split(':')
            $method = $cno.MainModule.GetType("CnoEvil.$type").Methods | Where-Object Name -eq $methodName
            $signature = ($method.Parameters | ForEach-Object { $_.ParameterType.Name }) -join ','
            if (!$method.IsPublic -or !$method.IsStatic -or $method.ReturnType.Name -ne 'Boolean' -or
                $signature -ne $argsExpected) { throw "CNO-EVIL API mismatch: $type.$methodName" }
        }
        Write-Output 'Optional CNO-EVIL API matched.'
    } finally { $cno.Dispose() }
}
$exe = "$PSScriptRoot\bin\AdvancedChecks.exe"
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$exe" "$PSScriptRoot\Runtime\AdvancedModel.cs" "$PSScriptRoot\tests\AdvancedChecks.cs"
if ($LASTEXITCODE) { throw 'Advanced test compilation failed' }
& $exe
if ($LASTEXITCODE) { throw 'Advanced checks failed' }
$exe = "$PSScriptRoot\bin\ConfigurationChecks.exe"
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /nowarn:0649 /reference:System.Web.Extensions.dll "/out:$exe" "$PSScriptRoot\Runtime\AdvancedModel.cs" "$PSScriptRoot\Runtime\Configuration.cs" "$PSScriptRoot\tests\ConfigurationChecks.cs"
if ($LASTEXITCODE) { throw 'Backup test compilation failed' }
& $exe
if ($LASTEXITCODE) { throw 'Backup checks failed' }
$exe = "$PSScriptRoot\bin\DeviceChecks.exe"
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$exe" "$PSScriptRoot\Runtime\DeviceInput.cs" "$PSScriptRoot\Runtime\ModInput.cs" "$PSScriptRoot\tests\DeviceChecks.cs"
if ($LASTEXITCODE) { throw 'Device test compilation failed' }
& $exe
if ($LASTEXITCODE) { throw 'Device checks failed' }
$exe = "$PSScriptRoot\bin\Checks.exe"
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$exe" "$PSScriptRoot\Runtime\Direct.cs" "$PSScriptRoot\Runtime\Categories.cs" "$PSScriptRoot\tests\Tests.cs"
if ($LASTEXITCODE) { throw 'Test compilation failed' }
& $exe
if ($LASTEXITCODE) { throw 'Simulation failed' }
$exe = "$PSScriptRoot\bin\AirbrakeChecks.exe"
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$exe" "/reference:$Game\BepInEx\core\0Harmony.dll" "/reference:$Game\BepInEx\core\Mono.Cecil.dll" "$PSScriptRoot\tests\AirbrakeChecks.cs"
if ($LASTEXITCODE) { throw 'Airbrake test compilation failed' }
& $exe $Game "$PSScriptRoot\bin\BepInEx\plugins\NO-HOTAS\NoHotas.dll"
if ($LASTEXITCODE) { throw 'Airbrake checks failed' }
$exe = "$PSScriptRoot\bin\ModChecks.exe"
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$exe" "/reference:$Game\BepInEx\core\0Harmony.dll" "/reference:$Game\BepInEx\core\Mono.Cecil.dll" "$PSScriptRoot\tests\ModChecks.cs"
if ($LASTEXITCODE) { throw 'Mod button test compilation failed' }
& $exe $Game "$PSScriptRoot\bin\BepInEx\plugins\NO-HOTAS\NoHotas.dll"
if ($LASTEXITCODE) { throw 'Mod button checks failed' }
