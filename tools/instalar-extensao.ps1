# Instala ou atualiza uma extensao da Chrome Web Store no PokeIdle Multi.
#
# Uso (com o app FECHADO):
#   powershell -ExecutionPolicy Bypass -File tools\instalar-extensao.ps1 <id-da-extensao>
#
# O id fica no fim do endereco da extensao na loja, por exemplo:
#   https://chromewebstore.google.com/detail/hunt-for-pokeidle/mhnplloljgchpfpcpbhmcokmnefodjnh
#   -> id = mhnplloljgchpfpcpbhmcokmnefodjnh
#
# O pacote original vem do servidor oficial de atualizacoes do Chrome e e desempacotado, sem alteracoes,
# em App\data\extensions\<id>. O app carrega tudo o que estiver nessa pasta em todas as contas.
# Para atualizar, rode de novo. Para remover, apague a pasta da extensao.
param(
    [Parameter(Mandatory = $true)][string]$Id,
    [string]$Destino
)
$ErrorActionPreference = 'Stop'

if ($Id -notmatch '^[a-p]{32}$') { throw "Id invalido: '$Id' (sao 32 letras de a a p)." }
if (-not $Destino) { $Destino = Join-Path $PSScriptRoot '..\App\data\extensions' }
$Destino = [IO.Path]::GetFullPath($Destino)

$tmp = Join-Path ([IO.Path]::GetTempPath()) ('pokeidle-ext-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $tmp | Out-Null
try {
    $url = "https://clients2.google.com/service/update2/crx?response=redirect&prodversion=158.0&acceptformat=crx2,crx3&x=id%3D$Id%26uc"
    & curl.exe -sSfL -o "$tmp\ext.crx" $url
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path "$tmp\ext.crx")) { throw 'Falha ao baixar a extensao.' }

    # .crx = cabecalho com assinatura + zip. Pula o cabecalho e extrai o zip.
    $b = [IO.File]::ReadAllBytes("$tmp\ext.crx")
    if ($b.Length -lt 16 -or [Text.Encoding]::ASCII.GetString($b, 0, 4) -ne 'Cr24') { throw 'O arquivo baixado nao e uma extensao (.crx).' }
    $ver = [BitConverter]::ToUInt32($b, 4)
    $inicio = if ($ver -eq 3) { 12 + [BitConverter]::ToUInt32($b, 8) } else { 16 + [BitConverter]::ToUInt32($b, 8) + [BitConverter]::ToUInt32($b, 12) }
    [IO.File]::WriteAllBytes("$tmp\ext.zip", $b[$inicio..($b.Length - 1)])
    Expand-Archive "$tmp\ext.zip" "$tmp\ext" -Force

    # _metadata e a assinatura da loja; o motor recusa pastas comecando com "_".
    Remove-Item -Recurse -Force "$tmp\ext\_metadata" -ErrorAction SilentlyContinue
    $m = Get-Content "$tmp\ext\manifest.json" -Raw -Encoding UTF8 | ConvertFrom-Json

    New-Item -ItemType Directory -Force $Destino | Out-Null
    $alvo = Join-Path $Destino $Id
    if (Test-Path $alvo) { Remove-Item -Recurse -Force $alvo }
    Move-Item "$tmp\ext" $alvo
    "OK: $($m.name) $($m.version)"
    "Pasta: $alvo"
    'Abra o PokeIdle Multi para carregar.'
}
finally {
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}
