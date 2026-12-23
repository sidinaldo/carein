# Atualiza o banco de desenvolvimento: aplica as migrations pendentes e troca os nomes de teste da
# Clinica Demo por nomes de exemplo. Nao apaga nada e nao toca na Clinica Bem Viver.
#   powershell -ExecutionPolicy Bypass -File F:\projetos\carein\deploy\dev\atualizar-banco.ps1
# Le a conexao dos user-secrets da API e nao mostra a senha.
# Texto sem acento de proposito: o PowerShell 5 le arquivo sem BOM como ANSI.
param([switch]$SoMostrar)   # aplica as migrations, mas so mostra os nomes que seriam trocados

$api = Join-Path $PSScriptRoot '..\..\src\CareIn.Api' | Resolve-Path | Select-Object -ExpandProperty Path
$ferramenta = Join-Path $PSScriptRoot '..\..\tools\CareIn.DadosDeTeste' | Resolve-Path | Select-Object -ExpandProperty Path
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$nome = 'ConnectionStrings:CareIn = '
$linha = @(dotnet user-secrets list --project $api 2>$null) | Where-Object { $_.StartsWith($nome) } | Select-Object -First 1
if (-not $linha) { Write-Host 'Nao ha ConnectionStrings:CareIn nos user-secrets da API.' -ForegroundColor Red; exit 1 }

$antes = $env:CAREIN_CONN
$env:CAREIN_CONN = $linha.Substring($nome.Length).Trim()
try {
    $argumentos = @('--rotular-exemplos', 'clinica-demo')
    if (-not $SoMostrar) { $argumentos += '--aplicar' }
    dotnet run --project $ferramenta -- @argumentos
    $codigo = $LASTEXITCODE
} finally { $env:CAREIN_CONN = $antes }

if ($codigo -ne 0) { Write-Host 'Parou com erro. Copie as linhas acima.' -ForegroundColor Red; exit $codigo }
Write-Host 'Pronto. Pare e inicie a API de novo para ela usar a versao nova.' -ForegroundColor Green
