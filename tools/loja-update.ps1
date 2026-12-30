# Atualiza TODOS os apps da Microsoft Store pela mesma via do botao
# "Atualizar todos" da Loja: API WinRT AppInstallManager.SearchForAllUpdatesAsync.
# Roda no Windows PowerShell 5.1. Reporta o andamento em linhas ASCII "SLT-..."
# interpretadas por LojaMicrosoft.cs:
#   SLT-INICIO | SLT-INFO:msg | SLT-TOTAL:n
#   SLT-ITEM:pctGeral:feitos:totalGeral:nome:estado:pctItem:bytesBaixados:bytesTotal:paradoSeg:tentativa
#   SLT-OK:app | SLT-RETRY:app:estado:tentativa | SLT-STALL:app:estado:pct
#   SLT-ERRO:app:estado | SLT-TEMPO | SLT-FIM:feitos:erros | SLT-FALHA:mensagem
#
# Possui deteccao de travamento por item (retoma itens pausados, reinicia e
# tenta novamente ate 2 vezes quando um item fica sem avanco, e pula o item
# travado para nunca prender o restante da fila por dezenas de minutos).

$ErrorActionPreference = 'Stop'
try {
    try {
        Get-CimInstance -Namespace 'Root\cimv2\mdm\dmmap' `
            -ClassName 'MDM_EnterpriseModernAppManagement_AppManagement01' -ErrorAction Stop |
            Invoke-CimMethod -MethodName UpdateScanMethod -ErrorAction Stop | Out-Null
    } catch { }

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

    function PrioridadeEstado($es) {
        switch ($es) {
            'Downloading' { return 5 }
            'Installing' { return 4 }
            'RestoringData' { return 4 }
            'Starting' { return 3 }
            'AcquiringLicense' { return 3 }
            'Paused' { return 2 }
            'ReadyToDownload' { return 2 }
            default { return 1 }
        }
    }

    Write-Output 'SLT-INICIO'
    $mgr = New-Object -TypeName Windows.ApplicationModel.Store.Preview.InstallControl.AppInstallManager
    $tipoLista = [System.Collections.Generic.IReadOnlyList[Windows.ApplicationModel.Store.Preview.InstallControl.AppInstallItem]]
    $tipoItem = [Windows.ApplicationModel.Store.Preview.InstallControl.AppInstallItem]

    $limite = (Get-Date).AddMinutes(45)
    $totalGeral = 0
    $feitosGeral = 0
    $errosGeral = 0
    $estourouTempo = $false
    $ignorados = @{}

    for ($verificacao = 1; $verificacao -le 3; $verificacao++) {
        Write-Output ('SLT-INFO:Verificacao ' + $verificacao + ': consultando o catalogo da Loja...')
        $itensBrutos = Await ($mgr.SearchForAllUpdatesAsync()) $tipoLista
        if ($null -eq $itensBrutos) { $itensBrutos = @() }

        $entradas = New-Object System.Collections.ArrayList
        $agoraInit = Get-Date
        foreach ($it in $itensBrutos) {
            $nome = ''
            try { $nome = [string]$it.PackageFamilyName } catch { }
            if ([string]::IsNullOrEmpty($nome)) {
                try { $nome = [string]$it.ProductId } catch { $nome = 'app' }
            }
            if ($ignorados.ContainsKey($nome)) { continue }
            $null = $entradas.Add(@{
                Item = $it
                Nome = $nome
                Concluido = $false
                UltimoEstado = ''
                UltimoPct = -1
                UltimosBytes = [int64]-1
                UltimaMudanca = $agoraInit
                Tentativas = 0
                UltimoRestart = [DateTime]::MinValue
            })
        }

        if ($entradas.Count -eq 0) {
            if ($totalGeral -eq 0 -and $verificacao -eq 1) {
                Write-Output 'SLT-INFO:Nada na primeira verificacao; conferindo de novo em 20 segundos...'
                Start-Sleep -Seconds 20
                continue
            }
            Write-Output 'SLT-INFO:Nova verificacao nao achou mais pendencias - Loja em dia.'
            break
        }

        $totalGeral += $entradas.Count
        Write-Output ('SLT-TOTAL:' + $totalGeral)

        $feitosAntes = $feitosGeral
        while ($true) {
            $agora = Get-Date
            $soma = 0.0
            $feitos = 0
            $erros = 0
            $ativosEmCurso = 0

            # Primeiro conta quantos itens estao ativamente baixando/instalando
            # para nao expirar itens que apenas aguardam sua vez em Pending.
            foreach ($e in $entradas) {
                if ($e.Concluido) { continue }
                $stCheck = $null
                try { $stCheck = $e.Item.GetCurrentStatus() } catch { }
                if ($null -ne $stCheck) {
                    $esCheck = [string]$stCheck.InstallState
                    if ($esCheck -eq 'Downloading' -or $esCheck -eq 'Installing' -or
                        $esCheck -eq 'RestoringData' -or $esCheck -eq 'Starting' -or
                        $esCheck -eq 'AcquiringLicense') {
                        $ativosEmCurso++
                    }
                }
            }

            $destaque = $null
            $destaquePrio = -1

            foreach ($e in $entradas) {
                if ($e.Concluido) {
                    $soma += 100.0
                    $feitos++
                    continue
                }

                $nome = $e.Nome
                $st = $null
                $erroStatus = $false
                try { $st = $e.Item.GetCurrentStatus() } catch { $erroStatus = $true }

                if ($null -eq $st -and -not $erroStatus) {
                    $e.Concluido = $true
                    $soma += 100.0
                    $feitos++
                    Write-Output ('SLT-OK:' + $nome)
                    continue
                }

                if ($erroStatus) {
                    # Pode acontecer quando a propria Microsoft Store reinicia apos atualizar.
                    $paradoErr = [int](($agora - $e.UltimaMudanca).TotalSeconds)
                    if ($paradoErr -ge 25) {
                        $e.Concluido = $true
                        $soma += 100.0
                        $feitos++
                        Write-Output ('SLT-OK:' + $nome)
                    }
                    continue
                }

                $es = [string]$st.InstallState
                $pctItem = 0.0
                try { $pctItem = [double]$st.PercentComplete } catch { }
                if ($pctItem -lt 0) { $pctItem = 0.0 }
                if ($pctItem -gt 100) { $pctItem = 100.0 }
                $bytesBaixados = [int64]0
                $bytesTotal = [int64]0
                try { $bytesBaixados = [int64]$st.BytesDownloaded } catch { }
                try { $bytesTotal = [int64]$st.DownloadSizeInBytes } catch { }

                if ($es -eq 'Completed') {
                    $e.Concluido = $true
                    $soma += 100.0
                    $feitos++
                    Write-Output ('SLT-OK:' + $nome)
                    continue
                }

                if ($es -eq 'Error' -or $es -eq 'Canceled') {
                    if ($e.Tentativas -lt 2) {
                        $e.Tentativas++
                        Write-Output ('SLT-RETRY:' + $nome + ':' + $es + ':' + $e.Tentativas)
                        Start-Sleep -Seconds 4
                        $novo = $null
                        try { $novo = Await ($mgr.UpdateAppByPackageFamilyNameAsync($nome)) $tipoItem } catch { }
                        if ($null -eq $novo) {
                            $e.Concluido = $true
                            $soma += 100.0
                            $feitos++
                            Write-Output ('SLT-OK:' + $nome)
                            continue
                        }
                        $e.Item = $novo
                        $e.UltimoEstado = ''
                        $e.UltimoPct = -1
                        $e.UltimosBytes = [int64]-1
                        $e.UltimaMudanca = Get-Date
                        continue
                    }
                    $e.Concluido = $true
                    $ignorados[$nome] = 1
                    $soma += 100.0
                    $feitos++
                    $erros++
                    Write-Output ('SLT-ERRO:' + $nome + ':' + $es)
                    continue
                }

                # Retoma automaticamente itens pausados pela Loja
                if ($es -eq 'Paused' -or $es -eq 'PausedWiFiRecommended' -or
                    $es -eq 'PausedLowBattery' -or $es -eq 'ReadyToDownload') {
                    if (($agora - $e.UltimoRestart).TotalSeconds -ge 15) {
                        $e.UltimoRestart = $agora
                        try { $e.Item.Restart() } catch {
                            try { $mgr.Restart($e.Item.ProductId) } catch { }
                        }
                    }
                }

                $pctInt = [int][Math]::Floor($pctItem)
                if ($es -ne $e.UltimoEstado -or $pctInt -ne $e.UltimoPct -or $bytesBaixados -ne $e.UltimosBytes) {
                    $e.UltimoEstado = $es
                    $e.UltimoPct = $pctInt
                    $e.UltimosBytes = $bytesBaixados
                    $e.UltimaMudanca = $agora
                } elseif ($es -eq 'Pending' -and $ativosEmCurso -gt 0) {
                    # Outro app esta baixando/instalando na frente; nao contar como travado.
                    $e.UltimaMudanca = $agora
                }

                $paradoSeg = [int](($agora - $e.UltimaMudanca).TotalSeconds)
                $limiteItem = 180
                if ($es -eq 'Pending' -or $es -eq 'Starting' -or $es -eq 'AcquiringLicense') {
                    $limiteItem = 90
                }

                if ($paradoSeg -ge $limiteItem) {
                    if ($e.Tentativas -lt 2) {
                        $e.Tentativas++
                        Write-Output ('SLT-RETRY:' + $nome + ':' + $es + ':' + $e.Tentativas)
                        try { $e.Item.Cancel() } catch {
                            try { $mgr.Cancel($e.Item.ProductId) } catch { }
                        }
                        Start-Sleep -Seconds 4
                        $novo = $null
                        try { $novo = Await ($mgr.UpdateAppByPackageFamilyNameAsync($nome)) $tipoItem } catch { }
                        if ($null -eq $novo) {
                            $e.Concluido = $true
                            $soma += 100.0
                            $feitos++
                            Write-Output ('SLT-OK:' + $nome)
                            continue
                        }
                        $e.Item = $novo
                        $e.UltimoEstado = ''
                        $e.UltimoPct = -1
                        $e.UltimosBytes = [int64]-1
                        $e.UltimaMudanca = Get-Date
                        continue
                    } else {
                        try { $e.Item.Cancel() } catch {
                            try { $mgr.Cancel($e.Item.ProductId) } catch { }
                        }
                        $e.Concluido = $true
                        $ignorados[$nome] = 1
                        $soma += 100.0
                        $feitos++
                        $erros++
                        Write-Output ('SLT-STALL:' + $nome + ':' + $es + ':' + $pctInt)
                        continue
                    }
                }

                $soma += $pctItem
                $prio = PrioridadeEstado $es
                if ($prio -gt $destaquePrio) {
                    $destaquePrio = $prio
                    $destaque = @{
                        Nome = $nome
                        Estado = $es
                        PctItem = $pctInt
                        BytesBaixados = $bytesBaixados
                        BytesTotal = $bytesTotal
                        ParadoSeg = $paradoSeg
                        Tentativa = ($e.Tentativas + 1)
                    }
                }
            }

            $feitosGeral = $feitosAntes + $feitos
            $pctGeral = [int]((($feitosAntes * 100.0) + $soma) / $totalGeral)
            if ($pctGeral -gt 100) { $pctGeral = 100 }

            if ($null -ne $destaque) {
                Write-Output ('SLT-ITEM:' + $pctGeral + ':' + $feitosGeral + ':' + $totalGeral + ':' +
                    $destaque.Nome + ':' + $destaque.Estado + ':' + $destaque.PctItem + ':' +
                    $destaque.BytesBaixados + ':' + $destaque.BytesTotal + ':' +
                    $destaque.ParadoSeg + ':' + $destaque.Tentativa)
            } else {
                Write-Output ('SLT-PROG:' + $pctGeral + ':' + $feitosGeral + ':' + $totalGeral)
            }

            if ($feitos -ge $entradas.Count) { $errosGeral += $erros; break }
            if ((Get-Date) -gt $limite) {
                Write-Output 'SLT-TEMPO'
                $errosGeral += $erros
                $estourouTempo = $true
                break
            }
            Start-Sleep -Milliseconds 1500
        }
        if ($estourouTempo) { break }
    }

    if ($totalGeral -eq 0) { Write-Output 'SLT-TOTAL:0' }
    Write-Output ('SLT-FIM:' + $feitosGeral + ':' + $errosGeral)
    exit 0
}
catch {
    Write-Output ('SLT-FALHA:' + $_.Exception.Message)
    exit 1
}
