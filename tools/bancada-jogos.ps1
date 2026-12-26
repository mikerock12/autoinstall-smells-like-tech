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
Write-Host "`n==== REGISTRO E DISCO ===="
foreach ($k in 'HKLM:\SOFTWARE','HKLM:\SOFTWARE\WOW6432Node','HKCU:\SOFTWARE') {
    Get-ChildItem "$k\Microsoft\Windows\CurrentVersion\Uninstall" -ErrorAction SilentlyContinue | Get-ItemProperty |
        Where-Object { $_.DisplayName -match 'Roblox|BlueStacks|Play Games|Epic|Luanti|SuperTux|Pok|Minecraft|Riot|League|VALORANT|osu' } |
        ForEach-Object { Write-Host "$k | $($_.PSChildName) | $($_.DisplayName) | $($_.DisplayVersion) | $($_.InstallLocation) | $($_.UninstallString)" }
}
foreach ($d in "$env:LOCALAPPDATA\Roblox", "${env:ProgramFiles(x86)}\Roblox", "$env:ProgramFiles\Roblox", 'C:\Riot Games', "$env:ProgramFiles\BlueStacks_nxt") {
    if (-not (Test-Path $d)) { continue }
    $arq = Get-ChildItem $d -Recurse -File -Force -ErrorAction SilentlyContinue
    Write-Host ("{0}: {1} arquivos, {2:N0} MB" -f $d, @($arq).Count, (($arq | Measure-Object Length -Sum).Sum / 1MB))
    $arq | Where-Object Extension -eq '.exe' | Select-Object -First 12 | ForEach-Object { Write-Host "    $($_.FullName)" }
}
Get-Process | Where-Object { $_.ProcessName -match 'Roblox|HD-|Epic|PlayGames|Riot|osu|Warframe|Minecraft|slt-' } | ForEach-Object { Write-Host "aberto: $($_.ProcessName) | $($_.MainWindowTitle)" }
if (Test-Path "$env:ProgramData\BlueStacks_nxt\bluestacks.conf") { Select-String -Path "$env:ProgramData\BlueStacks_nxt\bluestacks.conf" -Pattern '^bst\.instance\.' | Select-Object -First 2 | ForEach-Object { Write-Host $_.Line } }
if ($falhas) {
    Get-ChildItem "$env:LOCALAPPDATA\Packages\Microsoft.DesktopAppInstaller_8wekyb3d8bbwe\LocalState\DiagOutputDir" -Filter *.log -ErrorAction SilentlyContinue |
        Where-Object Name -match 'Pok|BlueStack|Roblox' | Select-Object -Last 1 | ForEach-Object {
            Write-Host "---- $($_.Name)"; $l = Get-Content $_.FullName; $n = ($l | Select-String 'Return value 3' | Select-Object -First 1).LineNumber; if ($n) { $l[([Math]::Max(0, $n - 14))..$n] | ForEach-Object { Write-Host "  $_" } }; $l | Select-String 'error|return value 3|1603|condition|failed' | Select-Object -First 30 | ForEach-Object { Write-Host $_.Line } }
}
Write-Host "Falhas: $falhas"
exit $falhas
