# Testes locais no Windows físico

O build e os testes do Core rodam no CI (Windows Server 2025) e em Linux. O que depende do seu Windows (WMI com sua conta, Defender, Shell/Lixeira, DXGI, sensores, jogos) **precisa ser confirmado aqui**. Registre o resultado em `docs/STATUS.md` (ou me envie a saída sanitizada).

## 1. Automático (somente leitura, sem elevação)

```powershell
cd "E:\Misc Projects\catacarnica"
powershell -ExecutionPolicy Bypass -File .\scripts\Test-Local.ps1
```

Evidência esperada: `out\preflight.txt` e as linhas `OK: restore`, `OK: build Release`, `OK: test Release` e `OK: publish`.

## 2. Roteiro manual (≈ 20 min)

Abra `out\CataCarnica\CataCarnica.exe` **sem** "Executar como administrador".

| # | Teste | Como | Esperado | Ref. |
|---|---|---|---|---|
| L1 | Estado da proteção | Visão geral | Estado do Defender coerente com Segurança do Windows (ativo/passivo/inativo/indisponível/acesso insuficiente), separado da "varredura eventual" | A §4 |
| L2 | Hardware | Hardware → Coletar | CPU, RAM por slot, GPU com VRAM > 4 GiB correta (comparar com Gerenciador de Tarefas), discos com mídia/barramento; campos ausentes com motivo, nunca 0 | C-T1…T6 |
| L3 | ClamAV ausente | Varredura com uma pasta pequena | "Somente hash calculado" e SHA-256 por item | Fase 1 |
| L4 | ClamAV presente | Instale o ClamAV 1.5.x oficial → Atualizar base → varrer pasta pequena com nome acentuado | Itens "Sem detecção local", resumo "Sem detecções nesta varredura" só com cobertura completa | A-T1…T8 |
| L5 | Cancelamento | Varra uma pasta grande e cancele | Estado "Cancelada", itens restantes "Ignorado", mensagem sobre parada do scanner | A §3.5 |
| L6 | EICAR (opcional) | Somente se quiser, em pasta descartável, com a proteção vigente | Detecção local; nada é removido pelo app; o Defender ativo pode remover antes | A-T20 |
| L7 | Lixeira | Armazenamento → "Testar a Lixeira neste PC" | Mensagem de sucesso e o arquivo de teste aparece na Lixeira | E-T-R1 |
| L8 | Limpeza com fixture | Crie `%TEMP%\cc-teste\a.bin` (1 MB), analise a pasta, selecione, prévia Lixeira, confirme | Item enviado à Lixeira; restaurável; saldo medido por volume | E §4 |
| L9 | Item alterado | Repita L8, mas altere o arquivo depois da prévia | "Mudou desde a análise", arquivo preservado | E-T-R8 |
| L10 | Diagnóstico | Diagnóstico → Executar | Achados com fonte e horário; Kernel-Power 41 com a ressalva de causa | C-T7 |
| L11 | Jogos | Grave 60 s com PresentMon 2.6 (`--process_id`) e importe em A; repita em B | Métricas, gráfico e comparação "descritiva" | D-T5 |
| L12 | Plano de energia | Ações → escolher outro plano → Aplicar → Reverter | Releitura confirma; registro com antes/depois | Fase 7 |
| L13 | Interface | 1024×768 com escala 125% e 150%; navegue só com teclado; tema escuro e alto contraste | Sem cortes (rolagem), foco visível, rótulo junto de cada cor | F-01…F-04 |
| L14 | Encerramento | Feche o app e abra o Gerenciador de Tarefas → Inicializar | Nenhum processo `CataCarnica` restante; nenhum item de inicialização criado | Fase 8 |

### 2.1 Versão 2 (código próprio, ao vivo)

| # | Teste | Como | Esperado | Ref. |
|---|---|---|---|---|
| L15 | Sensores ao vivo | Aba "Sensores ao vivo" sem elevação, depois "Reabrir como administrador" | Uso/clock de CPU, RAM, GPU (uso, VRAM; temperatura/clock/ventoinha da GPU NVIDIA/AMD/Intel quando o driver expõe), discos; temperatura de CPU marcada como indisponível; valores próximos ao Gerenciador de Tarefas; coleta para ao sair da aba | v2/S |
| L16 | Jogo ao vivo — permissão | Aba "Jogo ao vivo (FPS)" sem elevação → Iniciar captura | Mensagem pedindo administrador ou grupo "Usuários de log de desempenho" (não trava, não fecha) | v2/J §4 |
| L17 | Jogo ao vivo — FPS | Como administrador: abra um jogo DirectX 11/12 com limite de FPS fixo (ex.: 60), Iniciar captura, escolha o processo | FPS ≈ limite, frametime ≈ 16,7 ms, gráfico andando; a própria janela do CataCarniça não aparece na lista | v2/J §8 |
| L18 | Jogo ao vivo × PresentMon | Grave 60 s no app e, ao mesmo tempo, `PresentMon --process_id <pid> --no_track_display --timed 60`; importe os dois em A e B | Diferença de FPS médio e 1% low abaixo de 1–2 %; "eventos perdidos" = 0 | v2/J §8 |
| L20 | Motor próprio — sem listas | Varredura (motor CataCarniça) de `C:\Windows\System32\drivers\etc` e de uma pasta de jogos | Itens "Sem detecção local"; arquivos do Windows com "Assinatura: catálogo"; nenhum travamento; anotar quantos ficam "Suspeito" (falsos positivos) | v2/V T-E8 |
| L21 | Lista MalwareBazaar | Salvar Auth-Key → Baixar lista recente; repetir no mesmo dia | Contagem de hashes exibida; segunda tentativa recusada pelo limite de 24 h; a chave não aparece em nenhuma mensagem | v2/V §4 |
| L22 | EICAR (opcional) | Somente se quiser: crie o arquivo de teste EICAR numa pasta descartável (o Defender pode removê-lo antes) e varra | "Detecção local: Teste EICAR (regra CC.Teste.EICAR)" | v2/V T-R1m |
| L23 | Quarentena | Com um arquivo benigno de teste marcado como suspeito/inconclusivo (ou o EICAR do L22), "Mover para a quarentena" → Restaurar | Some da pasta, aparece na lista; volta com o mesmo SHA-256 e a marca "veio da internet" | v2/V T-Q1 |
| L24 | Monitor | Ligar o monitor e baixar um arquivo qualquer pelo navegador | Uma linha no monitor depois que o download termina; nenhum erro no navegador | v2/V T-M1 |
| L25 | AMSI | Ligar o AMSI e varrer um `.ps1` comum seu | Motor AMSI "Sem achado" (ou "Indisponível" sem antivírus ativo); nunca "limpo" por falha | v2/V T-A1 |
| L19 | Jogo ao vivo — limpeza | Saia da aba e rode `logman query -ets` num terminal | Nenhuma sessão `CataCarnica-JogoAoVivo` aberta | v2/J §7 |

### 2.2 Telas simples (redesenho de 27/11)

| # | Teste | Como | Esperado |
|---|---|---|---|
| L26 | Primeira abertura | Apague `%LocalAppData%\CataCarnica\configuracoes.json` (ou use um usuário novo) e abra o app | Início mostra "Bem-vindo ao CataCarniça" com um único botão principal "Verificar agora" |
| L27 | Procurar vírus | Início → Verificar agora | Proteção mostra o progresso e termina com "Nada encontrado em N arquivos" (faixa verde) ou a lista do que precisa de atenção; nenhum termo técnico fora de "Mostrar detalhes técnicos" |
| L28 | Pôr de lado e desfazer | Com um item na lista (ex.: EICAR do L22), "Pôr de lado" e depois "Desfazer" | O arquivo some e volta para o mesmo lugar; "Arquivos postos de lado (N)" atualiza |
| L29 | Vigiar novos downloads | Deixe ligado (padrão), baixe o EICAR pelo navegador (se o Defender deixar) | Faixa vermelha no topo "Download suspeito: …" com "Ver" |
| L30 | Desempenho | Abra sem e com administrador, com um jogo aberto | Sem admin: painel escuro pede "Reabrir como administrador". Com admin: FPS grande, "nos piores momentos", gráfico, "Gravar 60 segundos" conta até 0 e mostra a média |
| L31 | Espaço em disco | Ver o que ocupa mais → Mandar para a Lixeira | Itens temporários vão para a Lixeira; aviso de que o espaço só volta ao esvaziar a Lixeira |
| L32 | Tema e tamanho | Tema claro e escuro do Windows; janela pequena (1024×768 a 125%) | Faixas e etiquetas legíveis nos dois temas; botões principais azul-petróleo com texto branco; nada cortado (rolagem) |
| L33 | Mais ferramentas | Abrir cada cartão e usar "‹ Mais ferramentas" para voltar | Todas as telas antigas abrem; o menu lateral mostra "Mais ferramentas" selecionado |
| L34 | PC inteiro sem administrador | Proteção → Verificar o PC inteiro… → "Não" | Verifica os discos internos; no fim, "N arquivos não puderam ser lidos" lista pastas sem permissão |
| L35 | PC inteiro como administrador | Proteção → Verificar o PC inteiro… → "Sim" (reabre elevado e já começa) | Barra por partes ("Parte 3 de 18: C:\Program Files"); bem menos arquivos não lidos; o PC não suspende durante a verificação; "Parar" e "Continuar de onde parou" funcionam |

## 3. O que mandar de volta

Só campos sanitizados: versão/build do Windows, resultado de cada linha (ok/falhou + mensagem), versões de ClamAV/PresentMon. Não envie listagens de disco, relatórios completos de CPU-Z/HWMonitor, chaves ou caminhos pessoais.
