# STATUS — CataCarniça

Atualizado em 26/11/2026 (sessão Cowork, Claude Opus 5.5).

## Fase atual

**Fases 0–7 implementadas; Fase 8 (CI, publicação e validação no Windows físico) em andamento.**

| Fase | Situação | Evidência |
|---|---|---|
| 0 — Pesquisa | Concluída | `docs/PESQUISA.md` + `docs/research/A…F,K` (7 agentes; fontes com data) |
| 1 — Solução, UI e SHA-256 | Implementada | Build Linux OK; UI não executada (sem Windows nesta sessão) |
| 2 — Varredura local (ClamAV/Defender) | Implementada | Testes de interpretação com saídas literais; execução real pendente (L3–L6) |
| 3 — Reputação (VirusTotal) | Implementada | HTTP simulado: 200/404/401/403/429/5xx/3xx/JSON inválido, cache, coalescência, orçamento |
| 4 — Hardware e diagnóstico | Implementada | Importadores e regras testados; WMI/DXGI/Storage pendentes (L2, L10) |
| 5 — Jogos | Implementada | Vetores T1–T7 da pesquisa reproduzidos nos testes |
| 6 — Armazenamento e limpeza | Implementada | Fixtures descartáveis (ranking, links, revalidação, permanente, cancelamento); Lixeira pendente (L7–L9) |
| 7 — Ações | Implementada | Plano de energia com conflito/aplicar/reverter (executor simulado); real pendente (L12) |
| 8 — CI e entrega | Em andamento | Workflow pronto; aguardando primeiro push |

## Ambientes de teste

| Ambiente | SO / arquitetura | O que rodou | Resultado |
|---|---|---|---|
| Nuvem Cowork | Linux x86_64, .NET SDK 10.0.404 | `dotnet build -c Release` (todos os projetos, `EnableWindowsTargeting`) | 0 avisos, 0 erros |
| Nuvem Cowork | idem | `dotnet test -c Release` | **101 aprovados, 0 falhas** |
| VM Linux no PC do Dev | Ubuntu 22.04 x86_64 | git, GitHub CLI 2.106.0 | Repositório local na pasta do projeto |
| GitHub Actions | windows-2025 x64 | build, test, publish, ZIP + SHA-256 | **pendente** (primeiro push) |
| Windows físico do Dev | Windows x64 (`desktop-d7ldg55`) | — | **pendente**: `scripts/Test-Local.ps1` + `docs/TESTES-LOCAIS.md` |

## Decisões tomadas nesta sessão

- C# + .NET 10 LTS + WPF Fluent (ThemeMode=System), CommunityToolkit.Mvvm, xUnit v3 (MTP).
- ClamAV não empacotado; base privada em `%LocalAppData%\CataCarnica\clamav\db`; uma invocação por tarefa com `--file-list`.
- Defender lido por WMI; `MpCmdRun` só como segunda opinião serial, sem remediação.
- VirusTotal opt-in, por item, chave do usuário em DPAPI, 1 req/15 s e 500/dia.
- Sensores ao vivo fora da v1 (sem driver); importação de CPU-Z/HWMonitor.
- Enumeração de disco por handle (`FileIdExtdDirectoryInfo`), hard links por (volume, FileId), links nunca seguidos.
- Lixeira via `IFileOperation` com aviso nativo preservado, auditoria por item e guarda em `PreDeleteItem`; botão "Testar a Lixeira neste PC".
- ViewModels no projeto App (dependem de diálogos WPF); toda a lógica testável fica no Core.

## Skills usadas

- `verification-before-completion` (obra/superpowers @ `22f0b463`): aplicada antes de cada afirmação de build/teste neste arquivo e nos commits.
- `run-tests` (dotnet/skills @ `a273ceb8`): sintaxe `dotnet test` no modo MTP do SDK 10 (`global.json` → `test.runner`). Nenhum overlay criado.
- ZIPs auditados prontos para upload em Personalizar → Habilidades (ver `docs/research/K-skills.md`).

## Conectores Google

Só o Google Drive está disponível na sessão (sem conectores de edição de Docs/Sheets). A fonte de verdade fica no Git: `docs/PESQUISA.md` e `docs/ETAPAS-E-TESTES.csv`.

## Bloqueios concretos

1. **Execução no Windows físico**: a sessão só tem shells Linux. → Rodar `scripts/Test-Local.ps1` e o roteiro L1–L14.
2. **Contratos pendentes de máquina real**: IID/vtable de `IFileOperation` (T-R1), slots DXGI (C-T2), codificação da saída do clamscan (A-T2), elevação do `MpCmdRun` (A-T16), formato TXT do HWMonitor (C-T10), accent Fluent (F-03).
3. **Assinatura do executável**: não assinado.

## Próximo passo

Primeiro push → conferir o run do GitHub Actions (build/test/publish no Windows) → corrigir o que o CI apontar → validação local L1–L14.
