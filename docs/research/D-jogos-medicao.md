# Frente D — Jogos e medição (Fase 0, pesquisa)

Data da pesquisa: 26/11/2026. Escopo: aba "Jogos" do CataCarniça (C# .NET 10 + WPF, Windows 11 x64), que importa CSV do PresentMon (captura A e B), calcula métricas de frametime, desenha o gráfico e compara A/B. A captura ativa pela CLI do PresentMon é uma extensão opcional.

Como ler a evidência:
- **[DOC]**: confirmado na documentação oficial ou no código-fonte, na tag citada.
- **[RELATO]**: issue, fórum ou imprensa, com a versão citada.
- **[PENDENTE]**: não verificado nesta sessão. Precisa de teste em máquina Windows real.
- **[DECISÃO]**: escolha de projeto desta frente, sem fonte externa que a imponha.

O conteúdo web foi tratado como dado. Nenhum binário foi baixado: li apenas README, LICENSE e código-fonte em texto nas tags.

---

## 1. Resumo das decisões

1. **Versão de referência**: PresentMon **v2.6.0**, a "Latest" no GitHub, publicada em 21/09 (o ano não aparece na página; pela sequência das releases, é 2026). A v2.5.0 teve o download retirado por conflito do componente de serviço; use a 2.5.1 ou a 2.6.0. [DOC: página de releases]
2. **Licença**: MIT, Copyright (C) 2017-2024 Intel Corporation (`LICENSE.txt` na tag v2.6.0). [DOC] Redistribuir o .exe junto com o app é permitido pela MIT, desde que o aviso de licença vá junto. Mesmo assim, a decisão é **não empacotar**: o usuário aponta o caminho do executável. [DECISÃO]
3. **Executável**: o console app é distribuído como `PresentMon-<versão>-x64.exe`. O README da tag v2.6.0 dá como exemplo `PresentMon-2.3.1-x64.exe`, e a 2.0.0 trazia `-x64.exe` e `-x86.exe`. O nome exato do asset da 2.6.0 ficou **[PENDENTE]**, porque a lista de assets não carregou. A partir da 2.4.0 também existe `presentmon-cli` (CLI headless do *Capture App*, com o subcomando `dump-caps` na 2.6.0). Esse é outro produto e fica fora do MVP.
4. **MVP = importação de CSV**. A captura ativa fica opcional e exige que o usuário esteja no grupo **Performance Log Users** ou rode como administrador. Sem isso, a CLI falha com "failed to start trace session (access denied)". [DOC]
5. **Parser próprio** (sem CsvHelper e sem MathNet), com detecção de esquema por cabeçalho (seção 3.2), `CultureInfo.InvariantCulture` e `NA`/vazio tratados como ausentes.
6. **Série principal = `MsBetweenPresents`** (cadência de apresentação), a mesma métrica usada por CapFrameX e ComputerBase. Também exibimos a **cadência de exibição** (`MsBetweenDisplayChange`, sem NA) e `MsGPUBusy` quando existirem. A série usada vai sempre rotulada no relatório.
7. **Fórmulas canônicas** (seção 3.3):
   - FPS médio = 1000·N/Σms.
   - Percentis de frametime pelo método **R-8** (o mesmo `Quantile` do Math.NET que o CapFrameX usa).
   - "P1 FPS" = 1000/P99(ms).
   - "1% low" = **média dos k maiores frametimes, com k = ⌈N/100⌉** (aritmética inteira), convertida em FPS.
   - "0.1% low" segue a mesma regra, com k = ⌈N/1000⌉.
8. **Amostra mínima**: emitir aviso quando k < 10, ou seja, N < 1.000 para o 1% low e N < 10.000 para o 0.1% low. A duração por rodada fica entre 60 e 120 s. Recomendamos 3 rodadas por lado e calculamos o CV entre rodadas.
9. **A comparação A/B é sempre "descritiva"**. Rótulos automáticos: "dentro do ruído" quando |Δ%| ≤ 2·max(CV_A, CV_B); "sem estimativa de ruído" quando há uma única rodada. Não fazemos teste de hipótese. [DECISÃO]
10. **Gráfico: desenho próprio em WPF** (`StreamGeometry` congelada), com **decimação min/max por coluna de pixel** para preservar picos. ScottPlot.WPF (MIT) fica como plano B, e LiveCharts2 é descartado.
11. **Importar JSON do CapFrameX**: adiado para depois do MVP. O formato é documentado apenas pelo código (licença MIT), e o usuário pode exportar CSV.
12. **Anti-cheat**: o PresentMon consome ETW e não injeta código no jogo. Mesmo assim, o app mostra um aviso, não captura automaticamente e não usa overlay. Não encontrei relato de banimento pelo console app; isso fica **[PENDENTE]** como risco residual.

---

## 2. Matriz de capacidades

| capacidade | candidato | Windows e arquitetura | permissão | dados enviados | licença ou termos | custo e quotas | falhas conhecidas | teste a executar | decisão |
|---|---|---|---|---|---|---|---|---|---|
| Importar CSV de captura | Parser C# próprio | Win11 x64, .NET 10 | Leitura do arquivo escolhido pelo usuário | Nenhum (local) | Código próprio | Zero | O esquema muda entre versões (#468, 2.3.1); o README diverge do código (`CPUStartTime` × `CPUStartTimeInMs`) | Vetores T1–T7 e CSVs reais de 1.9.2, 2.3.0 e 2.6.0 | **Adotar (MVP)** |
| Captura ativa (CLI) | PresentMon console **v2.6.0** `PresentMon-2.6.0-x64.exe` [nome PENDENTE] | x64. Existe build x86 histórica (2.0.0). Versão mínima do Windows não declarada [PENDENTE] | Grupo Performance Log Users ou admin. Sem admin, processos de outras contas ou de vida curta aparecem como `<unknown>` | Nenhum (ETW local para CSV) | MIT (Intel) | Zero. Uma sessão ETW por nome | Conflito de sessão com outras ferramentas baseadas em PresentMon [RELATO CapFrameX]; a v2.5.0 foi retirada | Rodar como usuário comum fora do grupo (esperado: access denied), depois dentro do grupo; `--process_id` em um jogo DX12, um Vulkan e um DX11 | **Opcional, fase 2** |
| Captura via serviço (GUI e `presentmon-cli`) | Intel PresentMon Capture App e Service (MSI) | x64 | Instala um serviço (admin) | Nenhum declarado [PENDENTE] | MIT (repositório) | Zero | 2.5.0 retirada por conflito do serviço compartilhado | — | **Rejeitar** (instala serviço; peso) |
| Importar captura CapFrameX | JSON de sessão CapFrameX (`Session` → `Runs[]` → `CaptureData` com arrays `MsBetweenPresents`, `MsBetweenDisplayChange`, `Dropped`…) | Independente | Leitura de arquivo | Nenhum | MIT (CapFrameX, © 2018-2026 DevTechProfile) | Zero | Formato sem especificação pública. Precisa seguir o código-fonte [DOC: classes `Session`, `SessionRun`, `SessionCaptureData`] | Importar uma captura real e comparar o FPS médio com o mostrado no CapFrameX | **Adiar** (pós-MVP) |
| Métricas | Implementação própria (R-8, k = ⌈N/100⌉) | Independente | — | — | Próprio | Zero | Divergência de método frente ao CapFrameX nas bordas (T2, T3) | Vetores T1–T4 | **Adotar** |
| Gráfico de frametime | Desenho próprio (`StreamGeometry` + min/max por pixel) | WPF .NET 10 | — | — | Próprio | Zero | Interação (zoom e tooltip) é por nossa conta | 200 mil pontos: render < 50 ms; picos isolados visíveis | **Adotar** |
| Gráfico (plano B) | ScottPlot.WPF 5.1.59 (NuGet) | `net8.0-windows` (compatível com net10); depende de SkiaSharp.Views.WPF e OpenTK.GLWpfControl | — | Nenhum | MIT | Zero | Puxa binários nativos de Skia e OpenGL (aumenta o pacote) | Só se o desenho próprio falhar | **Plano B** |
| Gráfico (alternativa) | LiveCharts2 (`LiveChartsCore.SkiaSharpView.WPF` 2.x; estável 2.0.0 em 29/03/2026) | WPF, SkiaSharp | — | Nenhum | MIT [RELATO; conferir no LICENSE] | Zero | Foco em animação e MVVM, pesado para mais de 100 mil pontos [PENDENTE] | — | **Rejeitar** |
| Investigação manual | WPR/WPA (Windows Performance Toolkit) + `PresentMon --etl_file` | Win11 x64 | Admin para gravar o rastreamento | Nenhum | Ferramenta Microsoft | Zero | Os perfis de WPR que incluem os provedores de apresentação não foram verificados | Gravar um .etl com WPR e conferir se `--etl_file` gera CSV | **Só documentar** (fora do app) |

---

## 3. Contratos técnicos

### 3.1 Cabeçalhos CSV literais por versão

Fonte: `PresentMon/CsvOutput.cpp`, funções `WriteCsvHeader*`, em cada tag. Colunas entre `[...]` dependem de flags. "Padrão" significa sem flags de métricas.

**V1-legado, até 1.6.x**: as colunas de tempo usavam o prefixo "Ms…". A release 1.7.0 as renomeou para "ms…" e reordenou as colunas. [DOC: notas da 1.7.0 via newreleases.io]

**V1, de 1.7 a 1.9.2** (tag v1.9.2; padrão: `mTrackDisplay=true`, `mTrackGPU=false`, `mTrackInput=false`):
```
Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents,AllowsTearing,PresentMode,msUntilRenderComplete,msUntilDisplayed,msBetweenDisplayChange[,WasBatched,DwmNotified][,msUntilRenderStart,msGPUActive][,msGPUVideoActive][,msSinceInput][,QPCTime]
```
Quando `Dropped=1`, `msUntilDisplayed` e `msBetweenDisplayChange` são escritos como **0** (não como NA). [DOC: código v1.9.2]

**V1 emulado em 2.6.0** (`--v1_metrics`): igual ao anterior, mais `msFlipDelay` depois de `msBetweenDisplayChange`, e colunas opcionais `msDisplayTime`, `FrameId` e `Etw*`. [DOC: código v2.6.0]

**V2.0.0, padrão** (tag v2.0.0; o CSV traz uma única coluna de tempo, conforme a unidade escolhida):
```
Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,CPUStartTime,CPUBusy,CPUWait,GPULatency,GPUBusy,GPUWait,[VideoBusy,]DisplayLatency,DisplayedTime,ClickToPhotonLatency
```
Não existe coluna `FrameTime` nem `MsBetweenPresents`.

**V2-puro, de 2.1 a 2.3.0** (tag v2.3.0, padrão), que também corresponde a `--v2_metrics` em 2.3.1+:
```
Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,[FrameType,]CPUStartTime,FrameTime,CPUBusy,CPUWait,GPULatency,GPUTime,GPUBusy,GPUWait,[VideoBusy,]DisplayLatency,DisplayedTime,AnimationError,AnimationTime,AllInputToPhotonLatency,ClickToPhotonLatency[,InstrumentedLatency]
```
Na 2.6.0 com `--v2_metrics`, `MsFlipDelay` aparece depois de `AnimationTime`.

**V2-unificado, de 2.3.1 a 2.6.0** (tag v2.6.0, padrão sem flags; unidade padrão = milissegundos):
```
Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,TimeInMs,MsBetweenSimulationStart,MsBetweenPresents,MsBetweenDisplayChange,MsInPresentAPI,MsRenderPresentLatency,MsUntilDisplayed,CPUStartTimeInMs,MsBetweenAppStart,MsCPUBusy,MsCPUWait,MsGPULatency,MsGPUTime,MsGPUBusy,MsGPUWait,MsAnimationError,AnimationTime,MsFlipDelay,MsAllInputToPhotonLatency,MsClickToPhotonLatency
```
Colunas opcionais e variantes:
- `VidPnSourceId,LayerIndex` entram depois de `PresentFlags` e `PresentId` vai no final, com `--write_display_metadata`.
- `FrameType` com `--track_frame_type`; `HybridPresent` com `--track_hybrid_present`; `MsPCLatency` com `--track_pc_latency`; `MsVideoBusy` com `--track_gpu_video`; `MsInstrumentedLatency` com `--track_app_timing`.
- A coluna de tempo vira `TimeInQPC`/`CPUStartQPC` com `--qpc_time`, `CPUStartQPCTimeInMs` com `--qpc_time_ms` e `TimeInDateTime`/`CPUStartDateTime` com `--date_time`.
- A 2.3.1 (issue #468) é igual, sem `MsFlipDelay`.

**Divergência documentada**: o README-ConsoleApplication da v2.6.0 lista `CPUStartTime`, `DisplayLatency` e `DisplayedTime` como colunas padrão, mas o código da mesma tag escreve `CPUStartTimeInMs` e não escreve `DisplayLatency`/`DisplayedTime` sem `--v2_metrics`. **Vale o código.** [DOC: comparação README × CsvOutput.cpp, v2.6.0]

**O que a issue #468 registrou** ("PresentMon CSV Header Format Changed in v2.3.1") [RELATO, v2.3.1]:
- As colunas ganharam o prefixo `Ms` (`CPUBusy`→`MsCPUBusy` etc.) e `CPUStartTime` virou `CPUStartTimeInMs`.
- Voltaram `MsBetweenPresents`, `MsBetweenDisplayChange` e `MsUntilDisplayed`.
- Saíram `FrameTime`, `DisplayLatency` e `DisplayedTime`.
- Um mantenedor da Intel afirmou que `FrameTime` corresponde a `MsBetweenAppStart`. Um participante (autor do RTSS) contestou o mapeamento `FrameTime → MsBetweenDisplayChange`: `MsBetweenAppStart` mede o lado da entrada e `MsBetweenDisplayChange` o da saída, que divergem com frame generation, flip metering ou composição do DWM. A thread não mostra nenhuma versão com correção.

**Valores e formato** [DOC: código v2.6.0]:
- Todos os tempos estão em ms, exceto as colunas `*InSeconds`.
- Números saem com `%.*lf` (até 14 casas) e ponto decimal.
- `SwapChainAddress` vem como `0x%016llX`.
- `NA` é escrito quando a métrica não existe: `MsBetweenDisplayChange` e `MsUntilDisplayed` quando o valor é 0 (frame não exibido), e `MsBetweenSimulationStart`, `MsAnimationError`, `MsPCLatency` etc. quando não há dado.
- Desde a 2.0.0, o Capture App também escreve `NA` em vez de 0. [DOC: notas da 2.0.0/2.1.0]
- O nome do processo pode ser `<unknown>` (2.x) ou `<error>` (1.x).

### 3.2 Regra de detecção de esquema
Procedimento [DECISÃO]:
1. Ler a primeira linha não vazia, remover o BOM e separar por vírgula.
2. Comparar nomes **sem diferenciar maiúsculas** (cobre `Ms`/`ms`) e mapear o índice de cada coluna.
3. Avaliar as regras abaixo **na ordem**. A primeira que casar define o esquema.

| # | Condição | Esquema | Série "apresentação" | Série "exibição" | Tempo (eixo X) |
|---|---|---|---|---|---|
| 1 | Tem `Dropped` e `msBetweenPresents` | V1 (≤1.9.x, ou 2.x com `--v1_metrics`) | `msBetweenPresents` | `msBetweenDisplayChange`, só onde `Dropped=0` e valor > 0 | `TimeInSeconds` ×1000 |
| 2 | Tem `MsBetweenPresents` e `MsBetweenAppStart` | V2-unificado (2.3.1+) | `MsBetweenPresents`; alternativa: `MsBetweenAppStart` | `MsBetweenDisplayChange` ≠ NA | `TimeInMs`; `TimeInSeconds` ×1000 |
| 3 | Tem `FrameTime` e `CPUBusy` | V2-puro (2.1–2.3.0, ou `--v2_metrics`) | `FrameTime` (cadência de início do app) | `DisplayedTime` ≠ NA [PENDENTE: deslocado em 1 frame em relação a `MsBetweenDisplayChange`] | `CPUStartTime` |
| 4 | Tem `CPUBusy` e `CPUWait`, sem `FrameTime` | V2.0.0 | `CPUBusy + CPUWait` [PENDENTE: validar] | `DisplayedTime` | `CPUStartTime` |
| 5 | Nenhuma das anteriores | Não suportado | — | — | Mostrar as colunas encontradas e recusar |

Regras complementares:
- **Agrupamento**: separar por (`Application`, `ProcessID`, `SwapChainAddress`). Por padrão, usar o grupo com a maior Σ da série principal e deixar o usuário trocar. **Nunca misturar swap chains** na mesma série.
- **Valores ausentes**: `NA`, vazio, não numérico, ≤ 0 ou não finito viram ausentes. Contar e informar quantos foram descartados por coluna.
- **Eixo X**: usar a soma acumulada da série escolhida, que dispensa a frequência do QPC. A coluna de tempo serve só para validação (com tolerância). Se a coluna for QPC ou DateTime, ignorar.
- **Locale**: sempre `InvariantCulture`. Se o arquivo tiver sido regravado no Excel em pt-BR (separador `;`, decimal `,`), recusar com uma mensagem clara.

### 3.3 Fórmulas
Seja S a série escolhida em ms, com os ausentes já removidos, N = |S|, T = ΣS e x₍₁₎ ≤ … ≤ x₍N₎ a série ordenada.
- **FPS médio** = 1000·N / T. A média de 1000/xᵢ superestima o FPS e **não deve ser usada**. A fórmula é a mesma do CapFrameX: `sequence.Count * 1000 / sequence.Sum()`. [DOC: CapFrameX `FrametimeStatisticProvider.cs`]
- **Percentil R-8** (Hyndman-Fan 8; padrão do `Statistics.Quantile` do Math.NET, chamado pelo CapFrameX):
  - se p < (2/3)/(N+1/3), Q = x₍₁₎;
  - se p ≥ (N−1/3)/(N+1/3), Q = x₍N₎;
  - caso contrário, h = (N+1/3)·p + 1/3, j = ⌊h⌋ e Q = x₍j₎ + (h−j)·(x₍j+1₎ − x₍j₎).
- **P50, P95 e P99 de frametime (ms)** pelo R-8. **"P1 FPS" = 1000 / P99(ms)**, calculado no domínio do frametime.
  - O CapFrameX calcula P1 sobre o vetor de FPS (`Quantile(fps, 0.01)`). Com interpolação os dois resultados divergem nas descontinuidades (T2), por isso o relatório diz "P1 (domínio frametime)". [DOC: código CapFrameX]
- **1% low (média)**: k₁ = max(1, (N + 99) div 100), em inteiros, sem ponto flutuante. O valor é 1000·k₁ / (soma dos k₁ maiores frametimes).
- **0.1% low (média)**: k₀.₁ = max(1, (N + 999) div 1000), com a mesma fórmula.
  - Exemplos de k₁: N=99→1, N=100→1, N=101→2, N=1000→10, N=1001→11.
- **Variantes do CapFrameX** (não adotadas; servem só para conferência):
  - "1% low average": média dos xᵢ ≥ R-8(S, 0,99). Com empates no limiar, inclui frames demais (T3).
  - "1% low integral" (CapFrameX ≥ 1.5.3, equivalente ao Afterburner): ordenar em ordem decrescente e acumular até atingir 1% de T. O frame que cruza o limiar dá o FPS. [DOC: blog CapFrameX e código]
- **Máximo** = x₍N₎. **% do tempo acima de L ms** = Σ{xᵢ > L} / T.
- **GPU Busy (indicador)**: razão = Σ`MsGPUBusy` / Σ`MsBetweenPresents` sobre as linhas que têm as duas colunas. Perto de 1 sugere limite de GPU; bem abaixo de 1, limite de CPU ou driver. É **descritivo**, não um diagnóstico. A definição de `MsGPUBusy` está no README 2.6.0: tempo em que pelo menos um engine da GPU executa trabalho do processo-alvo.
- **Estabilidade entre rodadas**: CV = s/x̄, com s = desvio-padrão amostral (n−1), calculado para o FPS médio e para o 1% low de cada lado.
- **Comparação A/B**: Δ% = 100·(B−A)/A por métrica, com o rótulo definido no item 9 do resumo. Usar no mínimo 3 rodadas de 60–120 s por lado.
- **Avisos de amostra**: N < 1.000 ou k₁ < 10 gera "1% low pouco confiável"; N < 10.000 gera "0.1% low pouco confiável". O blog do CapFrameX recomenda P0.1 só acima de 1.000 frames e alerta que 2–3 frames variam entre rodadas; o fórum da ComputerBase mostra P1 saltando entre ~20 e ~70 ms com 999 vs 1001 frames.

### 3.4 Diferença entre as cadências
- `MsBetweenPresents`: intervalo entre chamadas de Present() consecutivas. É a cadência de **apresentação** e a métrica histórica de CapFrameX e ComputerBase.
- `MsBetweenAppStart` (2.3.1+), antigo `FrameTime`: intervalo entre inícios de trabalho de CPU de frames consecutivos.
- `MsBetweenDisplayChange`: quanto tempo o frame anterior ficou na tela antes deste. É a cadência de **exibição**, mais perto do que o jogador vê. Fica NA em frames não exibidos.

Com VRR, frame generation, vsync ou composição do DWM, essas cadências divergem. Por isso o relatório mostra as duas, e A/B só compara a mesma série. [DOC: README 2.6.0; RELATO: #468; Igor'sLAB]

### 3.5 Vetores de teste (resultados esperados; tolerância 1e-9 relativa)
**T1**, série de 10 (ms): `16,17,16,18,16,17,16,33,16,50`. N=10, T=215.
- FPS médio = **46,511628**. A média de 1000/x daria 53,600564, o valor **errado**.
- P50 R-8 = **16,5**. P95 R-8 = **50** (corte no topo; para referência, R-7 = 42,35 e nearest-rank = 50). P99 R-8 = **50**, logo P1 FPS = **20,0**.
- k₁ = 1, 1% low = **20,0**. k₀.₁ = 1, 0.1% low = **20,0**. Máx = 50 ms.
- Deve emitir o aviso "amostra insuficiente".

**T2**, 990×10 ms + 10×40 ms (N=1000, T=10300):
- FPS médio = **97,087379**.
- P99 R-8 = **29,9** ms, logo P1 = **33,444816** FPS. Para referência: R-7 = 10,3 e nearest-rank = 10.
- P1 do CapFrameX (R-8 sobre o vetor de FPS) = **50,25**, um teste que documenta a divergência.
- k₁ = 10, 1% low = **25,0**. k₀.₁ = 1, 0.1% low = **25,0**. 1% low integral = 25,0.

**T3**, 995×10 ms + 5×40 ms (N=1000, T=10150):
- FPS médio = **98,522167**. P99 R-8 = 10, logo P1 = **100,0**.
- 1% low (k₁ = 10) = 1000·10/(5·40 + 5·10) = **40,0**. 0.1% low = **25,0**.
- "1% low average" do CapFrameX = 98,522167. O empate no limiar inclui os 1000 frames, e é por isso que o método foi rejeitado.

**T4** (CV), FPS médio em 3 rodadas `142,145,139`: x̄ = 142, s = **3,0**, CV = **2,1127%**.

**T5** (parser 2.6.0): cabeçalho V2-unificado com 3 linhas, MsBetweenPresents = `16.6670`, `16.6660`, `33.3330`, e a 3ª linha com `MsBetweenDisplayChange=NA`.
- Esperado: esquema = V2-unificado, série de apresentação com N=3 e série de exibição com N=2 (1 ausente informado).

**T6** (detecção): cabeçalho da v1.9.2 → V1. Cabeçalho da 2.3.0 → V2-puro. Cabeçalho da 2.6.0 → V2-unificado. Cabeçalho com `;` → recusa. Dois `SwapChainAddress` no mesmo PID → 2 grupos.

**T7** (k inteiro): N = 99, 100, 101, 1000, 1001 → k₁ = 1, 1, 2, 10, 11.

### 3.6 Captura ativa (opcional): linha de comando proposta
```
PresentMon-2.6.0-x64.exe --process_id <PID> --output_file "<dir>\A-run1.csv" --timed 90 --terminate_after_timed
  --session_name CataCarnica_<n> --stop_existing_session --no_console_stats --terminate_on_proc_exit
```
- Todos os argumentos estão confirmados no README da v2.6.0.
- Não usar `--exclude_dropped`: quebra a série de exibição e a contagem.
- Não usar `--v1_metrics` nem `--v2_metrics`: o padrão da 2.6.0 já traz as duas cadências.
- Usar `--delay 10` como aquecimento curto, ou fazer uma rodada de aquecimento sem gravar.
- `--process_id` evita o problema de `<unknown>` com `--process_name` sem admin.
- Encerrar pelo próprio `--timed`. O app não deve matar o processo, para não deixar a sessão ETW órfã; se isso acontecer, `--stop_existing_session` resolve na próxima execução.
- **[PENDENTE]**: código de saída e mensagens em conta comum, e o comportamento de `--restart_as_admin` (UAC) quando chamado de um processo filho. Esse argumento **não deve** ser usado: elevação só se o usuário pedir.

### 3.7 Gráfico
- Desenhar em um `FrameworkElement.OnRender`, ou em um `DrawingVisual`, com uma `StreamGeometry` congelada (`Freeze()`).
- Se N ≤ 2× a largura em pixels, plotar todos os pontos.
- Caso contrário, dividir o eixo X em buckets de 1 pixel e emitir **min e max** de cada bucket, na ordem temporal. Isso garante que todo pico apareça.
- O LTTB (Steinarsson, 2013) escolhe um ponto por bucket e pode esconder o segundo pico de um mesmo bucket. Os estudos de Van Der Donckt et al. (arXiv 2304.00900 e 2305.00332) comparam MinMax, M4 e LTTB e propõem pré-seleção MinMax para LTTB.
- As métricas **sempre** usam a série completa, nunca a decimada.
- Linhas horizontais: P99 e as referências de 16,67 e 33,33 ms.
- No modo A/B, sobrepor as duas séries com o eixo X normalizado (tempo desde o início).

---

## 4. Metodologia A/B (condições equivalentes)
Checklist registrado junto com cada captura [DECISÃO, baseada nas práticas citadas por CapFrameX e ComputerBase]:
- Mesmos jogo, build, cena ou rota, resolução, preset, upscaler/frame generation, limite de FPS, vsync/VRR, driver, plano de energia e monitor (Hz).
- Comparar a distribuição de `PresentMode`, `SyncInterval` e `AllowsTearing` entre A e B. Se divergirem, emitir um aviso automático, por exemplo "A em Independent Flip, B em Composed: Flip".
- Aquecimento: uma rodada descartada, ou os primeiros 10 s descartados. A compilação de shaders e PSO gera picos na primeira passagem; a v2.6.0 passou a rastrear compilação de PSO do D3D12 no CSV.
- Três rodadas por lado, de 60 a 120 s, alternando A, B, A, B quando possível para diluir efeitos térmicos. Fechar overlays e outras ferramentas de captura.
- O relatório sempre diz "comparação **descritiva**": média ± s das rodadas, Δ% e o rótulo de ruído. Sem p-valor, sem "melhor/pior" categórico.

---

## 5. Riscos
| Risco | Evidência | Mitigação |
|---|---|---|
| Mudança de esquema do CSV entre versões | #468 [RELATO, 2.3.1]; README ≠ código [DOC, 2.6.0] | Detecção por cabeçalho (3.2), CSVs de amostra versionados nos testes, mensagem clara para esquema desconhecido |
| Acesso negado ao ETW em conta comum | README 2.6.0 e 1.9.2 [DOC] | Captura opcional; instrução para entrar no grupo Performance Log Users (compmgmt.msc, uma vez como admin, depois logoff); fallback para importar CSV |
| Processos `<unknown>` sem admin | README 2.6.0 [DOC] | Usar `--process_id`, escolhido em uma lista de processos do próprio app |
| Anti-cheat | O PresentMon só consome ETW, sem injeção [DOC: README]. Relato no fórum da EA (BF2042, anti-cheat Javelin): overlays de terceiros como o RTSS deixaram de funcionar e usuários recorreram ao overlay do Intel PresentMon. Relato na comunidade Intel: FACEIT bloqueia a *injeção* do Intel GPA. Nenhum relato de banimento pelo console app foi encontrado [PENDENTE] | Sem injeção e sem overlay. Aviso na UI: "use por sua conta em jogos com anti-cheat em nível de kernel". Recomendar capturas em modo offline ou single-player quando possível |
| O overlay altera a cadência | 2.3.1 adicionou uma opção para desligar o alpha blending do overlay "para reduzir impacto no present timing" [DOC: notas da 2.3.1] | O app não usa overlay; recomendar fechar RTSS e Game Bar durante a medição |
| Conflito com outras ferramentas de captura (CapFrameX, HWiNFO, AIDA64) | Docs do CapFrameX: recomendam desligar métricas de FPS concorrentes e fechar processos PresentMon [RELATO, CapFrameX 1.7.8+] | `--session_name` exclusivo e `--stop_existing_session` só para a própria sessão |
| Release retirada | v2.5.0 removida [DOC] | Fixar a versão testada (2.6.0); validar o executável escolhido com `--help` e mostrar a versão detectada [PENDENTE: há flag de versão?] |
| OpenGL/Vulkan com menos instrumentação | README 2.6.0: Runtime "Other" tem métricas de CPU menos precisas [DOC] | Rotular o runtime no relatório |
| HAGS e rastreamento de GPU | O README 2.6.0 tem uma seção sobre isso (não lida em detalhe) [PENDENTE] | Ler e testar com HAGS ligado e desligado |
| Excesso de confiança em 0.1% low | Blog do CapFrameX; fórum da ComputerBase [RELATO] | Avisos de k < 10; 0.1% fica oculto por padrão com N < 10.000 |

---

## 6. Fontes (acesso em 26/11/2026)
- PresentMon, releases (v2.6.0 Latest; notas da 2.6.0, 2.5.1, 2.5.0, 2.4.x, 2.3.x, 2.2.0, 2.1.x): https://github.com/GameTechDev/PresentMon/releases e https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.0
- README-ConsoleApplication.md, **tag v2.6.0**: https://raw.githubusercontent.com/GameTechDev/PresentMon/v2.6.0/README-ConsoleApplication.md
- README.md, **tag v2.6.0** (permissões, troubleshooting): https://raw.githubusercontent.com/GameTechDev/PresentMon/v2.6.0/README.md
- LICENSE.txt, **tag v2.6.0** (MIT): https://raw.githubusercontent.com/GameTechDev/PresentMon/v2.6.0/LICENSE.txt
- CsvOutput.cpp nas **tags v2.6.0, v2.3.1, v2.3.0, v2.0.0 e v1.9.2**: `https://raw.githubusercontent.com/GameTechDev/PresentMon/<tag>/PresentMon/CsvOutput.cpp`
- CommandLine.cpp nas **tags v2.6.0, v2.3.0 e v1.9.2** (padrões das flags): `https://raw.githubusercontent.com/GameTechDev/PresentMon/<tag>/PresentMon/CommandLine.cpp`
- README.md, **tag v1.9.2** (colunas 1.x; "Performance Log Users ou admin"): https://raw.githubusercontent.com/GameTechDev/PresentMon/v1.9.2/README.md
- Issue #468 ("CSV Header Format Changed in v2.3.1"): https://github.com/GameTechDev/PresentMon/issues/468
- Notas da 1.7.0 (renomeação Ms→ms), 2.0.0 (NA e assets x64/x86) e 2.3.1: https://newreleases.io/project/github/GameTechDev/PresentMon/release/v1.7.0, https://newreleases.io/project/github/GameTechDev/PresentMon/release/v2.0.0, https://newreleases.io/project/github/GameTechDev/PresentMon/release/v2.3.1
- CapFrameX blog, "Explanation of different performance metrics" (31/05/2020, atualizado em 10/08/2022 para a 1.7.0): https://www.capframex.com/blog/post/Explanation%20of%20different%20performance%20metrics
- CapFrameX, nota da versão 1.5.3 (1% low passa a ser baseado em tempo): https://www.capframex.com/news/detail/New%20version%201.5.3
- CapFrameX, código (branch master, acessado nesta data): `source/CapFrameX.Statistics.NetStandard/FrametimeStatisticProvider.cs` e `source/CapFrameX.Data.Session/Classes/{Session,SessionRun,SessionCaptureData}.cs`; LICENSE (MIT): https://raw.githubusercontent.com/CXWorld/CapFrameX/master/LICENSE
- Wiki do CapFrameX (conflitos com HWiNFO/AIDA64): https://github.com/CXWorld/CapFrameX/wiki
- Math.NET Numerics: quantil R-8 como padrão: https://numerics.mathdotnet.com/DescriptiveStatistics e https://numerics.mathdotnet.com/api/MathNet.Numerics.Statistics/SortedArrayStatistics.htm
- Fórum ComputerBase, "Unterschied 1% Low und P1" (16/01/2025): https://www.computerbase.de/forum/threads/unterschied-1-low-und-p1.2226326/
- ComputerBase, metodologia de 2017 (P99 de frametime em FPS): https://www.computerbase.de/artikel/grafikkarten/grafikkarten-testsystem-2017.59427/seite-2 (lido só pelo trecho da busca)
- ComputerBase, "PresentMon Beta… GPU Busy" (08/2023; a redação usa CapFrameX): https://www.computerbase.de/2023-08/presentmon-beta-test/ (lido só pelo trecho da busca)
- Igor'sLAB, MsBetweenPresents × MsBetweenDisplayChange: https://www.igorslab.de/en/look-into- (lido só pelo trecho da busca)
- Fórum da EA, anti-cheat de BF2042 e apps de terceiros [RELATO]: https://forums.ea.com/discussions/battlefield-2042-technical-issues-en/re-new-anticheat-broke-all-3rd-party-app-support/6968866
- Comunidade Intel, FACEIT bloqueia a injeção do GPA [RELATO]: https://community.intel.com/t5/Intel-Graphics-Performance/%C4%B0ntel-Gpa-blocked/m-p/1639753
- ScottPlot.WPF no NuGet (5.1.59, net8.0-windows, dependências): https://feed.nuget.org/packages/ScottPlot.WPF/5.1.59
- LiveCharts2 no NuGet (2.0.0 em 29/03/2026; 2.0.5 e 2.2.0): https://www.nuget.org/packages/LiveChartsCore e https://www.nuget.org/packages/LiveChartsCore.SkiaSharpView/
- Decimação: Van Der Donckt et al., arXiv 2304.00900 (avaliação de MinMax, M4 e LTTB) e arXiv 2305.00332 (MinMaxLTTB); tese de Steinarsson (2013): https://skemman.is/bitstream/1946/15343/3/SS_MSthesis.pdf
