# Poe os PROPRIOS instaladores em dia antes de instalar qualquer programa:
#   - Microsoft.DesktopAppInstaller  = o winget
#   - Microsoft.WindowsStore         = o cliente da Loja (a fonte msstore)
#
# Roda no Windows PowerShell 5.1. Reporta linhas ASCII "SLT-..." interpretadas
# por LojaAppInstaller (LojaMicrosoft.cs), com deteccao de travamento por item,
# retomada automatica e telemetria de bytes/estado.

$ErrorActionPreference = 'Stop'
try {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $null = [Windows.ApplicationModel.Store.Preview.InstallControl.AppInstallManager, Windows.ApplicationModel.Store.Preview.InstallControl, ContentType = WindowsRuntime]
    $asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
            $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and
            $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]

    function Await($op, $tipo) {
        $t = $asTaskGeneric.MakeGenericMethod($tipo).Invoke($null, @($op))
        $null = $t.Wait(-1)
        return $t.Result
    }

    Write-Output 'SLT-INICIO'
    $mgr = New-Object -TypeName Windows.ApplicationModel.Store.Preview.InstallControl.AppInstallManager
    $tipoItem = [Windows.ApplicationModel.Store.Preview.InstallControl.AppInstallItem]

    $alvos = @(
        'Microsoft.DesktopAppInstaller_8wekyb3d8bbwe',
        'Microsoft.WindowsStore_8wekyb3d8bbwe'
    )

    $atualizados = 0
    $erros = 0
    $limite = (Get-Date).AddMinutes(10)

    foreach ($familia in $alvos) {
        Write-Output ('SLT-ALVO:' + $familia)
        $concluidoAlvo = $false

        for ($tentativa = 1; $tentativa -le 2 -and -not $concluidoAlvo; $tentativa++) {
            $item = $null
            try {
                $item = Await ($mgr.UpdateAppByPackageFamilyNameAsync($familia)) $tipoItem
            }
            catch {
                Write-Output ('SLT-ERRO:' + $familia + ':' + $_.Exception.GetType().Name)
                $erros++
                $concluidoAlvo = $true
                break
            }

            if ($null -eq $item) {
                if ($tentativa -eq 1) { Write-Output ('SLT-SEM:' + $familia) }
                else { Write-Output ('SLT-OK:' + $familia); $atualizados++ }
                $concluidoAlvo = $true
                break
            }

            $ultimoEstado = ''
            $ultimoPct = -1
            $ultimosBytes = [int64]-1
            $ultimaMudanca = Get-Date
            $ultimoRestart = [DateTime]::MinValue

            while ($true) {
                $agora = Get-Date
                $st = $null
                $erroSt = $false
                try { $st = $item.GetCurrentStatus() } catch { $erroSt = $true }
                if ($null -eq $st -and -not $erroSt) {
                    Write-Output ('SLT-OK:' + $familia)
                    $atualizados++
                    $concluidoAlvo = $true
                    break
                }
                if ($erroSt) {
                    if (($agora - $ultimaMudanca).TotalSeconds -ge 20) {
                        Write-Output ('SLT-OK:' + $familia)
                        $atualizados++
                        $concluidoAlvo = $true
                        break
                    }
                    Start-Sleep -Seconds 2
                    continue
                }

                $es = [string]$st.InstallState
                if ($es -eq 'Completed') {
                    Write-Output ('SLT-OK:' + $familia)
                    $atualizados++
                    $concluidoAlvo = $true
                    break
                }
                if ($es -eq 'Error' -or $es -eq 'Canceled') {
                    if ($tentativa -lt 2) {
                        Write-Output ('SLT-RETRY:' + $familia + ':' + $es + ':' + $tentativa)
                        Start-Sleep -Seconds 4
                        break
                    }
                    Write-Output ('SLT-ERRO:' + $familia + ':' + $es)
                    $erros++
                    $concluidoAlvo = $true
                    break
                }

                if ($es -eq 'Paused' -or $es -eq 'PausedWiFiRecommended' -or $es -eq 'ReadyToDownload') {
                    if (($agora - $ultimoRestart).TotalSeconds -ge 15) {
                        $ultimoRestart = $agora
                        try { $item.Restart() } catch { }
                    }
                }

                $pct = 0
                try { $pct = [int][Math]::Floor([double]$st.PercentComplete) } catch { }
                $bytesB = [int64]0
                $bytesT = [int64]0
                try { $bytesB = [int64]$st.BytesDownloaded } catch { }
                try { $bytesT = [int64]$st.DownloadSizeInBytes } catch { }

                if ($es -ne $ultimoEstado -or $pct -ne $ultimoPct -or $bytesB -ne $ultimosBytes) {
                    $ultimoEstado = $es
                    $ultimoPct = $pct
                    $ultimosBytes = $bytesB
                    $ultimaMudanca = $agora
                }

                Write-Output ('SLT-ITEM:' + $pct + ':' + $familia + ':' + $es + ':' + $bytesB + ':' + $bytesT)

                $paradoSeg = [int](($agora - $ultimaMudanca).TotalSeconds)
                if ($paradoSeg -ge 150) {
                    try { $item.Cancel() } catch { }
                    if ($tentativa -lt 2) {
                        Write-Output ('SLT-RETRY:' + $familia + ':' + $es + ':' + $tentativa)
                        Start-Sleep -Seconds 4
                        break
                    }
                    Write-Output ('SLT-ERRO:' + $familia + ':TempoSemAvanco')
                    $erros++
                    $concluidoAlvo = $true
                    break
                }

                if ($agora -gt $limite) {
                    try { $item.Cancel() } catch { }
                    Write-Output ('SLT-ERRO:' + $familia + ':Tempo')
                    $erros++
                    $concluidoAlvo = $true
                    break
                }
                Start-Sleep -Milliseconds 1500
            }
        }
    }

    Write-Output ('SLT-FIM:' + $atualizados + ':' + $erros)
    exit 0
}
catch {
    Write-Output ('SLT-FALHA:' + $_.Exception.Message)
    exit 1
}
