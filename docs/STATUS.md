# STATUS — CataCarniça

Atualizado em 09/12/2026 (sessão Cowork, Claude Opus 5.5).

## Fase atual

**Fases 0–7 implementadas; Fase 8 (CI, publicação e validação no Windows físico) em andamento.**

| Fase | Situação | Evidência |
|---|---|---|
| 0 — Pesquisa | Concluída | `docs/PESQUISA.md` + `docs/research/A…F,K` (7 agentes; fontes com data) |
| 1 — Solução, UI e SHA-256 | Implementada | Build Linux OK; UI não executada (sem Windows nesta sessão) |
| 2 — Varredura local (Defender; ClamAV removido em 01/12) | Implementada | Execução real pendente (L5–L6) |
| 3 — Reputação (VirusTotal) | Implementada | HTTP simulado: 200/404/401/403/429/5xx/3xx/JSON inválido, cache, coalescência, orçamento |
| 4 — Hardware e diagnóstico | Implementada | Importadores e regras testados; WMI/DXGI/Storage pendentes (L2, L10) |
| 5 — Jogos | Implementada | Vetores T1–T7 da pesquisa reproduzidos nos testes |
| 6 — Armazenamento e limpeza | Implementada | Fixtures descartáveis (ranking, links, revalidação, permanente, cancelamento); Lixeira pendente (L7–L9) |
| 7 — Ações | Implementada | Plano de energia com conflito/aplicar/reverter (executor simulado); real pendente (L12) |
| 8 — CI e entrega | CI verde; validação local pendente | Repositório privado github.com/gustadimas/catacarnica; run 45924223773 |

### Versão 2 (pedido de 26/11: tudo ao vivo e com código próprio, sem bibliotecas abertas no produto)

| Etapa | Situação | Evidência |
|---|---|---|
| v2.1 — Sensores ao vivo (PDH, NVML, ADLX, IGCL, IOCTL de discos, CPUID, SMBIOS) | Implementada, publicada (`93141cf`) | 8 testes de Core; Windows real pendente (L15) |
| v2.2 — FPS/frametime ao vivo (consumidor ETW próprio, DXGI + D3D9) | Implementada | 8 testes de Core (pareamento Start/Stop, 1% low igual ao pós-processamento, CSV lido pelo importador); Windows real pendente (L16–L19) |
| v2.3 — Antivírus próprio (hash SHA-256 com listas do MalwareBazaar sob demanda, Authenticode/catálogo, heurística PE/script/LNK/macro, regras `cc-regras/1` com Aho-Corasick, AMSI opcional, monitor com app aberto, quarentena AES-GCM + DPAPI) | Implementada | 29 testes de Core com fixtures benignas geradas em tempo de execução (EICAR só em memória); Windows real pendente (L20–L25) |
| v3.1 — Proteção com programas (02/12): programas abertos (lista, servidor de vírus via ThreatFox, certificado usado por vírus, nome do Windows fora do lugar, minerador escondido), instalados indesejados, inicialização (Run, pasta, tarefas, serviços), listas do abuse.ch automáticas, VirusTotal para o que ficou em dúvida, Ignorar/Ignorados, tirar da inicialização com desfazer | Implementada | 13 testes de Core (dados inventados, IPs de documentação); Windows real pendente (L56–L62) |
| v3.3 — Pacote de 03/12: Programas no PC (selos, o que é cada programa, VirusTotal automático para desconhecidos, antitrapaça), extensões do navegador, verificação semanal com pausa em tela cheia, aviso de lista desatualizada, Início com a proteção própria e travamentos da semana, Otimizar PC com diagnóstico e atalhos no pé, Registro do app (logs de 14 dias, sanitizados) | Implementada | 13 testes novos de Core (208 no total); Windows real pendente (L74–L81) |
| v3.5 — Antitrapaças (03/12): o app não mexe em FACEIT, Gamers Club, Vanguard e outros (sem tela, decisão do Dev); Integridade de Memória fora do Otimizar PC | Implementada | Testes de Core (226 no total); Windows real pendente (L84) |
| v3.6 — Espaço em disco 2 (07/12): todos os discos fixos lidos pela MFT (pasta a pasta se não for NTFS), barra por categoria em cada disco, "Limpar sem risco" com caminho e "Por quê?" (temporários, restos do Windows Update, cache de entrega, despejos, navegadores, lançadores, miniaturas; shaders, Prefetch, instaladores e Lixeira desmarcados), privilégios de backup/restauração e apagar no reinício (nunca "sem permissão"), jogos e programas com último uso e desinstalador da loja, repetidos (SHA-256) e esquecidos; Desempenho e Armazenamento saíram do app | Implementada | Testes de Core (256 no total: categorias, padrões, sugestões, candidatos, repetidos, MFT com registros montados à mão); Windows real pendente (L85) |
| v3.7 — Mais ferramentas enxuto (07/12): Ficha do PC (com temperatura ao vivo), Registro do app e Configurações (só histórico e dados); saíram Todos os sensores e Verificação avançada | Implementada | Testes de Core (259 no total, com o resumo de temperatura); Windows real pendente (L86) |
| v3.8 — Jogos e limpeza de código (07/12): conexão para jogos (ping até São Paulo e roteador), FPS antes e depois por jogo, driver NVIDIA por versão (robô diário), memória com a velocidade do pente; saíram CPU-Z/HWMonitor, atalhos do Windows, Defender, AMSI e o código sem tela | Implementada | Testes de Core (257 no total, com conexão, FPS, driver e memória; os do código removido saíram junto); Windows real pendente (L87–L90) |
| v3.9 — Ping por jogo (07/12): medidores de ping (CS2 pela Valve, Valorant pela AWS por UDP), oscilação e perda; aviso do Windows toda vez que fecha no X; atualização procurada a cada 6 h e ao voltar da bandeja | Implementada | Testes de Core (conexão reescritos: mediana, primeira descartada, jogo sem resposta); Windows real pendente (L87, L91, L92) |
| v3.10 — Ping de todos os jogos (07/12): linha por jogo online instalado (CS2/Dota 2/Deadlock pela Valve, Valorant/Apex pela AWS, Fortnite pela Epic); LoL, R6, CoD e outros com "sem servidor para medir" | Implementada | Testes de Core (catálogo e jogo sem servidor); Windows real pendente (L87) |
| v3.11 — Instalador (07/12): o próprio .exe vira instalador fora de Arquivos de Programas (boas-vindas, instalando, pronto; já instalado; mais nova; sem espaço; falha desfaz); registro em "Aplicativos instalados"; desinstalar mantendo histórico por padrão; "Verificar atualizações" em Configurações e no menu do ícone; cópia antiga com apagar no clique; CI publica `CataCarnica-Setup-0.1.N.exe` | Implementada | Build e testes de Core; instalador e desinstalar só testáveis no Windows (L93–L97) |
| v3.12 — Ícone novo (07/12): urubu dourado com osso no bico, fundo preto e borda dourada; .ico com 9 tamanhos (16 a 256), versão simplificada em 16/20/24 px; fontes SVG em docs/icone/ | Implementada | Conferir na barra de tarefas, bandeja, Menu Iniciar e "Aplicativos instalados" no Windows (o Windows pode guardar o ícone antigo em cache até reiniciar o Explorer) |
| v3.13 — Preto e dourado (07/12): telas no dourado do ícone (destaque #7A5410 no claro, #E0B04A no escuro; botão dourado com texto preto), atenção em laranja, cores separadas para claro e escuro trocando junto com o Windows (`Cores.Claro.xaml`/`Cores.Escuro.xaml`, `TemaCores`) | Implementada | Build ok; troca de tema e accent do Fluent só testáveis no Windows (L98) |
| v3.14 — Textos mais humanos (07/12): cerca de 120 textos revisados nas telas, avisos e mensagens (Proteção, Otimizar, Espaço, Ficha do PC, Configurações, instalador, VirusTotal, pôr de lado), sem mudar o que dizem | Implementada | 259/259 testes (2 esperavam o texto antigo e foram atualizados) |
| v3.15 — Otimizações novas (08/12): Modo partida com energia e Windows Update só durante o jogo; aceleração e teste do mouse; chipset AMD e drivers opcionais do Windows Update; "Pronto para jogar online" (FACEIT, Gamers Club, Vanguard) com passos na BIOS por marca; economia da placa de rede; cache do Discord, Spotify, Teams e Slack | Implementada | 275/275 testes; o que mexe no Windows (energia, Windows Update, mouse, placa de rede, Raw Input, WMI de TPM/VBS, Windows Update COM) só testável no Windows (L99–L104) |
| v3.16 — Ícone da referência do Dev (08/12): urubu de perfil com gola de penas e osso no bico, cores chapadas e meio sorriso; recorte da cabeça em 16–32 px. Código aberto com licença MIT. Ficha do PC: "Frequência base (sem turbo)" | Implementada | Conferir o ícone na barra, bandeja e Menu Iniciar e a linha da frequência na Ficha do PC |
| v3.17 — Utilitários (09/12): Consertar o Windows (internet, rede, som, tela, Explorer, Bluetooth, DISM+SFC, chkdsk /scan), Pontos de restauração, Drivers instalados, teclas de aderência, suspensão de USB, inicialização rápida, TRIM e extensão dos arquivos | Implementada | 284/284 testes; comandos e telas só testáveis no Windows (L105–L109) |
| v3.18 — Feedback dos amigos (09/12): "Verificar com o CataCarniça" no botão direito, último uso dos jogos (Steam e todos os .exe da pasta), "Outros" do disco certo com arquivos comprimidos/esparsos e barra que nunca passa do usado, EICAR como vírus conhecido de teste, e "Pôr de lado sozinho" para vírus conhecido | Implementada | 291/291 testes; menu, tempo real e Steam só testáveis no Windows (L110–L114) |
| v3.4 — Revisão de segurança (03/12): instalação em Arquivos de Programas, assinatura ECDSA das versões (ativa com a chave), ZIP seguro, limites de leitura, segredos mascarados no registro, workflow das listas fixado | Implementada | 2 testes novos (210 no total); Windows real pendente (L82–L83) |
| v3.2 — Proteção 3 (02/12): .exe único; lista de vírus montada no GitHub (workflow diário no repositório de versões, abuse.ch CC0) e baixada sem chave; VirusTotal embutido confirmando suspeitos; tempo real (processos, conexões, downloads) com bandeja e início com o Windows; cache de verificação e prioridade baixa; repositório de versões privado com acesso só de leitura embutido | Implementada | Testes de Core para lista pronta, cache e atualização privada; Windows real pendente (L63–L69) |

### Otimizar para jogos (01/12, pedido do Dev: subir o FPS no Valorant com quase tudo automático)

| Etapa | Situação | Evidência |
|---|---|---|
| Auditoria e plano | Doc "Auditoria do CataCarniça e plano de FPS" (claude.ai) | Fontes Microsoft, Riot, NVIDIA, AMD; comparação com WinUtil, Optimizer, AtlasOS, Profile Inspector, CapFrameX (só ideias) |
| Motor (`Core/Otimizacao`) | Implementado | 19 testes: verificar, aplicar, mudou desde a verificação, desfazer sem pisar no que a pessoa mudou, NVIDIA por perfil do jogo, sem admin, diário em disco |
| Windows (registro, monitores, DXGI com saídas, WMI, NVAPI DRS no perfil do Valorant, ponto de restauração, modo partida) | Implementado | Build OK; Windows real pendente (L36–L46) |
| Tela "Otimizar jogos" | Implementada a partir do mockup aprovado | WPF não visto renderizado ainda |

### Atualização dentro do app (02/12)

- `Core/Atualizacao`: lê `releases/latest` do repositório público só de versões, só aceita links `github.com/<repo>/releases/download/`, confere SHA-256 e extrai; `Windows/Sistema/InstaladorAtualizacao`: `.cmd` temporário espera o app fechar, `robocopy /E` por cima e reabre. CI grava a versão `0.1.<run>` no executável. 9 testes.
- Correções: travamento "Object reference" ao verificar em Otimizar jogos (caixa marcada antes da ação); padrões de configuração perdidos por propriedades `init` no System.Text.Json (migração única religa "Vigiar novos downloads" e "Modo partida").

### Otimizar jogos por jogo (02/12)

- Duas áreas: "Otimizar PC" (geral) e "Otimizar jogos" (por jogo, sem tocar nas configurações dos jogos — decisão do Dev).
- `Core/Jogos/Biblioteca.cs`: leitores de libraryfolders.vdf/appmanifest (Steam), manifestos .item (Epic), product_settings.yaml (Riot), DisplayIcon; escolha do .exe (tabela de jogos comuns + nome/tamanho); junção sem repetidos. `Windows/Jogos/DetectorJogos.cs`: Steam, Epic, Riot, desinstalação (EA/Ubisoft/Blizzard/GOG), GameConfigStore.
- `OtimizadorJogos.VerificarJogo/AplicarNoJogoAsync/DesfazerAsync(filtro)`: placa de vídeo e otimizações em janela por .exe; NVIDIA DRS no perfil de cada .exe (cria "CataCarniça · <exe>" se o jogo não tiver perfil). Modo partida vigia todos os jogos marcados.

## Ambientes de teste

| Ambiente | SO / arquitetura | O que rodou | Resultado |
|---|---|---|---|
| Nuvem Cowork | Linux x86_64, .NET SDK 10.0.404 | `dotnet build -c Release` (todos os projetos, `EnableWindowsTargeting`) | 0 avisos, 0 erros |
| Nuvem Cowork | idem | `dotnet test -c Release` | **101 aprovados, 0 falhas** |
| VM Linux no PC do Dev | Ubuntu 22.04 x86_64 | git, GitHub CLI 2.106.0 | Repositório local na pasta do projeto |
| GitHub Actions | Windows Server 2025 (10.0.26100) x64, SDK 10.0.404 | restore --locked-mode, build, test, auditoria de pacotes, publish self-contained, ZIP + SHA-256 | **run 45924223773: sucesso**; 101 aprovados, 0 falhas; artefato `CataCarnica-0.1.4-win-x64.zip` (SHA-256 `81a01d30…7eb418`, conferido após download) |
| Windows físico do Dev | Windows x64 (`desktop-d7ldg55`) | — | **pendente**: `scripts/Test-Local.ps1` + `docs/TESTES-LOCAIS.md` |

## Decisões tomadas nesta sessão

- C# + .NET 10 LTS + WPF Fluent (ThemeMode=System), CommunityToolkit.Mvvm, xUnit v3 (MTP).
- 01/12: ClamAV e a importação de CSV do PresentMon saíram do app (regra do Dev: nada de código aberto); motor e FPS próprios ficam.
- Defender lido por WMI; `MpCmdRun` só como segunda opinião serial, sem remediação.
- VirusTotal opt-in, por item, chave do usuário em DPAPI, 1 req/15 s e 500/dia.
- v1: sensores ao vivo fora (sem driver). **v2 (26/11):** sensores e FPS ao vivo com código próprio; temperatura da CPU, ventoinhas e tensões da placa-mãe seguem indisponíveis (exigiriam driver de kernel de terceiros).
- v2: nada de descompilar/copiar apps proprietários (CPU-Z, HWMonitor, antivírus comerciais) — direitos autorais; implementação própria a partir de documentação pública.
- Enumeração de disco por handle (`FileIdExtdDirectoryInfo`), hard links por (volume, FileId), links nunca seguidos.
- Lixeira via `IFileOperation` com aviso nativo preservado, auditoria por item e guarda em `PreDeleteItem`; botão "Testar a Lixeira neste PC".
- ViewModels no projeto App (dependem de diálogos WPF); toda a lógica testável fica no Core.

## Skills usadas

- `verification-before-completion` (obra/superpowers @ `22f0b463`): aplicada antes de cada afirmação de build/teste neste arquivo e nos commits.
- `run-tests` (dotnet/skills @ `a273ceb8`): sintaxe `dotnet test` no modo MTP do SDK 10 (`global.json` → `test.runner`). Nenhum overlay criado.
- ZIPs auditados prontos para upload em Personalizar → Habilidades (ver `docs/research/K-skills.md`).

## Repositório e conectores

- GitHub: https://github.com/gustadimas/catacarnica (privado, `main`). Autenticação pelo login oficial do GitHub CLI (fluxo por código) feito pelo Dev; token só na VM local.
- Google Drive (pasta privada `CataCarniça`, só o dono tem acesso): https://drive.google.com/drive/folders/1tvVUjgu8QEWVIcqLlZmiEym-97ayBkXT
  - Doc "CataCarniça — Pesquisa e decisões": https://docs.google.com/document/d/1Rwixi668mGmkuEWgwRF_SkwijZLlHF7UajGN7838ij4/edit
  - Planilha "CataCarniça — Etapas e testes": https://docs.google.com/spreadsheets/d/1Uur_M5Js1nlLH0N5qJ6TFQ40eTBaXLtupM_72Is_ihc/edit
- Os conectores de edição Google Docs/Sheets não estão nesta sessão: as cópias no Drive foram criadas por conversão e não são editadas no lugar. A fonte de verdade é o Git (`docs/PESQUISA.md`, `docs/ETAPAS-E-TESTES.csv`).
- Dependabot: atualizações semanais de actions e NuGet; majors de System.*/Microsoft.* ignorados (linha 10.0 LTS). PRs #1–#3 (11.0.0) fechados por esse motivo.

## Bloqueios concretos

1. **Execução no Windows físico**: a sessão só tem shells Linux. → Rodar `scripts/Test-Local.ps1` e o roteiro L1–L14.
2. **Contratos pendentes de máquina real**: IID/vtable de `IFileOperation` (T-R1), slots DXGI (C-T2), codificação da saída do clamscan (A-T2), elevação do `MpCmdRun` (A-T16), formato TXT do HWMonitor (C-T10), accent Fluent (F-03).
3. **Assinatura do executável**: não assinado.

## Próximo passo

Validação local L1–L14 no Windows físico com o ZIP do CI (cópia em `out/` na pasta do projeto) → corrigir o que aparecer → spikes F-03 (accent), T-R1…R4 (Lixeira), C-T2 (DXGI).
