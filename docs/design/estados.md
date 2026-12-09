# Estados das telas (craft-states)

Cada item: **aplica** (o que a tela mostra), **não aplica** (por quê) ou **pergunta**.

## 1 · Início
- Padrão — aplica: 3 linhas de estado + 3 ações; uma ação principal.
- Primeira vez (nunca verificou) — aplica: linha "Você ainda não verificou este PC" e "Verificar agora" em destaque.
- Antivírus do Windows desligado — aplica: linha âmbar com "Abrir Segurança do Windows".
- Não deu para ler o estado do Windows — aplica: linha cinza "Não deu para ver o antivírus do Windows" (nunca "desligado").
- Disco quase cheio — aplica: linha âmbar com o espaço exato que sobra.
- Vários discos / nomes longos — aplica: só o disco mais cheio aparece; o resto fica em Espaço em disco.
- Outra pessoa / permissões — não aplica: um usuário só.

## 2 · Proteção
- Pronta — aplica: "Verificar agora" + "Escolher outra pasta…" + chave "Vigiar novos downloads".
- Lista de vírus conhecidos não baixada — aplica: aviso âmbar acima do botão com "Como baixar".
- Verificando — aplica: barra, "812 de 1.284 arquivos", arquivo atual, "Parar".
- Demorando (pasta grande) — aplica: depois de 10 s, "Ainda trabalhando: pastas grandes levam alguns minutos".
- Parada por você — aplica: "Você parou a verificação. 812 de 1.284 arquivos verificados, nada encontrado neles."
- Nada encontrado — aplica: faixa verde, número exato, aviso de que não é garantia.
- Encontrou algo (1, 2 ou 40 itens) — aplica: lista com rolagem; acima de 10, "Mostrar todos (40)"; nomes longos cortados com reticências.
- Alguns arquivos não deu para ler — aplica: linha "3 arquivos não puderam ser lidos (em uso ou sem permissão)" com "Ver quais".
- O antivírus do Windows apagou o arquivo antes — aplica: na linha do item, "O antivírus do Windows já removeu este arquivo."
- Pôr de lado: deu certo — aplica: a linha some e aparece "Posto de lado. Desfazer".
- Pôr de lado: arquivo em uso — aplica: na linha, "Feche o programa que usa este arquivo e tente de novo."
- Arquivos postos de lado (0 / vários) — aplica: vazio "Nenhum arquivo posto de lado"; com itens, lista com "Devolver" e "Apagar de vez".
- PC inteiro: sem administrador — aplica: pergunta Sim (reabrir como administrador e começar) / Não (só o que a conta lê) / Cancelar.
- PC inteiro: verificando — aplica: "Parte 3 de 18: C:\Program Files" + arquivos da parte + barra por partes.
- PC inteiro: muitos não lidos — aplica: contagem total e só os 500 primeiros na lista.
- Aviso do monitor (download novo suspeito) — aplica: notificação dentro do app com o nome do arquivo e "Ver".

## 3 · Desempenho
- Ao vivo — aplica: 4 medidores com palavra simples e gráfico pequeno.
- Carregando (primeiro segundo) — aplica: medidores com "—" no mesmo tamanho, sem pular.
- Dado indisponível (temperatura do processador, placa sem driver) — aplica: "Não disponível" + uma frase do porquê em "Detalhes".
- FPS: sem permissão — aplica: aviso âmbar com "Reabrir como administrador".
- FPS: nenhum jogo aberto — aplica: "Abra o jogo e volte aqui. Ele aparece sozinho."
- FPS: medindo — aplica: número grande, "nos piores momentos", gráfico de 10 s, "Gravar 60 segundos".
- FPS: gravando — aplica: contagem "Gravando… 42 s" no mesmo botão (sem mudar de tamanho).
- FPS: gravação pronta — aplica: "Gravação salva" + "Comparar com outra".
- FPS: o Windows perdeu medições — aplica: linha âmbar "Algumas medições se perderam; o número pode estar baixo."
- Vários jogos abertos — aplica: lista para escolher, o de maior FPS já escolhido.

## 4 · Espaço em disco
- Antes de analisar — aplica: barras por disco + "Ver o que ocupa mais".
- Analisando — aplica: barra de progresso e "Parar".
- Resultado — aplica: "Dá para apagar sem risco" e "O que mais ocupa".
- Nada para apagar sem risco — aplica: "Nada sobrando para limpar com segurança."
- Mandado para a Lixeira — aplica: "4,2 GB foram para a Lixeira. Dá para restaurar por lá."
- Arquivo mudou desde a análise — aplica: "Este arquivo mudou desde a análise e foi mantido."
- Sem permissão / em uso — aplica: na linha do item, o motivo e o que fazer.

## 5 · Mais ferramentas
- Padrão — aplica: 3 cartões desde 07/12 (Ficha do PC, Registro do app, Configurações), cada um com uma frase.
- Vazio, erro, carregando — não aplica: é uma lista fixa.
- Ficha do PC · "Temperatura agora" (07/12): "Lendo…" ao abrir; placas de vídeo e disco mais quente com o máximo desde que a ficha abriu; sem leitura em 5 s → "O Windows não informou nenhuma temperatura."; a do processador não aparece (precisa de driver de sistema) e a nota diz isso. Para de ler ao sair da ficha.

## Interação
Normal, passar o mouse, pressionado, foco do teclado, desligado: vêm do WPF Fluent (design system no código), não são redesenhados por tela.

## 6 · Otimizar para jogos (aprovado em 01/12)
- Antes de verificar — aplica: abre parada, "Verificar agora" (escolha do Dev: não verifica sozinha).
- Padrão (resultado) — aplica: cartão "O que mais segura seu jogo hoje", grupos "Dá para corrigir" (caixas marcadas), "Você faz", "Já está certo" (fechado) e "No Valorant, confira" (fechado). Botão principal "Aplicar N correções".
- Verificando — aplica: passos ✓ ⟳ ○; após 2 s, "Ainda verificando…".
- Tudo certo — aplica: faixa verde "O Windows já está pronto para jogar"; o cartão do limite continua.
- Não deu para ler um item — aplica: cinza "Não deu para ver", nunca "errado".
- Nomes longos (placa, monitor) — aplica: uma linha com reticências.
- Aplicando — aplica: "Aplicando… 2 de 3" no mesmo botão, mesma largura.
- Aplicado — aplica: faixa verde + "Desfazer tudo"; item que pede reinício diz "Vale depois de reiniciar o PC". O app nunca reinicia sozinho.
- Um item falhou — aplica: aviso na linha, "O Windows não deixou mudar. Nada foi alterado aqui."
- Precisa de administrador — aplica: mesma pergunta Sim/Não/Cancelar da Proteção.
- Mudou desde a verificação — aplica: não sobrescreve; verifica de novo e avisa na linha.
- Desfazer tudo — aplica: vale depois de fechar o app (diário em disco); o que a pessoa mudou depois fica como está ("Mantido").
- Sem internet, outra pessoa — não aplica: tudo local, um usuário. Antes/depois de FPS — fica para a etapa 3.
- (01/12, pedido do Dev) Itens agrupados por Monitor / Placa de vídeo / Windows / Energia / Sistema. Novos: Painel de Controle NVIDIA (gerenciamento de energia, sincronização vertical forçada, limite de FPS do driver, filtragem de textura, baixa latência informativa), modo de energia do Windows 11 e efeitos visuais. Itens de "ganho pequeno" vêm desmarcados, com etiqueta, e não impedem o "tudo certo". Sem placa NVIDIA, o grupo NVIDIA não aparece; driver ilegível → "Não deu para ver".
- (01/12) Automação: Integridade de Memória (desmarcada, "menos proteção"; travada pela UEFI → "Você faz") e "Programas pesados" (fecha pelo X, "sem desfazer") entram em "Dá para corrigir". Aplicado com item que pede reinício mostra "Reiniciar agora" (pergunta antes; nunca sozinho).
- (01/12) Melhorias escolhidas pelo Dev depois da comparação com apps abertos: ponto de restauração antes de aplicar (nota na faixa verde; sem Proteção do Sistema, diz o motivo), NVIDIA só no perfil do Valorant, cartão "Modo partida" (ligado por padrão; aviso cinza no topo quando fecha algo), ClamAV/PresentMon/"Comparar jogos" removidos.

## 6b · Otimizar para jogos focada nos jogos (aprovado em 02/12)
- Seus jogos — aplica: lista do que o app achou (Steam, Epic, Riot, EA, Ubisoft, Battle.net, GOG, jogos que o Game Bar já conhece), todos marcados, etiqueta da loja; 10 visíveis + "Mostrar todos (N)"; "Adicionar jogo…" (.exe). Marcação salva.
- Procurando jogos — aplica: passos; depois de 2 s "Ainda procurando…".
- Nenhum jogo — aplica: "Não achei jogos instalados" + "Adicionar jogo…"; "No PC todo" continua.
- Nome longo — aplica: uma linha com reticências; etiqueta sempre visível.
- Mesmo jogo em duas fontes — aplica: uma linha só (pelo caminho do .exe).
- Sem .exe — aplica: "Não achei o executável deste jogo" + "Escolher…", vem desmarcado.
- Desinstalado depois de marcado — aplica: cinza, "Não está mais instalado", "Tirar da lista".
- Adicionado à mão — aplica: etiqueta "adicionado por você" + "Tirar".
- Aberto agora — aplica: etiqueta; ajustes valem na próxima vez que abrir.
- Resultado — aplica: "Nos seus jogos" (placa de vídeo, NVIDIA energia, textura) contando jogos, depois "No PC todo"; "Dicas dos seus jogos" (Valorant: lista da Riot; outros: Reflex se o jogo tiver).
- Verificar/aplicar/falhou/administrador/mudou/desfazer — como §6.
- (02/12, decisão do Dev) Sem mexer nas configurações dos jogos: a lista de cada jogo só tem placa de vídeo, otimizações em janela e NVIDIA (perfil do jogo). Linha do jogo: caixa, nome, loja, "aberto agora", estado ("N ajustes para fazer" / "Tudo certo" / "Não achei o executável"), "Ver ajustes". Aberta: itens com caixa, "Aplicar neste jogo", "Desfazer neste jogo"; resultado em uma linha abaixo. Botão principal "Otimizar meus jogos (N ajustes)"; desligado quando N = 0 ("Tudo certo nos seus jogos").

## 6c · Conexão, FPS antes e depois, driver e memória (aprovado em 07/12; mockup `#conexao`)

Pesquisa: os relays da Valve em São Paulo (GetSDRConfig do CS2) respondem ping; a Riot não publica os servidores do Valorant. O driver NVIDIA mais novo vem do mesmo serviço do site da NVIDIA, consultado pelo robô diário das listas (o app não fala com a NVIDIA). O Windows nem sempre informa a velocidade de XMP do pente.

- **Conexão (topo do Otimizar jogos), revisada em 07/12 a pedido do Dev ("pings separados por jogo", "e o resto dos jogos?"):** uma **linha por jogo online instalado** (nome, ping, barra colorida, frase) e, ao lado, dois blocos: **Oscilação** (a pior) e **Perda** (a maior). Até onde cada jogo é medido: CS2, Dota 2 e Deadlock até o melhor relay da Valve em São Paulo (ICMP); Valorant e Apex por UDP até o ping beacon da AWS São Paulo; Fortnite até o endereço oficial de teste da Epic no Brasil. League of Legends, Rainbow Six Siege, Call of Duty, Overwatch 2, PUBG, Rocket League e Marvel Rivals aparecem com "—" e "sem servidor para medir" (o servidor não responde ou não há endereço público; nunca um número inventado). Sem nenhum desses jogos instalados: CS2 e Valorant. Ping verde até 40 ms, amarelo até 80; oscilação verde até 5 ms, amarelo até 15; perda verde 0%, amarelo abaixo de 2%. 30 medidas, a primeira descartada, mediana. Rodapé: cabo/Wi-Fi · roteador · horário; uma nota com a coisa mais útil. Estados: medindo ("…" nos medidos, "—" nos sem servidor); um jogo não respondeu ("—", os outros seguem); só jogos sem servidor; nome longo (reticências); perda no roteador; sem internet (sem linhas nem blocos); jogo aberto (não mede). Calibrado no PC do Dev: Valorant 49–50 ms no jogo × 49 ms na AWS; CS2 30 ms no jogo × 34 ms na Valve; Fortnite 49 ms no teste da Epic.
- **Ao fechar no X:** notificação do Windows toda vez: "O CataCarniça ficou minimizado — ele continua perto do relógio, protegendo. Para sair de vez: botão direito no ícone › Sair."
- **Atualização:** procura ao abrir, a cada 6 horas e ao voltar da bandeja (no máximo uma vez por hora).
- **FPS antes e depois (linha de cada jogo):** com o app aberto, cada partida de pelo menos 1 min é medida (média e 1% low); "Jogue uma partida para medir o FPS."; só antes: "Antes: … · jogue depois de otimizar para comparar"; nunca otimizado: "FPS N (1% low N) · N partidas"; antes e depois (3 partidas de cada lado): "FPS 198 → 214 (+8%) · 1% low 141 → 156"; menos de 3%: "ficou igual"; piorou: mostra com "mapa e cena mudam o número"; leitura falhou sem nenhuma medida: "Não consegui ler o FPS da última partida."
- **Driver de vídeo (Otimizar PC):** NVIDIA com a versão da lista: "Driver novo da NVIDIA: 621.47, de 01/12/2026 (você tem 581.80)" + "Abrir no site da NVIDIA", ou "581.80, o mais novo." em "Já está certo"; sem a lista (ou AMD), continua a regra da data (mais de 6 meses).
- **Memória (Otimizar PC):** o pente diz que aguenta mais → aviso firme; DDR4 abaixo de 3000 sem essa informação → "provavelmente… confira na BIOS"; passos terminam com "Se o PC travar ou o FACEIT reclamar, volte o XMP para o padrão (Auto)".
- **Saíram:** importar relatório CPU-Z/HWMonitor (Ficha do PC); atalhos para telas do Windows no pé do Otimizar PC; achado do Defender no diagnóstico (o Dev não usa o Defender).

## 7 · Instalador, desinstalar e atualizações (aprovado em 07/12; mockup `#instalador`, `#atualizacoes`)

Decisão do Dev: quem já tem o app atualiza por dentro dele, sem instalador; o instalador é só para a primeira vez (PC novo). Instalador próprio em C# (sem Inno/WiX/NSIS, regra de não ter código de terceiros no produto; sem MSIX, que isolaria o app).

- **Instalador:** boas-vindas (pasta fixa `C:\Program Files\CataCarniça`; "Iniciar com o Windows" e "Atalho na Área de Trabalho" marcados; aviso do pedido de administrador; Instalar) → instalando (barra; botão do mesmo tamanho, sem Cancelar no meio) → pronto ("Abrir agora" marcado). Estados: administrador negado (Tentar de novo); mesma versão já instalada (Abrir, não reinstala); versão mais nova já instalada; sem espaço; falha no meio (desfaz o que copiou).
- **Atualizar (quem já tem):** igual a hoje, pela faixa; na primeira atualização o app se registra sozinho em "Aplicativos instalados" do Windows, sem tela.
- **Cópia antiga:** se existir uma cópia do app fora de Arquivos de Programas, Configurações mostra "Cópia antiga do app … não é mais usada" com "Apagar cópia antiga" (só com o clique do Dev).
- **Verificar atualizações (pedido do Dev):** em Configurações ("Versão 0.1.33" + botão) e no menu do ícone. Estados: verificando (botão do mesmo tamanho); já na última; versão nova (Atualizar agora + faixa do topo); sem internet.
- **Desinstalar (Windows ou Configurações):** pergunta com "Manter meu histórico e os arquivos postos de lado" marcado; desmarcado com quarentena → aviso de que N arquivos serão apagados de vez; desinstalando (fecha o app antes); pronto; aberto em outra conta.

## 2b · Proteção com programas abertos e instalados (aprovado em 02/12)
- Sem Defender (o Dev não usa): o motor é só o do CataCarniça. Fontes com chave do Dev: MalwareBazaar (lista completa na 1ª vez, novidades todo dia, sozinho), ThreatFox (servidores de vírus → conexões dos programas abertos; hashes), certificados usados por vírus (CSCB) — uma chave do abuse.ch; VirusTotal automático para programas sem assinatura abertos ou na inicialização (4/min, 500/dia).
- "Verificar agora" olha tudo: arquivos (Downloads + Área de Trabalho), programas abertos, instalados e o que abre com o Windows (Run, pasta Inicializar, tarefas agendadas, serviços que não são da Microsoft).
- Resultado — aplica: faixa com contagem exata; grupos Vírus conhecidos (vermelho), Programas abertos suspeitos, Instalados e inicialização, Arquivos suspeitos (âmbar), Não deu para ver (cinza); linha "Sem nada: …"; status da lista; links Arquivos postos de lado, Ignorados, Chaves e listas. 10 por grupo + "Mostrar todos (N)". Nome numa linha com reticências; onde fica em linha curta; caminho completo em "Por quê?".
- Primeira vez — aplica: cartão "Ligue as listas de vírus" com as duas chaves (DPAPI), "Criar chave grátis", "Salvar chaves"; dá para verificar sem chave ("Sem a lista, só acho vírus pelo comportamento.").
- Verificando — aplica: passos Arquivos → Programas abertos → Instalados e inicialização → VirusTotal; fila "3 de 9 (até 4 por minuto no plano grátis)".
- Lista falhou / chave recusada / sem internet / limite do VirusTotal — aplica: linha cinza ou âmbar com a ação ("Tentar de novo", "Trocar chave"); nunca para a verificação.
- PC sem antivírus em tempo real — aplica: linha cinza, sem alarme.
- Ações — programa aberto: Fechar (sem desfazer), Ignorar; vírus conhecido aberto: "Fechar e pôr de lado" (espera o clique do Dev, decisão de 02/12). Instalado: "Desinstalar…" (desinstalador do próprio programa; confere de novo depois), "Tirar da inicialização" (com desfazer), Ignorar. Arquivo: Pôr de lado, Ignorar.
- Confirmação só em: ignorar vírus conhecido, fechar algo com nome de programa do Windows, desinstalar.
- Mudou enquanto olhava — aplica: "Este programa já fechou." / "Já não está instalado." / "O arquivo não existe mais."
- Ignorados — aplica: lista com tipo, data e "Voltar a avisar"; arquivo ignorado volta a avisar se mudar (hash); vazio "Nada ignorado."
- Sem administrador — aplica: "Não deu para ver N programas abertos (precisa de administrador)" + "Abrir como administrador".
- Outra pessoa, papéis, expiração — não aplica: um usuário, tudo local.

## 2c · Proteção 3 — lista pronta, tempo real e bandeja (aprovado em 02/12)
- Pronta — aplica: "Verificar agora"; cartão com "Proteção em tempo real" e "Começar com o Windows" (ligados); linha "Lista de vírus de hoje, 06h12 · N vírus · M servidores de vírus"; sem cartão de chaves.
- Verificando — aplica: passos Arquivos (com "N sem mudança, pulados") → Programas abertos → Instalados → Confirmar no VirusTotal; nota "prioridade baixa".
- Resultado — aplica: grupos como §2b; linha "N pareciam suspeitos, mas o VirusTotal disse que estão limpos" + "Ver quais".
- Sem internet — aplica: "Lista de vírus de 27/11 (sem internet agora)"; suspeitos sem confirmação dizem "Não deu para confirmar no VirusTotal".
- Lista nunca baixou — aplica: âmbar "Ainda não baixei a lista de vírus…" + "Tentar de novo".
- Limite do VirusTotal — aplica: "O resto fica para amanhã".
- Acesso perto de vencer — aplica: âmbar 30 dias antes.
- Tempo real desligado — aplica: âmbar "Seu PC está sem antivírus em tempo real" + "Ligar".
- Bandeja — aplica: menu Abrir · Verificar agora · Proteção em tempo real ✓ · Sair; X esconde (balão na 1ª vez); "Começar com o Windows" abre escondido; balões de vírus aberto, download suspeito e conexão com servidor de vírus; clique abre a Proteção no item. Nada é fechado sem clique.

## 2d · Programas no PC, extensões, semanal, Início, Otimizar e registro (aprovado em 03/12)

Mockup: `docs/mockup/index.html#programas` (commit c99b9ed).

- **Programas no PC** — Carregando (barra) · Abertos agora / Abrem com o Windows (contagem na aba) · linha: nome (× N), selo, frase "o que é · empresa · assinado", uso (processador · memória) ou origem · ações Fechar (não para Do Windows/Confiável), Tirar da inicialização (com desfazer; aviso de antitrapaça), Ignorar (Suspeito/Desconhecido), Por quê? (caminho, processos, assinatura, SHA-256) · "N programas do Windows" fechado com Mostrar · rodapé: VirusTotal em andamento, limite do dia, programas que não deixaram ver de onde abriram · Atualizar · Voltar para Proteção.
- **Extensões** — grupo "Extensões do navegador" no resultado; Extensão indesejada (política, troca a busca) e Parece suspeita (fora da loja + todos os sites); Tirar a instalação forçada (desfazer), Abrir extensões, Ignorar.
- **Semanal** — chave "Verificar sozinho toda semana" (Próxima: hoje/amanhã/dia da semana) · rodando: dica do ícone "Verificando… N%" · pausada por tela cheia: texto de Parada próprio e continua sozinha · fim: balão só com achados · "Última verificação: … · automática".
- **Lista** — mais de 3 dias: "A lista de vírus é de dd/MM (desatualizada)." âmbar + Tentar de novo; um balão por dia.
- **Início** — linha da proteção (ligada + lista de hoje / desatualizada → Atualizar / desligada → Ligar / sem lista) · última procura (automática) · travamentos da semana → Ver (abre o pé de Otimizar PC) · disco · cartões Verificar agora / Otimizar PC / Espaço em disco.
- **Otimizar PC** — pé com duas seções fechadas: Erros e travamentos recentes (resumo da semana; Ver roda o diagnóstico) e Atalhos do Windows.
- **Registro do app** — Tudo / Só erros (N) · Copiar registro (aviso "Copiado. É só colar onde quiser") · Abrir pasta · Atualizar · vazio: "Nada registrado ainda." / "Nenhum erro nos últimos 14 dias." · a linha mais nova fica à vista.

## 2e · Antitrapaças: sem tela, só a regra (decisão do Dev, 03/12)

Os estados e o mockup do grupo "Antitrapaças dos seus jogos" foram desenhados (commit bb6aa69) e o Dev decidiu não ter tela: "só de ele não mexer já tá ótimo". Fica só a regra, sem nada novo na interface:

- Otimizar PC não mostra nem desliga a Integridade de Memória (o "Desfazer tudo" ainda religa o que versões antigas desligaram).
- Antitrapaça assinado pela empresa dele (Vanguard, FACEIT, Gamers Club, EAC, BattlEye, Javelin, Ricochet, ACE, Denuvo, GameGuard, XIGNCODE3, mhyprot) nunca vira suspeito, nunca é posto de lado, não gera alerta do tempo real; em "Programas no PC" aparece como Confiável, sem Fechar nem Tirar da inicialização.
- Modo partida e "Programas pesados" nunca fecham antitrapaças nem os programas que abrem os jogos.
- Lista em `src/CataCarnica.Core/Scanning/Programas/Antitrapacas.cs`; pesquisa em `docs/research/antitrapacas.md`; atualizada junto com as versões.

## 4b · Espaço em disco 2 (estados aprovados em 07/12; mockup `#espaco2`)

Pesquisa em `docs/research/espaco-em-disco.md`. Decisões do Dev: sugestões com nome e caminho das pastas (Temp, %TEMP%, Prefetch…); acesso total, sem nunca mostrar "sem permissão"; sem visão detalhada (uso casual) e sem a ferramenta "Armazenamento" em Mais ferramentas.

- Todos os discos fixos, não só o C: (pedido do Dev, 07/12): um cartão por disco, cada um com a sua barra e legenda; a análise lê um disco depois do outro ("Lendo o disco D:… N arquivos"); repetidos e esquecidos valem para todos.
- Antes: barra de cada disco com usado/livre do Windows + "Ver do que o disco é feito".
- Analisando: barra se divide em categorias enquanto lê (MFT no NTFS); 2 s → "Ainda lendo…"; Parar → "Parou no meio" + Continuar.
- Resultado: barra por categorias (Jogos, Programas, Seus arquivos, Windows e sistema, Temporários e cache, Lixeira, Outros); três cartões (Limpar sem risco, Jogos e programas, Repetidos e esquecidos); lista "Limpar sem risco" com caminho, tamanho, caixa e "Por quê?"; marcados: Temp do Windows, %TEMP%, restos do Windows Update, cache de entrega, relatórios de erro/despejos, cache dos navegadores e lançadores, miniaturas e logs; desmarcados: cache de shaders, Prefetch (explica que não acelera), instaladores esquecidos (Lixeira), esvaziar a Lixeira; botão "Limpar N GB" com "N de M marcados".
- Jogos e programas: do maior para o menor, loja, último uso ("nunca aberto", "não sei quando foi usado"), "Desinstalar…" pelo desinstalador da loja; 5 + "Mostrar todos".
- Repetidos (você escolhe a cópia que fica, as outras vão para a Lixeira) e esquecidos (> 500 MB, 6 meses); "Pastas que mais ocupam" fechado.
- Navegador aberto: aviso na linha; o resto limpa. Limpando: "Limpando… 3 de 8" (mesma largura); pausa e religa o Windows Update.
- Limpou: faixa verde; em uso: apagado no próximo reinício (nunca "sem permissão"); o app nunca reinicia sozinho.
- Disco quase cheio (≥ 90%): âmbar; disco não NTFS: leitura mais lenta; nada para limpar: o cartão some.

## 8 · Ideias da comparação com outros otimizadores (aprovado em 08/12)

Pedido do Dev: "baseado nesse app (TogsBoost), quais opções seria interessante colocar?" → "pode fazer todos". Só ideias; nada copiado. Fontes em `docs/research/antitrapacas.md` (FACEIT, Vanguard, páginas de BIOS da ASUS, MSI, Gigabyte e ASRock).

- **Modo partida (cartão em Otimizar jogos):** três opções, todas ligadas por padrão: fechar programas pesados, energia no máximo durante o jogo (plano Alto desempenho; se o PC não tiver esse plano, só avisa), segurar o Windows Update durante o jogo (no máximo 1 dia; se já estava pausado, não mexe). Em partida: aviso "Valorant aberto: 2 programas fechados (…), energia no máximo, Windows Update segurado.". Jogo fechou: "A partida acabou e tudo voltou como estava." (ou "O que você mudou durante o jogo ficou como você deixou."). O app fechou no meio: o que mudou fica em `partida-pendente.json` e volta na próxima abertura, sem jogo aberto. Falha: "o Windows não deixou segurar o Windows Update" e o resto segue. "Não perturbe": o Windows não deixa outro programa ligar; o cartão tem uma linha com o link para a regra "Quando eu estiver jogando". Prioridade do jogo fica de fora (mexer no processo do jogo pode chamar a atenção do antitrapaça).
- **Mouse (Otimizar PC):** "Aceleração do mouse" ligada → Dá para corrigir, com desfazer (vale na hora). Cartão "Taxa do mouse" com "Testar o mouse": "Mexa o mouse em círculos, sem parar, por 3 segundos…" → "Seu mouse manda 1.000 atualizações por segundo." / 125–250 Hz: "Está baixo: veja no programa do mouse se dá para pôr em 1000." / parado: "Não deu para medir: mexa o mouse sem parar durante o teste."
- **Drivers (Otimizar PC):** NVIDIA como antes; chipset AMD (só com processador AMD): não instalado → Você faz + "Abrir no site da AMD"; instalado há mais de 1 ano → Você faz (ganho pequeno); senão Já está certo. Drivers opcionais do Windows Update: "2 drivers opcionais disponíveis: … Instale pelo Windows Update." + "Abrir Windows Update"; nenhum → Já está certo; sem resposta em 25 s → Não deu para ver. O app só avisa; quem instala é a pessoa.
- **Pronto para jogar online (Otimizar jogos):** só aparece se FACEIT, Gamers Club ou Vanguard estiverem instalados. Uma linha por plataforma ("FACEIT: pronto" / "FACEIT: falta Windows 11 e Secure Boot") com "Ver o que falta": cada requisito com ✓/✗/?, a frase e os passos na BIOS da marca da placa (ASUS, MSI, Gigabyte, ASRock; outras, texto genérico). Legacy/MBR: converter para GPT antes de ligar o Secure Boot. FACEIT: Windows 11 (desde 14/10/2026), TPM 2.0, Secure Boot; VBS e IOMMU aparecem, mas ainda não decidem o "pronto". Vanguard: TPM e Secure Boot (no Windows 10, nota sobre Ascendente+ a partir de 11/12/2026). Gamers Club: TPM e Secure Boot, com a nota "não publica o que exige". O app nunca liga nem desliga nada disso. Substitui a decisão de 03/12 (§2e) de não ter tela para antitrapaças.
- **Placa de rede (Otimizar PC, só cabo):** economia de energia ligada → Dá para corrigir (ganho pequeno, vem desmarcado), com desfazer; ao aplicar a placa reinicia (internet cai uns 5 s); com jogo aberto: "Feche o jogo para aplicar"; placa sem essas opções: Já está certo.
- **Limpeza de programas (Espaço › Limpar sem risco):** Cache do Discord, Spotify, Microsoft Teams e Slack, só os que tiverem algo. Aberto: linha desmarcada, "Feche o Discord para limpar". Só pastas de cache (no Spotify, as músicas baixadas ficam). Steam e Battle.net já estavam em "Cache dos lançadores".

## 9 · Utilitários e ajustes vindos da demonstração do TogsBoost 2 (aprovado em 09/12)

Pedido do Dev: "entre no meu navegador e analise o togs boost… principalmente na parte de utilitários". Escolhas do Dev: Consertar o Windows, ajustes de teclado/USB/boot, mostrar extensões, restauração e drivers. Só ideias; os comandos são os do próprio Windows.

- **Consertar o Windows (Mais ferramentas):** um cartão por problema, com o que acontece e o botão "Consertar". Internet (ipconfig /flushdns, /release, /renew), Redefinir a rede (netsh winsock reset e int ip reset; pede reiniciar), Sem som (reinicia AudioEndpointBuilder e o áudio), Tela piscando ou preta (Win+Ctrl+Shift+B), Barra de tarefas ou Iniciar travados (reinicia o Explorer), Bluetooth (reinicia bthserv), Arquivos do Windows corrompidos (DISM /RestoreHealth e depois SFC /scannow, com barra de porcentagem), Conferir o disco (chkdsk C: /scan, sem consertar). Todos menos o do disco perguntam antes, dizendo o que pode incomodar. Rodando: texto do passo + barra (indeterminada ou com %); só um por vez. Resultado: ponto verde com "Pronto: …" ou âmbar com a frase do problema (por código de saída, porque o texto muda com o idioma). Tudo vai para o Registro do app. Muda a decisão antiga de "o app não executa reparos": agora executa, só no clique.
- **Otimizar PC:** "Aviso das teclas de aderência" (Shift 5 vezes; corrige e vale na hora), "Suspensão seletiva de USB" (plano de energia atual pelo powercfg; ganho pequeno), "Inicialização rápida do Windows" (HiberbootEnabled; ganho pequeno, vale no próximo desligar) e "TRIM dos SSDs" (só aparece para corrigir se estiver desligado). Todos com desfazer.
- **Proteção (cartão das opções):** caixa "Mostrar a extensão dos arquivos" (HideFileExt), que lê o estado do Windows; desmarcar volta como era.
- **Pontos de restauração (Mais ferramentas):** lista (descrição e data), "Criar um ponto agora" (o Windows só cria um por dia: a frase diz quando foi o último), "Voltar a um ponto…" abre a Restauração do Sistema do Windows (o app nunca restaura sozinho), "Proteção do Sistema" abre a tela do Windows. Vazia: explica que a Proteção do Sistema pode estar desligada.
- **Drivers instalados (Mais ferramentas):** grupos Vídeo, Áudio, Rede, Bluetooth, Chipset e sistema, Mouse/teclado/controles, Armazenamento e USB; nome, fabricante, versão e data; sem os genéricos da Microsoft e sem repetidos. Link para o Windows Update para versões novas.
- **Ficaram de fora:** escrever na BIOS, limpeza de RAM e de registro, timer de 0,5 ms, prioridade Win32, SysMain/Paging Executive, limpeza agendada, Modo Jogo que suspende processos, gerenciador de DNS, instalador de programas e nota de 0 a 100.

## 10 · Feedback dos amigos do Dev (aprovado em 09/12)

Pedido do Dev: "feedbacks, olhe tudo e analise". Escolhas do Dev: as quatro correções, proteção que age sozinha com vírus conhecido (e, numa segunda etapa, integrada ao navegador), e falso positivo + SignPath para o alerta do Avast.

- **Botão direito › "Verificar com o CataCarniça"** em arquivos, pastas e discos (no Windows 11, em "Mostrar mais opções"). O menu anota o caminho e abre o app pela tarefa agendada, sem a pergunta do Windows; o app vai para a Proteção e verifica só o que foi escolhido. Com uma verificação rodando, entra na fila dela. Vários itens escolhidos viram uma verificação só. O item sai ao desinstalar.
- **Último uso dos jogos:** o mais recente entre o Prefetch de qualquer .exe da pasta do jogo (até 5 níveis) e, no Steam, o "LastPlayed" da conta. Sem nenhum dos dois continua "último uso desconhecido".
- **"Outros" do disco:** arquivo comprimido ou esparso conta o que ocupa de fato (antes contava o reservado). A barra nunca passa do espaço usado: "Outros" encolhe primeiro; se ainda passar, as outras categorias encolhem na mesma proporção. Quando a soma lida passa do usado em mais de 1 GB, o Registro do app anota as categorias e as 5 pastas maiores do disco.
- **EICAR:** etiqueta "Vírus conhecido (arquivo de teste)" e frase dizendo que é o teste que todo antivírus trata como vírus. O balão do download diz "Vírus no download" ou, posto de lado, "Vírus posto de lado"; a faixa do topo usa o mesmo título (antes dizia sempre "Download suspeito").
- **Pôr de lado sozinho (Proteção, cartão das opções; ligado por padrão; desativado quando a proteção em tempo real está desligada):** download novo que é vírus conhecido sai da pasta na hora (tenta de novo por até 10 s se o navegador ainda estiver gravando). Programa aberto cujo próprio arquivo é vírus conhecido é fechado e posto de lado. Balão "Vírus posto de lado: nome" e faixa no topo; o clique abre "Arquivos postos de lado", onde está o Devolver. Fica de fora: o que só parece suspeito, certificado abusado, conexão com servidor de vírus e programa com nome de programa do Windows (esses continuam esperando o clique). Se não der para pôr de lado, cai no aviso de sempre e o motivo vai para o Registro do app.
- **Segunda etapa (a conversar antes de fazer):** registrar o CataCarniça como o antivírus que o Chrome e o Edge consultam ao terminar um download (IOfficeAntiVirus), para o navegador mostrar "Falha na verificação de vírus".

