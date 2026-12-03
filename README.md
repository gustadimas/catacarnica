# CataCarniça

Aplicativo desktop para Windows, em português do Brasil, para verificar o seu próprio PC **sob demanda**, numa única janela: varredura de arquivos por malware, diagnóstico de hardware e do Windows, análise de espaço em disco com limpeza revisada, medição de desempenho em jogos e correções pontuais reversíveis.

> O app abre, executa a ação que você pedir e encerra. Ele não cria serviço residente, item de inicialização, telemetria, backend nem driver. Um resultado de varredura nunca certifica que o PC está livre de malware.
>
> **Versão 2:** sensores, FPS de jogos e antivírus feitos com código próprio, sem bibliotecas de terceiros no produto. Só APIs do Windows, a BCL do .NET e as DLLs que os drivers de vídeo já instalam (NVIDIA NVML, AMD ADLX, Intel IGCL), chamadas diretamente. Nenhum programa proprietário foi descompilado ou copiado.

## O que ele faz

| Aba | Função | Fonte dos dados |
|---|---|---|
| Visão geral | Atalhos para verificar arquivos, diagnosticar o PC e analisar discos; estado da proteção do Windows separado da capacidade de varredura do app; espaço por unidade | WMI (`MSFT_MpComputerStatus`, `SecurityCenter2`), `DriveInfo` |
| Sensores ao vivo | CPU (uso total e por núcleo, clock efetivo), RAM, GPU (uso, VRAM, temperatura, clocks, ventoinha e consumo quando o driver expõe), discos (atividade, temperatura), rede, bateria; mín/máx, histórico de 5 min, exportação. Temperatura da CPU, ventoinhas e tensões da placa-mãe ficam indisponíveis (exigiriam driver de kernel) | PDH, NVML, ADLX, IGCL, `IOCTL_STORAGE_QUERY_PROPERTY`, CPUID, SMBIOS |
| Otimizar jogos | Acha os jogos instalados (Steam, Epic, Riot, EA, Ubisoft, Battle.net, GOG e os que o Game Bar conhece); por jogo: placa de vídeo, otimizações em janela e perfil NVIDIA do jogo (energia, VSync/limite forçados, baixa latência, textura), com desfazer por jogo; nunca mexe nos arquivos nem nas configurações do jogo | Registro, `nvapi64.dll` do driver, arquivos de manifesto das lojas |
| Otimizar PC | Verifica (só lendo) monitor, placa de vídeo do jogo, Painel de Controle NVIDIA (no perfil do Valorant), Modo de Jogo, jogos em janela, gravação em segundo plano, agendamento de GPU, energia, memória, Integridade de Memória e programas pesados; aplica o que estiver marcado, com ponto de restauração antes e "Desfazer tudo" por diário em disco; "modo partida" fecha programas pesados quando o Valorant abre (app aberto, sem tocar no jogo) | Registro, `EnumDisplaySettings`/`ChangeDisplaySettingsEx`, DXGI, WMI, `powercfg`, `nvapi64.dll` do driver, `SystemRestore` |
| Jogo ao vivo (FPS) | FPS do último segundo, frametime, 1% low móvel de 10 s e gráfico em tempo real; gravação em CSV próprio | Consumidor ETW próprio (DXGI e Direct3D 9); exige administrador ou o grupo "Usuários de log de desempenho" |
| Varredura | Motor próprio (padrão): lista de malware conhecido por SHA-256 (MalwareBazaar, baixada por você com chave própria), assinatura digital e catálogo do Windows, heurística de executáveis/scripts/atalhos/macros, regras próprias e AMSI opcional, com resultado por motor. Monitor de Downloads/Área de Trabalho só com o app aberto; quarentena cifrada só por clique. Reputação opcional no VirusTotal; segunda opinião do Defender | Código próprio + WinVerifyTrust + AMSI; listas da abuse.ch |
| Hardware | CPU, GPU (VRAM via DXGI), RAM, placa-mãe, discos (saúde/SMART quando exposto), com origem e horário; importação de relatórios CPU-Z (`-txt=`) e HWMonitor (File → Save) | WMI, DXGI, registro, Storage |
| Armazenamento | Unidades, maiores pastas e arquivos (lógico e alocado), recomendações explicáveis, seleção, prévia, Lixeira (padrão) ou exclusão definitiva (ação separada) | Enumeração por handle sem elevação; `IFileOperation` |
| Diagnóstico | Achados com fonte, horário, evidência e ação compatível; resumo exportável em Markdown | Inventário, Event Log (7 dias), espaço, Defender |
| Ações | Alternar plano de energia com releitura e reversão; atalhos para telas oficiais do Windows | `powercfg` |
| Histórico e configurações | Dependências, chave do VirusTotal (DPAPI), retenção e limpeza do histórico, privacidade | `%LocalAppData%\CataCarnica` |

## Atualizações

O app confere, ao abrir, se há versão nova em [gustadimas/catacarnica-releases](https://github.com/gustadimas/catacarnica-releases) (só os ZIPs; o código é privado). "Atualizar agora" baixa o ZIP, confere o SHA-256, fecha o app, troca os arquivos e abre de novo. Configurações e histórico ficam em `%LocalAppData%\CataCarnica`. A pasta do app precisa permitir gravação (ex.: Documentos, não Arquivos de Programas).

## Requisitos

- Windows 10 1607+ ou Windows 11, x64. O pacote é *self-contained* (não precisa instalar o .NET).
- Opcional: Auth-Key gratuita do [abuse.ch](https://auth.abuse.ch/) para baixar a lista de malware conhecido do MalwareBazaar (uso pessoal, não comercial).
- Opcional: chave pessoal da API pública do VirusTotal.

## Uso rápido

1. Baixe o ZIP do último build (GitHub Actions → artefato `CataCarnica-win-x64`), confira o SHA-256 (`Get-FileHash .\CataCarnica-*.zip`) e extraia em uma pasta sua. O executável **não é assinado**; o Windows pode pedir confirmação (SmartScreen).
2. Abra `CataCarnica.exe`. Confira em **Visão geral** o estado da proteção do Windows.
3. Em **Proteção**, "Verificar agora" olha arquivos, programas abertos, instalados e o que abre com o Windows. A lista de vírus (MalwareBazaar, ThreatFox e certificados usados por vírus) chega pronta todo dia, sem chave; o VirusTotal confirma o que só parecer suspeito. A proteção em tempo real fica perto do relógio e começa com o Windows.
4. Comece verificando uma pasta pequena.
5. Para demonstração com dados fictícios: `CataCarnica.exe --demo` (faixa laranja visível).

## Remoção

Apague a pasta onde extraiu o ZIP e, se quiser, a pasta de dados `%LocalAppData%\CataCarnica` (configurações, histórico, cache de reputação, diário da otimização e a chave protegida por DPAPI). O app não cria entradas de registro, serviços nem tarefas.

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
