<#
.SYNOPSIS
  Verificação local do CataCarniça no Windows: preflight do ambiente, build, testes e publish.
  Somente leitura do sistema; sem elevação; sem reparos; sem alterar configurações do Windows.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\scripts\Test-Local.ps1             # tudo
  powershell -ExecutionPolicy Bypass -File .\scripts\Test-Local.ps1 -Preflight  # só o inventário do ambiente

.NOTES
  Gera out\preflight.txt com campos mínimos (sem usuário, hostname, IP ou seriais). Revise antes de compartilhar.
#>
[CmdletBinding()]
param(
    [switch]$Preflight,
    [switch]$SemPublish
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$raiz = Split-Path -Parent $PSScriptRoot
Set-Location $raiz
New-Item -ItemType Directory -Force -Path (Join-Path $raiz 'out') | Out-Null
$relatorio = Join-Path $raiz 'out\preflight.txt'
$linhas = [System.Collections.Generic.List[string]]::new()
function Anotar([string]$texto) { Write-Host $texto; $linhas.Add($texto) }

Anotar "# CataCarniça — preflight local ($(Get-Date -Format 'yyyy-MM-dd HH:mm'))"

# Windows
$cv = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
Anotar "Windows: $($cv.EditionID) $($cv.DisplayVersion) build $($cv.CurrentBuild).$($cv.UBR) | arquitetura $env:PROCESSOR_ARCHITECTURE"
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
Anotar "Sessão elevada: $admin (o esperado para os testes é False)"

# Ferramentas
foreach ($cmd in 'dotnet', 'git', 'gh') {
    $c = Get-Command $cmd -ErrorAction SilentlyContinue
    if ($c) {
        $v = switch ($cmd) { 'dotnet' { (& dotnet --version) } 'git' { (& git --version) } 'gh' { (& gh --version | Select-Object -First 1) } }
        Anotar "${cmd}: $v"
    } else { Anotar "${cmd}: não encontrado" }
}
if (Get-Command dotnet -ErrorAction SilentlyContinue) { Anotar ("SDKs: " + ((& dotnet --list-sdks) -join '; ')) }

# Defender: somente os campos necessários. Erro ou cmdlet ausente = verificação indisponível, não prova ausência de proteção.
if (Get-Command Get-MpComputerStatus -ErrorAction SilentlyContinue) {
    try {
        $mp = Get-MpComputerStatus | Select-Object AMRunningMode, AMServiceEnabled, AntivirusEnabled, RealTimeProtectionEnabled, AntivirusSignatureVersion, AntivirusSignatureLastUpdated
        Anotar "Defender: modo=$($mp.AMRunningMode) servico=$($mp.AMServiceEnabled) antivirus=$($mp.AntivirusEnabled) tempoReal=$($mp.RealTimeProtectionEnabled) assinaturas=$($mp.AntivirusSignatureVersion) ($($mp.AntivirusSignatureLastUpdated))"
    } catch {
        Anotar "Defender: consulta falhou ($($_.Exception.HResult)) — estado indisponível ou acesso insuficiente; não prova ausência de proteção"
    }
} else {
    Anotar "Defender: cmdlet Get-MpComputerStatus ausente — verificação indisponível; não prova ausência de proteção"
}
try {
    $avs = Get-CimInstance -Namespace root/SecurityCenter2 -ClassName AntiVirusProduct -ErrorAction Stop | ForEach-Object { "$($_.displayName) (productState=$($_.productState))" }
    Anotar ("Segurança do Windows (fornecedores registrados): " + ($(if ($avs) { $avs -join '; ' } else { 'nenhum' })))
} catch { Anotar "Segurança do Windows: SecurityCenter2 indisponível ($($_.Exception.Message))" }

# ClamAV
$clam = @("$env:ProgramFiles\ClamAV\clamscan.exe", 'C:\ClamAV\clamscan.exe') | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($clam) { Anotar "ClamAV: $(& $clam --version)" } else { Anotar 'ClamAV: não encontrado (opcional; instale pelo site oficial)' }

# Armazenamento: leituras sem elevação
try {
    Get-PhysicalDisk | ForEach-Object { Anotar "Disco: $($_.FriendlyName) | $($_.MediaType) | $($_.BusType) | saúde $($_.HealthStatus)" }
    try { $null = Get-PhysicalDisk | Get-StorageReliabilityCounter -ErrorAction Stop; Anotar 'Contadores de confiabilidade: legíveis sem elevação' }
    catch { Anotar "Contadores de confiabilidade: indisponíveis sem elevação ($($_.Exception.Message))" }
} catch { Anotar "Storage: $($_.Exception.Message)" }

$linhas | Set-Content -Path $relatorio -Encoding utf8
Write-Host "`nPreflight salvo em $relatorio"
if ($Preflight) { return }

function Passo([string]$nome, [scriptblock]$bloco) {
    Write-Host "`n== $nome" -ForegroundColor Cyan
    & $bloco
    if ($LASTEXITCODE -ne 0) { throw "$nome falhou (código $LASTEXITCODE)" }
    Write-Host "OK: $nome (código 0)" -ForegroundColor Green
}

Passo 'restore (locked-mode)' { dotnet restore --locked-mode }
Passo 'build Release' { dotnet build -c Release --no-restore }
Passo 'test Release' { dotnet test -c Release --no-build }
if (-not $SemPublish) {
    Passo 'publish win-x64 self-contained' { dotnet publish src/CataCarnica.App -c Release -r win-x64 --self-contained -o out/CataCarnica }
    $exe = Join-Path $raiz 'out\CataCarnica\CataCarnica.exe'
    Write-Host "`nExecutável: $exe"
    Write-Host "SHA-256: $((Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant())"
    Write-Host 'Abra o app e siga docs/TESTES-LOCAIS.md (roteiro manual).'
}
