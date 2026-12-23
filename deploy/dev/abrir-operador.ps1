# Abre o painel do operador no PC de desenvolvimento: sobe a API se ela estiver parada, confere se ela
# aceita a chave dos user-secrets, copia a chave (sem mostrar) e abre a tela. Depois e so colar.
#   powershell -ExecutionPolicy Bypass -File F:\projetos\carein\deploy\dev\abrir-operador.ps1
# Texto sem acento de proposito: o PowerShell 5 le arquivo sem BOM como ANSI.
param([switch]$SoConferir)   # confere tudo, sem mexer na area de transferencia nem abrir o navegador

$projeto = Join-Path $PSScriptRoot '..\..\src\CareIn.Api' | Resolve-Path | Select-Object -ExpandProperty Path
function NoAr($porta) { [bool](Get-NetTCPConnection -LocalPort $porta -State Listen -ErrorAction SilentlyContinue) }

if (-not (NoAr 5080)) {
    Write-Host 'A API esta parada. Subindo em outra janela (deixe aquela janela aberta)...'
    # Envios automaticos desligados so nesta API; a janela nova herda a variavel.
    $antes = $env:Lembretes__RodadaLigada
    $env:Lembretes__RodadaLigada = 'false'
    Start-Process powershell -ArgumentList '-NoExit', '-Command', "dotnet run --project '$projeto' --launch-profile http"
    $env:Lembretes__RodadaLigada = $antes
    for ($i = 0; $i -lt 90 -and -not (NoAr 5080); $i++) { Start-Sleep -Seconds 2 }
    if (-not (NoAr 5080)) { Write-Host 'A API nao subiu. Veja o erro na janela que abriu.' -ForegroundColor Red; exit 1 }
}
if (-not (NoAr 4200)) { Write-Host 'O front nao esta no ar na porta 4200. Rode "npx ng serve" em frontend\carein-painel.' -ForegroundColor Red; exit 1 }

$nome = 'Cadastro:ChaveAdministracao = '
$linha = @(dotnet user-secrets list --project $projeto 2>$null) | Where-Object { $_.StartsWith($nome) } | Select-Object -First 1
if (-not $linha) { Write-Host 'Nao ha Cadastro:ChaveAdministracao nos user-secrets da API.' -ForegroundColor Red; exit 1 }
$chave = $linha.Substring($nome.Length).Trim()

$codigo = 0
try {
    $r = Invoke-WebRequest 'http://localhost:5080/api/admin/operador/clinicas' -Headers @{ 'X-Chave-Admin' = $chave } -UseBasicParsing -TimeoutSec 30
    $codigo = [int]$r.StatusCode
} catch { if ($_.Exception.Response) { $codigo = [int]$_.Exception.Response.StatusCode } }

switch ($codigo) {
    200 { }
    401 { Write-Host 'A API esta com uma chave antiga: ela so le a chave ao iniciar. Pare a API e rode este comando de novo.' -ForegroundColor Red; exit 1 }
    429 { Write-Host 'Muitas tentativas seguidas. Reinicie a API ou espere uma hora.' -ForegroundColor Red; exit 1 }
    0   { Write-Host 'A API nao respondeu. Se ela esta no Visual Studio, veja se parou em uma excecao (F5 continua).' -ForegroundColor Red; exit 1 }
    default { Write-Host "A API respondeu $codigo." -ForegroundColor Red; exit 1 }
}
if ($SoConferir) { Write-Host 'Conferido: a API esta no ar e aceita a chave.' -ForegroundColor Green; exit 0 }

Set-Clipboard -Value $chave
Start-Process 'http://localhost:4200/operador'
Write-Host 'Pronto. A API aceitou a chave, e ela ja esta copiada: clique no campo da tela que abriu, aperte Ctrl+V e Entrar.' -ForegroundColor Green
