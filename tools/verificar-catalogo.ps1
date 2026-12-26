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
# Jogos: precisam seguir gratuitos na loja do Brasil, e a classificacao da loja
# nao pode ser maior do que a da tabela do AutoInstall.
$tabela = @{}
[regex]::Matches((Get-Content -Raw (Join-Path $PSScriptRoot '..\src\ClassificacaoIndicativa.cs')), '\{ "(\w+)", (?:"(\w+)"|SEM) \}') |
    ForEach-Object { $tabela[$_.Groups[1].Value] = $_.Groups[2].Value }
function Idade($c) { if ($c -match '^\d+$') { [int]$c } elseif ($c -match '^(?i)l') { 0 } else { -1 } }
$jogos = [regex]::Matches($fonte, 'new AppCatalogo\("(\w+)"(?:(?!new AppCatalogo)[\s\S])*?\b(Steam|GooglePlay)\("([\w.]+)"\)')
foreach ($j in $jogos) {
    $chave = $j.Groups[1].Value; $via = $j.Groups[2].Value; $id = $j.Groups[3].Value
    try {
        if ($via -eq 'Steam') {
            $d = (Invoke-RestMethod "https://store.steampowered.com/api/appdetails?appids=$id&cc=br").$id.data
            $ok = $d.is_free -and -not $d.release_date.coming_soon
            $loja = Idade "$($d.ratings.dejus.rating)"
        } else {
            # Jogo fora do catalogo de PC do Brasil e redirecionado para a pagina de celular.
            $p = Invoke-WebRequest "https://play.google.com/pc-store/games/details?id=$id&hl=pt_BR&gl=BR" -UseBasicParsing
            $ok = $p.BaseResponse.RequestMessage.RequestUri.AbsolutePath -like '/pc-store/*'
            $loja = if ($p.Content -match 'Classifica\S+ (Livre|\d+)') { Idade $Matches[1] } else { -1 }
        }
        $nossa = Idade $tabela[$chave]
        if (-not $ok) { $falhas += $id; Write-Output "FALHA $via $chave : indisponivel no Brasil ou nao gratuito" }
        elseif ($loja -gt $nossa) { $falhas += $id; Write-Output "FALHA $via $chave : a loja informa $loja anos e a tabela, $nossa" }
        else { Write-Output "OK $via $chave (loja $loja, tabela $nossa)" }
    } catch { $falhas += $id; Write-Output "FALHA $via $chave : $($_.Exception.Message)" }
    Start-Sleep -Milliseconds 1200
}
Write-Output "Conferidos: $($ids.Count) no winget e $($jogos.Count) nas lojas de jogos; falhas: $($falhas.Count)."
if ($falhas.Count -gt 0) { exit 1 }
