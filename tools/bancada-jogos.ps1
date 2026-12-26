# Instala de verdade itens do catalogo pelo codigo do AutoInstall.
# SO para maquina descartavel (CI ou VM): os programas ficam instalados.
param([Parameter(Mandatory)][string[]]$Chaves, [switch]$MaquinaDescartavel)
$ErrorActionPreference = 'Stop'
if (-not $MaquinaDescartavel -and -not $env:GITHUB_ACTIONS) { throw 'Use apenas em maquina descartavel (-MaquinaDescartavel).' }
$Chaves = $Chaves | ForEach-Object { $_ -split '[,\s]+' } | Where-Object { $_ }
$exe = Join-Path (Split-Path $PSScriptRoot -Parent) 'bin\AutoInstall.exe'
[void][Reflection.Assembly]::LoadFrom($exe)
$log = [Action[string]] { param($l) Write-Host "    $l" }
$inst = New-Object AutoInstall.InstaladorApps
Write-Host "winget: $($inst.Garantir($log))"
$falhas = 0
$linhas = foreach ($c in $Chaves) {
    $app = [AutoInstall.Catalogo]::Achar($c)
    if ($null -eq $app) { throw "Chave inexistente: $c" }
    Write-Host "== $c"
    $t = [Diagnostics.Stopwatch]::StartNew()
    $r = $inst.Instalar($app, 'C', $log, $null)
    $ok = $r.Status -notlike 'falhou*'
    if (-not $ok) { $falhas++ }
    "{0} | {1} | {2} | {3:N0} s" -f $c, $r.Status, $r.Versao, $t.Elapsed.TotalSeconds
}
Write-Host "`n==== RESULTADO ===="; $linhas | ForEach-Object { Write-Host $_ }
$pasta = [AutoInstall.ClienteJogos]::PastaAtalhos()
if (Test-Path $pasta) {
    Write-Host "`n==== ATALHOS ===="
    $sh = New-Object -ComObject WScript.Shell
    Get-ChildItem $pasta | ForEach-Object {
        if ($_.Extension -eq '.lnk') { $a = $sh.CreateShortcut($_.FullName); Write-Host "$($_.Name): $($a.TargetPath) $($a.Arguments)" }
        else { Write-Host "$($_.Name): $((Get-Content $_.FullName)[1])" }
    }
}
Write-Host "`n==== ROBLOX ===="
foreach ($k in 'HKLM:\SOFTWARE','HKLM:\SOFTWARE\WOW6432Node','HKCU:\SOFTWARE') {
    Get-ChildItem "$k\Microsoft\Windows\CurrentVersion\Uninstall" -ErrorAction SilentlyContinue | Get-ItemProperty |
        Where-Object { $_.DisplayName -match 'Roblox|BlueStacks|Play Games|Epic|Luanti|SuperTux|Pok|Minecraft' } |
        ForEach-Object { Write-Host "$k | $($_.PSChildName) | $($_.DisplayName) | $($_.DisplayVersion)" }
}
Get-ChildItem "$env:LOCALAPPDATA\Roblox\Versions", "${env:ProgramFiles(x86)}\Roblox\Versions" -Recurse -Filter RobloxPlayerBeta.exe -ErrorAction SilentlyContinue | ForEach-Object { Write-Host $_.FullName }
Get-Process | Where-Object { $_.ProcessName -match 'Roblox|HD-|Epic|PlayGames' } | ForEach-Object { Write-Host "aberto: $($_.ProcessName)" }
if (Test-Path "$env:ProgramData\BlueStacks_nxt\bluestacks.conf") { Select-String -Path "$env:ProgramData\BlueStacks_nxt\bluestacks.conf" -Pattern '^bst\.instance\.' | Select-Object -First 2 | ForEach-Object { Write-Host $_.Line } }
Write-Host "Falhas: $falhas"
exit $falhas
