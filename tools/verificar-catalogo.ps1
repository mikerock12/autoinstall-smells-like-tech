# Verificacao somente leitura: consulta IDs no repositorio oficial do winget.
# Requer GitHub CLI autenticado e acesso a rede. Nao instala aplicativos.
$ErrorActionPreference = 'Stop'
$raiz = Split-Path -Parent $PSScriptRoot
$fonte = Get-Content -LiteralPath (Join-Path $raiz 'src\Catalogo.cs') -Raw
$ids = [regex]::Matches($fonte, 'Winget\("([^"]+)"\)') |
    ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
$falhas = @()
foreach ($id in $ids) {
    $caminho = 'manifests/' + $id.Substring(0, 1).ToLowerInvariant() + '/' + $id.Replace('.', '/')
    $resposta = & gh api "repos/microsoft/winget-pkgs/contents/$caminho" --jq '.[0].path' 2>&1
    if ($LASTEXITCODE -eq 0) { Write-Output "OK $id" }
    else { $falhas += $id; Write-Output "FALHA $id : $resposta" }
}
# Jogos da Steam: o appid precisa existir na loja do Brasil e seguir gratuito.
$jogos = [regex]::Matches($fonte, 'Steam\("(\d+)"\)') |
    ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
foreach ($id in $jogos) {
    try {
        $r = (Invoke-RestMethod "https://store.steampowered.com/api/appdetails?appids=$id&cc=br").$id
        if ($r.success -and $r.data.is_free -and -not $r.data.release_date.coming_soon) { Write-Output "OK Steam $id $($r.data.name)" }
        else { $falhas += $id; Write-Output "FALHA Steam $id : indisponivel ou nao gratuito" }
    } catch { $falhas += $id; Write-Output "FALHA Steam $id : $($_.Exception.Message)" }
    Start-Sleep -Milliseconds 1200
}
Write-Output "Conferidos: $($ids.Count) no winget e $($jogos.Count) na Steam; falhas: $($falhas.Count)."
if ($falhas.Count -gt 0) { exit 1 }
