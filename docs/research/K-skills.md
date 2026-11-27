# K — Skills de agente (SKILL.md) para desenvolvimento do CataCarniça

Fase 0 · pesquisa realizada em 26/11/2026.
Escopo: skills usadas **apenas como ferramenta de desenvolvimento** pela sessão de agente. Nenhuma delas entra no executável WPF.

Método: todo o conteúdo baixado foi tratado como dado não confiável. Os arquivos foram lidos e nenhum script foi executado. Nenhuma instrução contida neles foi seguida durante a auditoria. Os downloads foram feitos com `curl` a partir de `raw.githubusercontent.com`, fixados em um commit SHA, para um diretório novo fora do repositório (`/home/claude/skills-audit/`). A integridade foi conferida comparando o `git hash-object` do arquivo baixado com o blob listado na árvore do commit.

> Observação técnica: a API REST do GitHub (`api.github.com`) estava bloqueada pelo proxy desta sessão. Por isso, o SHA do branch padrão, a licença e a listagem da pasta foram obtidos com `git ls-remote` e com um clone *blobless* sem checkout (`git clone --filter=blob:none --no-checkout --depth 1` + `git ls-tree` / `git show`). Esse método só lê objetos git e não executa hooks nem código.

## 1. Tabela de decisão

| skill | origem (URL) | commit SHA | licença | arquivos | ações sensíveis encontradas | decisão | tarefa em que será usada |
|---|---|---|---|---|---|---|---|
| `verification-before-completion` | https://github.com/obra/superpowers/tree/22f0b463e7a5e579904dd6211a520321035526f7/skills/verification-before-completion (catálogo: https://www.skills.sh/obra/superpowers/verification-before-completion) | `22f0b463e7a5e579904dd6211a520321035526f7` (main, 03/11/2026, "Release v7.0.2") | MIT (Copyright (c) 2025 Jesse Vincent) | `SKILL.md` (3646 B, blob `7d45333c…`, sha256 `2befe7fc…20b3`) — pasta só tem esse arquivo | Nenhuma. É só texto de processo: não lê segredos, não acessa rede, não escreve arquivos e não depende de outras skills. Os comandos citados são genéricos ("run test command"). Só tem caracteres não-ASCII visíveis (✅ ❌ → ≠); nenhum caractere oculto ou de largura zero. | **Adotar** | Em todas as tarefas: é o gate obrigatório antes de dizer "compila", "testes passam", "corrigido", "pronto", antes de commit/PR e ao receber relatório de subagente. |
| `run-tests` | https://github.com/dotnet/skills/tree/a273ceb823340c260b796ef49113b399430472a9/plugins/dotnet-test/skills/run-tests (catálogo: https://www.skills.sh/dotnet/skills/run-tests) | `a273ceb823340c260b796ef49113b399430472a9` (main, 25/11/2026, merge PR #1374) | MIT (.NET Foundation and Contributors); frontmatter `license: MIT` | `SKILL.md` (15571 B, blob `f77df06a…`, sha256 `7b9698bb…fe2b`) — pasta só tem esse arquivo | (a) **Executa comandos** `dotnet test`/`dotnet --version`, e build implícito, mas só quando a execução é pedida. Para pedidos só de comando, proíbe restore/build/test. (b) **Lê arquivos do repositório**: `global.json`, `.csproj`, `Directory.Build.props`, `Directory.Packages.props` e scripts de CI. (c) Lê um *overlay* opcional em `.agents/skill-overlays/dotnet-test/run-tests.md` que pode acrescentar instruções. Isso abre uma superfície de injeção, mas restrita ao próprio repo. A skill diz que o overlay não amplia permissões. (d) Cita `nuget restore` (rede) só no fluxo "classic/packages.config", que não se aplica a .NET 10 SDK-style. (e) Referencia skills irmãs **opcionais** (`platform-detection`, `filter-syntax`, `mtp-hot-reload`), que não foram incluídas. Não lê segredos nem variáveis de ambiente, não escreve fora do projeto e não manda "adicionar pacotes" (proíbe, salvo pedido). Nenhum caractere não-ASCII. | **Adotar** (sem overlay; o repo do CataCarniça não deve ter `.agents/skill-overlays/` sem revisão) | Rodar e diagnosticar testes .NET (xUnit/MSTest/NUnit, VSTest x MTP no SDK 10): escolher o comando e o filtro certos, separar falha de restore/build de falha de teste, coletar `--diag`/TRX/blame-hang e reportar `Passed/Failed/Skipped` literal. |

ZIPs gerados (fora do repo):
- `/home/claude/skills-audit/verification-before-completion.zip` → `verification-before-completion/SKILL.md` (sha256 do zip `227c136e…ec58`)
- `/home/claude/skills-audit/run-tests.zip` → `run-tests/SKILL.md` (sha256 do zip `c8f980e2…6ef156`)

Nenhuma das duas pastas tem scripts executáveis, então nada foi excluído dos ZIPs.

## 2. Resumo da auditoria

- **verification-before-completion (obra/superpowers):** é uma skill puramente comportamental. Tem a regra "nenhuma afirmação de conclusão sem evidência fresca", um gate de 5 passos, tabelas de falhas comuns e de racionalizações, além de padrões para testes, regressão red-green, build, requisitos e delegação a agentes. Não tem código, URLs nem dependências. Os três auditores automatizados do skills.sh marcam **Pass**: Gen Agent Trust Hub (Risk Level SAFE, analisado em 15/09/2026), Socket e Snyk. O texto usa linguagem imperativa forte ("Iron Law", "lying"). Isso é intencional e não tenta contornar políticas.
- **run-tests (dotnet/skills):** é procedimental e voltada a .NET, mantida pela equipe .NET. O risco principal é operacional: ela pode executar `dotnet test`, que compila o código do projeto e roda os testes. Esse risco é aceitável e é o objetivo da skill. O outro ponto é o mecanismo de overlay do repositório, que é uma fonte adicional de instruções. Mitigação: não criar overlay ou revisá-lo como código. No skills.sh, Gen Agent Trust Hub, Socket e Snyk estão em **Pass** (Snyk: Risk Level LOW, "No issues detected", 09/10/2026).
- **Integridade:** nas duas skills, o `git hash-object` do arquivo baixado bate com o blob da árvore no SHA fixado. Nenhum caractere Unicode invisível foi encontrado.
- **Auditoria automatizada do skills.sh:** desde 17/02/2026 o catálogo publica relatórios da Gen, da Socket e da Snyk na página de cada skill. Skills marcadas como maliciosas ficam ocultas na busca, e o CLI `skills@1.4.0+` mostra o risco antes de instalar. Esses relatórios complementam a revisão manual, mas não a substituem.
- **Instalação:** não use `npx skills add` (executa pacote npm). Instale manualmente copiando a pasta do ZIP para o diretório de skills do agente, após revisão.

## 3. Resumo operacional — verificação antes de afirmar sucesso

Antes de dizer que algo "compila", "passa nos testes", "foi corrigido" ou "está pronto", a sessão deve:

1. Decidir qual comando prova a afirmação. Por exemplo: `dotnet build` com exit 0 prova a compilação, e `dotnet test` com 0 falhas prova os testes. Lint ou "parece certo" não contam.
2. Rodar esse comando completo **agora, nesta mensagem**. Resultado de uma execução anterior não vale.
3. Ler a saída inteira, o exit code e a contagem de falhas e ignorados.
4. Se a evidência confirmar, afirmar **citando a evidência** (ex.: "`dotnet test`: Passed 34, Failed 0"). Se não confirmar, relatar o estado real.
5. Para correção de bug, reproduzir o sintoma original. Para teste de regressão, fazer o ciclo red-green (reverter a correção → teste falha → restaurar → passa).
6. Ao receber "sucesso" de um subagente, conferir o diff e rodar a verificação por conta própria. Para "fase concluída", reler o plano e checar item a item.
7. Palavras como "deve", "provavelmente" e "Pronto!" sem evidência são sinal para parar e verificar.

## 4. Candidatos vistos e descartados

Em dotnet/skills (`a273ceb8…`), as opções para diagnóstico de build/teste foram:
- `plugins/dotnet-msbuild/skills/binlog-failure-analysis`: analisa falhas de MSBuild via `.binlog`. **Descartada por ora.** O fluxo principal depende do servidor MCP `Microsoft.AITools.BinlogMcp`, que o `plugin.json` inicia com `dotnet dnx Microsoft.AITools.BinlogMcp --yes --prerelease`. Isso baixa e executa um pacote NuGet *prerelease* sem confirmação (rede + execução). O fallback por replay em texto (`dotnet msbuild x.binlog -fl …`) é seguro e pode ser usado manualmente. Fica como reserva se surgirem falhas de build opacas.
- `plugins/dotnet-msbuild/skills/binlog-generation`: obriga `/bl:{}` em todo build. Gera arquivos `.binlog`, que podem conter variáveis de ambiente e caminhos locais. Descartada como regra geral.
- `plugins/dotnet-msbuild/skills/troubleshoot-binlog-mcp`: só faz sentido junto com o MCP acima.
- Outras do repo (`filter-syntax`, `platform-detection`, `test-anti-patterns`, `convert-to-cpm`, `msbuild-antipatterns`): úteis, mas secundárias. Podem ser reavaliadas depois.

Vistos no skills.sh (busca por csharp/dotnet/wpf/windows testing, sem download):
- https://www.skills.sh/github/awesome-copilot/csharp-xunit — padrões de xUnit (GitHub).
- https://www.skills.sh/github/awesome-copilot/dotnet-best-practices — boas práticas .NET gerais.
- https://www.skills.sh/jcurbelo/skills/wpf-best-practices — WPF, autor individual e poucas instalações (~672).
- https://www.skills.sh/wshaddix/dotnet-skills/dotnet-wpf-modern — WPF moderno, autor individual (~380 instalações).
- https://www.skills.sh/affaan-m/ecc/windows-desktop-e2e — E2E desktop Windows (~9,2 mil instalações).
- https://www.skills.sh/microsoft/win-dev-skills/winui-ui-testing — testes de UI WinUI (Microsoft). É de WinUI, não de WPF.

Motivo do descarte nesta fase: as skills de WPF são de autores individuais com pouca adoção, e as demais são genéricas ou de outro stack. Nenhuma foi auditada linha a linha.

## 5. Fontes (acessadas em 26/11/2026)

- https://www.skills.sh/ — catálogo
- https://www.skills.sh/obra/superpowers/verification-before-completion — página da skill (291,9 mil instalações; auditorias Pass)
- https://www.skills.sh/obra/superpowers/verification-before-completion/security/agent-trust-hub — relatório Gen (SAFE, 15/09/2026)
- https://www.skills.sh/dotnet/skills/run-tests — página da skill (7,8 mil instalações; auditorias Pass)
- https://www.skills.sh/dotnet/skills/run-tests/security/snyk — relatório Snyk (LOW, 09/10/2026)
- https://www.skills.sh/dotnet/skills/binlog-failure-analysis — página da candidata descartada
- https://www.skills.sh/api/search?q=… — buscas csharp, dotnet, wpf, "windows testing"
- https://vercel.com/changelog/automated-security-audits-now-available-for-skills-sh — changelog de 17/02/2026
- https://github.com/obra/superpowers — repositório (LICENSE MIT; HEAD `22f0b463…`)
- https://raw.githubusercontent.com/obra/superpowers/22f0b463e7a5e579904dd6211a520321035526f7/skills/verification-before-completion/SKILL.md
- https://github.com/dotnet/skills — repositório (LICENSE MIT; HEAD `a273ceb8…`)
- https://raw.githubusercontent.com/dotnet/skills/a273ceb823340c260b796ef49113b399430472a9/plugins/dotnet-test/skills/run-tests/SKILL.md
- https://github.com/dotnet/skills/blob/a273ceb823340c260b796ef49113b399430472a9/plugins/dotnet-msbuild/plugin.json — manifesto com o servidor MCP `binlog`
