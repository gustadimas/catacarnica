# CataCarniça

Aplicativo desktop para Windows, em português do Brasil, para verificar o seu próprio PC **sob demanda**, numa única janela: varredura de arquivos por malware, diagnóstico de hardware e do Windows, análise de espaço em disco com limpeza revisada, medição de desempenho em jogos e correções pontuais reversíveis.

> O app abre, executa a ação que você pedir e encerra. Ele não cria serviço residente, item de inicialização, telemetria, backend nem driver. Um resultado de varredura nunca certifica que o PC está livre de malware.

## O que ele faz

| Aba | Função | Fonte dos dados |
|---|---|---|
| Visão geral | Atalhos para verificar arquivos, diagnosticar o PC e analisar discos; estado da proteção do Windows separado da capacidade de varredura do app; espaço por unidade | WMI (`MSFT_MpComputerStatus`, `SecurityCenter2`), `DriveInfo` |
| Varredura | Arquivos ou pastas → ClamAV (`clamscan --file-list`), estado por item, filtro, cancelamento; SHA-256; reputação opcional no VirusTotal; segunda opinião opcional do Defender (`MpCmdRun -DisableRemediation`) | ClamAV instalado pelo usuário; VirusTotal com chave própria |
| Hardware | CPU, GPU (VRAM via DXGI), RAM, placa-mãe, discos (saúde/SMART quando exposto), com origem e horário; importação de relatórios CPU-Z (`-txt=`) e HWMonitor (File → Save) | WMI, DXGI, registro, Storage |
| Armazenamento | Unidades, maiores pastas e arquivos (lógico e alocado), recomendações explicáveis, seleção, prévia, Lixeira (padrão) ou exclusão definitiva (ação separada) | Enumeração por handle sem elevação; `IFileOperation` |
| Diagnóstico | Achados com fonte, horário, evidência e ação compatível; resumo exportável em Markdown | Inventário, Event Log (7 dias), espaço, Defender |
| Jogos | Importação de CSV do PresentMon (1.7–2.6), FPS médio, mediana, p95/p99, 1%/0,1% low, gráfico de frametime e comparação A/B descritiva | CSV que você gera |
| Ações | Alternar plano de energia com releitura e reversão; atalhos para telas oficiais do Windows | `powercfg` |
| Histórico e configurações | Dependências, ClamAV, chave do VirusTotal (DPAPI), retenção e limpeza do histórico, privacidade | `%LocalAppData%\CataCarnica` |

## Requisitos

- Windows 10 1607+ ou Windows 11, x64. O pacote é *self-contained* (não precisa instalar o .NET).
- Opcional: [ClamAV](https://www.clamav.net/downloads) 1.5.x (ou 1.4 LTS) instalado pelo pacote oficial — o app não empacota o ClamAV.
- Opcional: chave pessoal da API pública do VirusTotal.
- Opcional: [PresentMon](https://github.com/GameTechDev/PresentMon/releases) para gerar CSVs de captura.

## Uso rápido

1. Baixe o ZIP do último build (GitHub Actions → artefato `CataCarnica-win-x64`), confira o SHA-256 (`Get-FileHash .\CataCarnica-*.zip`) e extraia em uma pasta sua. O executável **não é assinado**; o Windows pode pedir confirmação (SmartScreen).
2. Abra `CataCarnica.exe`. Confira em **Visão geral** o estado da proteção do Windows.
3. Se o ClamAV não estiver configurado, instale-o pelo site oficial e use **Varredura → Atualizar base (freshclam)** uma vez.
4. Comece verificando uma pasta pequena.
5. Para demonstração com dados fictícios: `CataCarnica.exe --demo` (faixa laranja visível).

## Remoção

Apague a pasta onde extraiu o ZIP e, se quiser, a pasta de dados `%LocalAppData%\CataCarnica` (configurações, histórico, cache de reputação, base do ClamAV e a chave protegida por DPAPI). O app não cria entradas de registro, serviços nem tarefas.

## Compilar e testar

```powershell
dotnet --version              # SDK 10.0.1xx ou superior (global.json usa latestFeature)
dotnet restore --locked-mode
dotnet build -c Release
dotnet test -c Release
dotnet publish src/CataCarnica.App -c Release --self-contained -o out/CataCarnica   # RID win-x64 fixado no csproj
```

Verificação local completa no Windows (somente leitura, sem elevação): `scripts/Test-Local.ps1`. Roteiro manual: [docs/TESTES-LOCAIS.md](docs/TESTES-LOCAIS.md).

## Estrutura

```
src/CataCarnica.Core      modelos, orquestração e análise testável (net10.0, roda em qualquer SO)
src/CataCarnica.Windows   adaptadores Windows: WMI, DXGI, Defender, Shell/IFileOperation, Event Log, DPAPI
src/CataCarnica.App       interface WPF (Fluent), view models e composição
tests/CataCarnica.Tests   testes xUnit v3 do Core (fixtures sintéticas e descartáveis)
docs/                     pesquisa, status, política de dados, testes locais
```

## Documentos

- [docs/PESQUISA.md](docs/PESQUISA.md) — pesquisa da Fase 0, matriz de decisão e revisão crítica
- [docs/STATUS.md](docs/STATUS.md) — fase, decisões, testes por ambiente, bloqueios e próximo passo
- [docs/POLITICA-DE-DADOS.md](docs/POLITICA-DE-DADOS.md) — o que fica no PC e o que pode sair
- [docs/TESTES-LOCAIS.md](docs/TESTES-LOCAIS.md) — roteiro de validação no seu Windows
- [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) — dependências e licenças
