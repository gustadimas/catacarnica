# CataCarniça — Pesquisa e decisões (Fase 0)

Pesquisa refeita em **26/11/2026** por seis agentes de pesquisa em paralelo (frentes A–F) e uma auditoria de skills (K), com consolidação e revisão crítica pela sessão principal (Cowork, Claude Opus 5.5). As notas completas de cada frente, com URLs diretas, versão lida e data de acesso, estão em `docs/research/`:

| Frente | Arquivo | Responsável |
|---|---|---|
| A. Varredura local | [research/A-varredura-local.md](research/A-varredura-local.md) | agente A |
| B. Reputação e privacidade | [research/B-reputacao-privacidade.md](research/B-reputacao-privacidade.md) | agente B |
| C. Hardware e Windows | [research/C-hardware-windows.md](research/C-hardware-windows.md) | agente C |
| D. Jogos e medição | [research/D-jogos-medicao.md](research/D-jogos-medicao.md) | agente D |
| E. Armazenamento e limpeza | [research/E-armazenamento-limpeza.md](research/E-armazenamento-limpeza.md) | agente E |
| F. Interface, empacotamento e CI | [research/F-interface-ci.md](research/F-interface-ci.md) | agente F |
| K. Skills (skills.sh) | [research/K-skills.md](research/K-skills.md) | agente K |
| Revisão crítica transversal | este arquivo, §5 | sessão principal |

Legenda de evidência usada em todo o projeto: **confirmado na documentação** `[DOC]` · **observado na máquina** `[MÁQUINA]` · **observado no CI** `[CI]` · **relato** `[RELATO]` · **pendente** `[PENDENTE]` · reproduzido em Linux nesta sessão `[TESTE-LINUX]`.

> Nenhuma afirmação deste documento foi observada no Windows físico. A sessão Cowork tem acesso à pasta do projeto por meio de uma VM Linux no PC e a um contêiner Linux na nuvem; nenhum dos dois executa Windows. Tudo que depende de WMI, Defender, Shell, DXGI, sensores, GPU ou jogos está **pendente** e listado em [TESTES-LOCAIS.md](TESTES-LOCAIS.md).

---

## 1. Ambientes identificados (preflight)

| Ambiente | SO / arquitetura | O que dá para provar ali | Observado em 26/11/2026 |
|---|---|---|---|
| Contêiner Cowork (nuvem) | Linux x86_64 (kernel 6.18) | Build de todos os projetos com `EnableWindowsTargeting`, testes do `CataCarnica.Core`, publish win-x64 | .NET SDK 10.0.404 instalado via `dotnet-install.sh`; `gh` presente mas **token inválido** |
| VM Linux no PC (`device_bash`) | Ubuntu 22.04 x86_64 | Arquivos da pasta conectada `E:\Misc Projects\catacarnica`; sem acesso ao Windows | Sem dotnet; `git` e `curl` presentes; NuGet acessível |
| PC físico do Dev | Windows (win32) x64, host `desktop-d7ldg55` | WMI, Defender, Shell/Lixeira, DXGI, sensores, jogos, UI | **Não acessível para execução** nesta sessão → roteiro `scripts/Test-Local.ps1` |
| GitHub Actions | `windows-2025` x64 | Build, testes, publish, ZIP + SHA-256 | **Pendente**: repositório ainda não criado (sem autenticação) |

Preflight do Windows físico (versão/build/edição, SDK .NET, Git, gh, `Get-MpComputerStatus`, Segurança do Windows) está automatizado em `scripts/Test-Local.ps1 -Preflight`, somente leitura e sem elevação.

---

## 2. Decisão inicial — confirmada com ajustes

| Item da especificação | Decisão | Ajuste e justificativa |
|---|---|---|
| C# + .NET 10 LTS + WPF | **Confirmado** | .NET 10.0.15 LTS (suporte até 14/11/2028); .NET 11 é STS e não será usado [DOC]. Fluent nativo via `ThemeMode="System"` no XAML, accent azul-petróleo por sobrescrita de pincéis (spike F-03) [DOC + PENDENTE]. |
| ClamAV CLI oficial | **Confirmado**: 1.5.5 estável (17/11/2026), 1.4.7 LTS aceita com aviso | Não empacotado (GPLv2). Base **privada** em `%LocalAppData%\CataCarnica\clamav\db` com `freshclam.conf` próprio porque conta comum não grava em Program Files [DOC]. Uma invocação por tarefa com `--file-list` UTF-8 sem BOM [DOC código 1.5.5]. |
| VirusTotal por hash, opt-in | **Confirmado** | Só `GET /api/v3/files/{sha256}`; chave do próprio usuário; 4/min e 500/dia; limitador local 1 req/15 s e teto diário persistido [DOC]. MalwareBazaar fica para depois; MetaDefender não entra. |
| Defender como adaptador elegível | **Confirmado** | Estado por WMI `MSFT_MpComputerStatus` (sem PowerShell). `MpCmdRun` só como segunda opinião opcional; doc exige elevação [DOC] → teste T16 pendente. |
| WMI/CIM + DXGI | **Confirmado** | `System.Management` 10.0.x; DXGI por P/Invoke para VRAM; `AdapterRAM` só para nome/driver [DOC]. |
| Importação CPU-Z/HWMonitor | **Confirmado** | Sensores ao vivo (LibreHardwareMonitor/PawnIO/WinRing0, HWiNFO SHM) **fora da v1** [DOC]. |
| PresentMon CSV | **Confirmado** | Esquemas 1.9.2, 2.0.0, 2.1–2.3.0, 2.3.1+ (2.6.0 atual) detectados por cabeçalho; série principal `MsBetweenPresents` [DOC código]. |
| Análise de disco sem elevação | **Adicionado** | Enumeração própria com `FileIdExtdDirectoryInfo` (lógico + alocado + FileId 128 bits por diretório), fallback `FileSystemEnumerable`. Lixeira por `IFileOperation` em STA [DOC]. |

---

## 3. Matriz consolidada

Colunas exigidas pela especificação. Linhas completas, com fontes, em cada arquivo de frente (§2 de cada um).

| capacidade | candidato | Windows e arquitetura | permissão | dados enviados | licença ou termos | custo e quotas | falhas conhecidas | teste a executar | decisão |
|---|---|---|---|---|---|---|---|---|---|
| Varredura local | `clamscan.exe` 1.5.5 (MSI ou ZIP) | Win 7+; x64/x86/arm64 | conta comum | nenhum | GPLv2 | grátis; base carrega 10–30 s/invocação [RELATO] | saída OEM vs UTF-8 [conflito]; linha de `--file-list` ≤ 1023 bytes; >100 MB pulado sem `--alert-exceeds-max` | A-T1…T8 | **adotar** |
| Varredura com daemon | `clamd` + `clamdscan` | idem; socket TCP | conta comum | nenhum (porta local) | GPLv2 | base carregada 1× | residente | — | **v2 ("efêmero")** |
| Atualizar base | `freshclam` sob demanda, conf próprio | idem | escrita em `%LocalAppData%` | IP, User-Agent ao CDN | termos do CDN | 429 → espera 4–24 h [RELATO] | 403 para EOL | A-T9, T10 | **adotar, ≤ 1/h** |
| Estado do Defender | WMI `MSFT_MpComputerStatus` | Win 8.1+ | leitura [PENDENTE conta comum] | nenhum | API Windows | — | 0x800106BA quando desativado | A-T12…T14 | **adotar** |
| AVs instalados | WMI `SecurityCenter2\AntiVirusProduct` | só cliente | leitura | nenhum | API Windows | — | `productState` não documentado; entradas velhas | A-T15 | **só exibir** |
| 2ª opinião local | `MpCmdRun -Scan -ScanType 3 -File -DisableRemediation` | Win10/11 c/ Defender ativo | elevação pela doc | pode usar MAPS | Windows | 1 alvo por invocação | código 2 = ameaça **ou** erro | A-T16…T19 | **opcional, serial** |
| 2ª opinião manual | Safety Scanner / ESET Online | Win 7–11 | UAC | ver termos | termos do fornecedor | Safety Scanner expira em 10 dias | **removem** ameaças | — | **só link + aviso** |
| Reputação por hash | VirusTotal v3 `GET /files/{sha256}` | qualquer | conta comum + 443 | SHA-256, chave, IP, UA | Public API: não comercial, 1 conta/pessoa | 4/min, 500/dia, reset 00:00 UTC | `Retry-After` não documentado; ToS migrou p/ Google Cloud | B: 200/404/401/429 com chave do Dev | **adotar (MVP)** |
| Reputação (2º) | MalwareBazaar `get_info` | qualquer | Auth-Key | SHA-256, Auth-Key, IP | não lucrativo, fair use | sem número | Auth-Key obrigatória desde 30/06/2025 | B | **pós-MVP** |
| Reputação (3º) | MetaDefender v4 | qualquer | apikey | hash, IP | demo/uso pessoal | limites contraditórios | not found não documentado | — | **não agora** |
| Chave de API | DPAPI `ProtectedData` CurrentUser | Windows | conta comum | nada | .NET MIT | — | perde-se com reset de senha por admin | B: proteger/reabrir | **adotar** |
| Inventário SO/CPU/RAM/placa | `System.Management` (WQL cimv2) | Win10/11 x64 | conta comum [PENDENTE por classe] | nenhum | MIT | — | `Caption`/`OSArchitecture` localizados | C-T1 | **adotar** |
| VRAM | DXGI `EnumAdapters1/GetDesc1` + fallback registro `qwMemorySize` | Win 7+ | conta comum | nenhum | API SO | — | slots de vtable a confirmar | C-T2, T3 | **adotar** |
| Discos físicos e SMART | `MSFT_PhysicalDisk`, `MSFT_StorageReliabilityCounter` | Win 8+ | contador provavelmente exige admin [RELATO] | nenhum | API SO | — | RAID/USB sem dados | C-T4…T6 | **tentar e degradar para "indisponível"** |
| Eventos | `EventLogReader` XPath 7 dias, System + Application | Windows | conta comum [DOC] | nenhum | MIT | — | subconjunto de XPath | C-T7 | **adotar** |
| Carga ao vivo | PDH `PdhAddEnglishCounterW` | Vista+ | conta comum | nenhum | API SO | — | 2 coletas para taxa | C-T8 | **adotar** |
| Sensores | Importar TXT CPU-Z / HWMonitor | x86/x64 | do próprio utilitário | nenhum | freeware | — | formato do HWMonitor não confirmado | C-T9, T10 | **importar** |
| Sensores ao vivo | LibreHardwareMonitorLib 0.9.6 / HWiNFO SHM | x64 | admin + PawnIO / HWiNFO aberto | nenhum | MPL-2.0 / não comercial | — | WinRing0 vulnerável (CVE-2020-14979) | — | **fora da v1** |
| Frametime | parser CSV PresentMon próprio | independente | leitura do arquivo | nenhum | próprio | — | esquema muda entre versões (#468) | D-T1…T7 | **adotar** |
| Captura ativa | PresentMon 2.6.0 CLI | x64 | Performance Log Users ou admin | nenhum | MIT | — | conflito de sessão ETW | D-pendente | **opcional pós-MVP** |
| Gráfico | desenho próprio `StreamGeometry` + min/max por pixel | WPF | — | — | próprio | — | interação por nossa conta | 200k pontos < 50 ms | **adotar** |
| Volumes | `DriveInfo` + `GetDiskFreeSpaceExW` | XP+ | comum | nenhum | MIT/Win32 | — | `IsReady=false` | E | **adotar** |
| Enumeração de disco | `FileIdExtdDirectoryInfo` por diretório; fallback `FileSystemEnumerable` | Win8+ | comum | nenhum | Win32 | 1 handle/diretório | FAT/exFAT/rede → fallback | E-T | **adotar** |
| Lixeira | `IFileOperation` + `FOFX_RECYCLEONDELETE` + `FOF_WANTNUKEWARNING`, sink por item | Vista+/Win8+ | comum | nenhum | Shell | STA | IID confirmado só via Wine [PENDENTE SDK] | E-T-R1…R8 | **adotar após testes** |
| Exclusão permanente | `File.Delete` / `Directory.Delete` não recursivo | .NET | comum | nenhum | MIT | — | em uso, somente-leitura | E-T-P1…P6 | **ação separada** |
| Limpeza oficial | `ms-settings:storagerecommendations`, `storagesense` | Win10/11 | comum | nenhum | — | — | sem URI para temporários | E | **atalho** |
| UI | WPF Fluent nativo + CommunityToolkit.Mvvm 8.4.2 | Win10/11 | — | — | MIT | — | API experimental WPF0001; paridade de estilos (#10393) | F-01…F-04 | **adotar**; WPF-UI 4.3.0 plano B |
| Testes | xunit.v3 4.0.3 (MTP) | Linux + Windows | — | — | Apache-2.0 | — | — | F-06 | **adotar** |
| Pacote | `dotnet publish` self-contained win-x64 → ZIP | Win10/11 x64 | sem instalador | — | MIT | ~60 MB | exe não assinado (SmartScreen) | F-05 | **adotar** |
| CI | GitHub Actions `windows-2025`, actions fixadas por SHA | Server 2025 x64 | `contents: read` | código ao GitHub | termos GitHub | minutos privados limitados | `-latest` migra | primeiro run | **adotar** (bloqueado por auth) |

---

## 4. Comparação mínima entre dois caminhos por frente

| Frente | Caminho escolhido | Alternativa | Por que |
|---|---|---|---|
| A | `clamscan --file-list` por tarefa | `clamd`/`clamdscan` | v1 proíbe serviço residente; o custo de carregar a base é pago uma vez por tarefa. |
| A (sem Defender) | ClamAV como base operacional | `MpCmdRun` | O Defender pode estar ausente/passivo/desativado; `MpCmdRun` exige elevação pela doc. |
| B | VirusTotal | MalwareBazaar | VT dá contagem por motor; MB só responde "amostra conhecida" — `hash_not_found` não é limpo. |
| B (chave) | DPAPI CurrentUser | Credential Manager | API gerenciada, sem P/Invoke, remoção trivial. |
| C (VRAM) | DXGI | `Win32_VideoController.AdapterRAM` | `uint32` satura em 4 GiB. |
| C (sensores) | Importar relatório | LibreHardwareMonitorLib | Sem driver de kernel na v1 (WinRing0 bloqueado pelo Defender; PawnIO instalação separada). |
| D (métrica) | R-8 + 1% low = média dos ⌈N/100⌉ maiores frametimes | variantes do CapFrameX | Fórmula publicada e testada; CapFrameX tem três variantes com nomes parecidos. |
| D (gráfico) | desenho próprio | ScottPlot.WPF | Sem Skia/OpenTK no pacote. |
| E (enumeração) | `FileIdExtdDirectoryInfo` | `FileSystemEnumerable` + `GetCompressedFileSizeW` | Lógico, alocado e FileId sem abrir cada arquivo. |
| E (Lixeira) | `IFileOperation` com sink | `SHFileOperationW`/`VisualBasic.FileIO` | As alternativas excluem permanentemente sem aviso quando o item não cabe [RELATO]. |
| F (tema) | Fluent nativo | WPF-UI 4.3.0 | Sem dependência de terceiros; plano B se o spike F-03 falhar. |

### Casos-limite verificados na pesquisa

- **Defender indisponível:** namespace/classe WMI ausente → "verificação indisponível", nunca "sem proteção". Acesso negado (`0x80041003`/`0x80070005`) → "acesso insuficiente". `0x800106BA` → "inativo". `AMRunningMode` passivo/SxS/EDR → "passivo". [DOC + PENDENTE]
- **Hash desconhecido:** VT 404 `NotFoundError` → "desconhecido para o provedor"; MalwareBazaar `hash_not_found` → "não é amostra conhecida". Nenhum dos dois vira "seguro". [DOC]
- **Sensor ausente:** valor nulo com motivo; nunca `0 °C`; SMART vazio → "indisponível". [DOC]

---

## 5. Revisão crítica transversal (sessão principal)

1. **Nada foi observado em Windows.** O maior risco do projeto é tratar a documentação como comportamento. Cada adaptador Windows nasce com teste de interpretação em fixtures (saídas literais da doc/código) e com um item no roteiro local; o rótulo na UI de qualquer dado depende do resultado real, não da suposição.
2. **Contratos lidos do código-fonte, não do README** (PresentMon 2.6.0, clamscan 1.5.5): mantidos assim porque o código define o formato. Ainda assim, `TESTES-LOCAIS.md` pede um CSV real de 2.6.0 e uma saída real do `clamscan` com nome Unicode.
3. **Codificação da saída do clamscan** (OEM pela doc × `SetConsoleOutputCP(CP_UTF8)` no código 1.5.5): o adaptador lê bytes, tenta UTF-8 estrito e cai para a página OEM. O mapeamento de volta para o item usa o índice da lista quando o caminho não casar exatamente — o item fica "inconclusivo" se nenhum casar.
4. **IID de `IFileOperation`** veio de fonte secundária (Wine). A Lixeira só será habilitada depois de conferir no SDK (`ShObjIdl_core.h`) e passar os testes T-R1…T-R8; até lá o botão fica desabilitado com motivo "não validado neste PC".
5. **Elevação:** `MpCmdRun` e `MSFT_StorageReliabilityCounter` podem exigir admin. O app não pede UAC por conta própria nessas leituras; mostra "acesso insuficiente" e a rota oficial.
6. **Termos do VirusTotal** migraram para páginas do Google Cloud e não foram relidos integralmente. A ativação da reputação exige consentimento explícito e fica desligada por padrão.
7. **Accent azul-petróleo no Fluent** depende de chaves internas de recursos. Se o spike F-03 falhar, usar o accent do sistema e aplicar azul-petróleo só nos elementos próprios (barra lateral, cabeçalhos).
8. **GitHub e Google Workspace:** o `gh` desta sessão não tem token válido e o proxy bloqueia `api.github.com`; não há conector Google Docs/Sheets nesta sessão, só Google Drive. Ver §7.

---

## 6. Skills selecionadas (skills.sh)

| skill | origem | commit | licença | uso |
|---|---|---|---|---|
| `verification-before-completion` | github.com/obra/superpowers `skills/verification-before-completion/` | `22f0b463e7a5e579904dd6211a520321035526f7` | MIT | Gate de evidência antes de "compila/testa/corrigido" em cada fase e no release |
| `run-tests` | github.com/dotnet/skills `plugins/dotnet-test/skills/run-tests/` | `a273ceb823340c260b796ef49113b399430472a9` | MIT | Escolher a sintaxe correta de `dotnet test` (xunit.v3 + MTP no SDK 10) |

Auditoria em [research/K-skills.md](research/K-skills.md). Só `SKILL.md`, sem scripts; auditorias Gen/Socket/Snyk do catálogo em Pass. Ressalva: `run-tests` lê overlay opcional `.agents/skill-overlays/…` — **não criamos overlay** neste repositório. Skills são ferramentas de desenvolvimento e não entram no executável.

---

## 7. Conectores e documentos privados

| Conector | Disponível nesta sessão | Uso |
|---|---|---|
| Google Drive | sim | Ver `docs/STATUS.md` para o link da pasta privada `CataCarniça` e do resumo sanitizado, quando criados. |
| Google Docs / Sheets (edição nativa) | **não** aparecem na sessão | Fonte de verdade fica em Markdown/CSV no Git: este arquivo e `docs/ETAPAS-E-TESTES.csv`. |
| Gmail, Calendar, Slides | não usados | nenhuma tarefa do projeto depende deles |

Dados enviados ao Google: só pesquisa, status e resultados sanitizados — nunca listagens de disco, hashes de arquivos pessoais, logs brutos, relatórios CPU-Z/HWMonitor completos ou chaves.
