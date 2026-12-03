# DESIGN.md · CataCarniça

> Se este arquivo e o código discordarem, vale o código até o Dev decidir. O conflito vai para Perguntas em aberto.

## Product
App pessoal para Windows (janela de 1180×780, mínimo 640×480). Responde três perguntas do dono do PC: "tem vírus?", "por que está pesado?" e "o que está ocupando espaço?". Ficha de hardware, problemas do Windows, comparação de jogos e ajustes são ferramentas de uso raro.
Tela mais usada: Início. Trabalho dela: em 5 segundos, saber como o PC está e começar uma das três ações com um clique.

## Audience and voice
Uma pessoa, o Dev, que joga e não é técnico em segurança. Disse sobre o app atual: "eu não estou entendendo nada".
Português do Brasil, frases curtas, palavras do dia a dia ("vírus", "placa de vídeo", "pôr de lado"). Termos técnicos (heurística, AMSI, SHA-256, ETW) só em "Detalhes". Datas 27/11, horas 14h20, tamanhos "212 GB", números exatos ("1.284 arquivos", não "mais de mil").
Uma frase por bloco. Botões dizem o que acontece ("Verificar agora"). O app nunca promete "PC limpo".

## Mood
Palavras: calmo e simples, confiável como o Windows, moderno e caprichado, com toque gamer na tela de Desempenho.
Nunca assim: antivírus que assusta (vermelho em tudo, "SEU PC ESTÁ EM PERIGO"); painel técnico (tabelas enormes, siglas, números sem explicação, como o app de hoje); gamer exagerado (RGB, neon, brilho); cheio de propaganda (banners, ofertas, "upgrade").

## Brand
Design system source: `src/CataCarnica.App/Themes/Tema.Petroleo.xaml` sobre o WPF Fluent (ThemeMode=System, claro/escuro do Windows); o desenho em HTML (docs/mockup) espelha esses valores (design-sync.json).
Destaque azul-petróleo #0E6E73, escuro #0A5458. Estados: verde #2E6B30, âmbar #8A5A00, vermelho #B3261E (o vermelho só para "vírus conhecido" e erro). Fonte do sistema (Segoe UI Variable). Ícones Segoe Fluent Icons.

## References
- Segurança do Windows — pegar: uma linha de estado por área, ícone verde/amarelo e um botão; evitar: links soltos sem explicação (assumido).
- Configurações do Windows 11 — pegar: menu lateral curto, cartões limpos, cada coisa no seu lugar; evitar: subpáginas demais (assumido).
- Xbox Game Bar — pegar: FPS e uso em números grandes com gráfico pequeno; evitar: janelas flutuantes por cima de tudo (assumido).
- App da NVIDIA / AMD Adrenalin — pegar: tela de desempenho escura e focada; evitar: abas dentro de abas, brilho e propaganda (assumido).

## Constraints
WPF Fluent no Windows 10/11, claro e escuro seguindo o sistema, alto contraste respeitado. Teclado com foco visível. No máximo um botão principal por tela. Texto longo só em "Detalhes" ou "Opções avançadas". Movimento só para progresso e mudança de estado.

## Decisions log
- 2026-11-27 — Navegação de 10 abas para 4 (Início, Proteção, Desempenho, Espaço em disco) + "Mais ferramentas" — o Dev não entende o app atual; regra do "Swiss Knife Index" (revenue-centric-design): esconder o que é pouco usado, sem apagar.
- 2026-11-27 — Um botão principal por tela, o resto com menos peso — efeito Von Restorff (revenue-centric-design) e regra "no máximo uma ação principal" (craft-critique).
- 2026-11-27 — Primeira abertura nunca mostra tela vazia: o Início leva direto a "Verificar agora" — "nunca entregue um painel vazio" e "entregue o resultado antes de ensinar" (revenue-centric-design).
- 2026-11-27 — Todo número vem com significado ("87% · normal durante jogo") — "informação sem contexto é spam" (revenue-centric-design, painéis).
- 2026-11-27 — Textos revisados com a skill humanizer — frases diretas, sem enfeite nem termos de IA.
- 2026-11-27 — Desenho em HTML antes de mexer no WPF; os tokens do HTML copiam o Tema.Petroleo.xaml — o Dev escolheu "mockup primeiro". Importação para ferramenta de design (Figma etc.) não se aplica: não há ferramenta de design no projeto.

- 2026-11-27 — "Vigiar novos downloads" vem ligado por padrão — escolha do Dev; é tudo local e só com o app aberto ("o padrão é a decisão que você toma pelo usuário", revenue-centric-design).
- 2026-11-27 — Brief e lista de estados aprovados pelo Dev; desenho de 5 áreas com folhas de estado em docs/mockup/index.html.
- 2026-11-27 — Painel do jogo escuro mesmo no tema claro — toque gamer pedido, limitado a um painel (referências Game Bar e NVIDIA/AMD).
- 2026-11-27 — Nome de arquivo em uma linha com reticências; etiqueta e pasta na linha de baixo — nomes longos quebravam a linha (craft-critique).

- 2026-11-27 — Desenho aplicado no app (craft-sync, exportação aprovada pelo Dev): telas Início, Proteção, Desempenho, Espaço em disco e Mais ferramentas; telas antigas renomeadas em palavras simples e guardadas em Mais ferramentas. Fundos das faixas com transparência para funcionar no tema escuro.
- 2026-11-27 — Textos das telas novas revisados com a humanizer: voz ativa ("O CataCarniça não apagou nada"), sem "Pronto:" de abertura e sem ênfase vazia ("de verdade").
- 2026-11-27 — Espaço em disco diz a verdade sobre a Lixeira: o espaço só volta quando ela é esvaziada.

- 2026-11-27 — "Verificar o PC inteiro…" como botão secundário na Proteção (pedido do Dev): todos os discos internos, por partes; como administrador lê também arquivos sem permissão (leitura de backup, só durante a verificação). O botão principal continua "Verificar agora".

- 2026-12-01 — Nova área "Otimizar para jogos" (rótulo curto no menu: "Otimizar jogos", para caber numa linha) entre Proteção e Desempenho — pedido original do Dev: otimizar o Windows para FPS; auditoria aprovada.
- 2026-12-01 — A verificação para jogos só começa no botão — escolha do Dev.
- 2026-12-01 — Cartão "O que mais segura seu jogo hoje" no topo, com borda fina de destaque — dá o significado antes da lista; borda de 2 px competia com o botão principal (craft-critique).
- 2026-12-01 — Nada é corrigido sem caixa marcada; tudo vai para um diário em disco e "Desfazer tudo" não pisa no que a pessoa mudou depois.
- 2026-12-01 — Otimizar para jogos ganha Painel de Controle NVIDIA, modo de energia e efeitos visuais (pedido do Dev: "tudo que melhore desempenho"); itens de ganho pequeno vêm desmarcados e etiquetados — honestidade sobre o efeito; a lista agrupada por área para não virar parede de itens.
- 2026-12-01 — "Quase tudo automatizado" (pedido do Dev): Integridade de Memória e fechar programas pesados passam para "Dá para corrigir". A Integridade vem desmarcada (etiqueta "menos proteção", religa no Desfazer); fechar programas usa o X da janela e é marcado como "sem desfazer". Depois de aplicar, botão "Reiniciar agora" (nunca automático). Ficam para a pessoa só o que software não alcança: cabo, BIOS/XMP, driver e efeitos visuais.
- 2026-12-02 — Atualização dentro do app (pedido do Dev: "assim como outros aplicativos"): ao abrir, faixa azul-petróleo "Versão X disponível" com um botão "Atualizar agora" (vira "Baixando… 42%") e "Depois"; sem internet ou sem versão nova, nada aparece. A versão instalada fica no pé do menu. Os ZIPs ficam num repositório público só de versões (gustadimas/catacarnica-releases); o código continua privado. Mesmo padrão de faixa do aviso global.
- 2026-12-02 — "Otimizar para jogos" focada nos jogos (pedido do Dev): o app acha os jogos instalados (Steam, Epic, Riot, EA, Ubisoft, Battle.net, GOG e os que o Game Bar já conhece), todos vêm marcados (escolha do Dev), "Adicionar jogo…" para o resto. Ajustes por jogo (placa de vídeo, NVIDIA) num grupo "Nos seus jogos", acima de "No PC todo"; cada item conta jogos ("9 de 14"). Modo partida vale para qualquer jogo marcado. Nome do jogo numa linha com reticências e a etiqueta da loja sempre visível (craft-critique).
- 2026-12-02 — Duas áreas (pedido do Dev): "Otimizar PC" (geral, a tela de antes) e "Otimizar jogos" (por jogo). Em "Otimizar jogos" o app NÃO mexe nas configurações nem nos arquivos dos jogos (decisão do Dev): só placa de vídeo, otimizações em janela e o perfil do jogo no driver NVIDIA (energia, VSync/limite forçados, baixa latência, textura). Cada jogo mostra "N ajustes para fazer" ou "Tudo certo", abre com "Ver ajustes", tem "Aplicar neste jogo"/"Desfazer neste jogo"; "Otimizar meus jogos (N ajustes)" é o botão principal. Modo partida mora aqui. Contagem de ajustes ignora os de ganho pequeno (craft-critique: o número batia diferente da lista).
- 2026-12-02 — Proteção sem o Defender (o Dev não usa): o antivírus é só o do CataCarniça. "Verificar agora" olha arquivos, programas abertos, instalados e o que abre com o Windows, com passos ✓ ⟳ ○ e resultado em grupos (Vírus conhecidos, Programas abertos suspeitos, Instalados e inicialização, Arquivos suspeitos) — mesmo padrão de grupos do Otimizar PC. Listas do abuse.ch (MalwareBazaar, ThreatFox, certificados) atualizam sozinhas uma vez por dia com a chave do Dev; VirusTotal automático só para o que ficou em dúvida. Cartão "Ligue as listas de vírus" com as duas chaves no lugar do aviso "Como baixar". "Ignorar" em tudo, com lista "Ignorados" e "Voltar a avisar"; confirmação só para ignorar vírus conhecido, fechar nome do Windows e desinstalar. Vírus conhecido aberto espera o clique ("Fechar e pôr de lado", decisão do Dev).
- 2026-12-02 — craft-critique na Proteção nova: "Por quê?" virou botão de texto (três botões cheios espremiam a frase); "onde fica" curto e sem fonte monoespaçada (caminho completo em "Por quê?"); contagens do resumo batem com os grupos; ações quebram para baixo da frase em larguras pequenas.
- 2026-12-02 — Depois do primeiro teste do Dev (0.1.18): código-fonte e documentos (.cs, .py, .md, .txt) não pontuam mais por citar técnicas de PowerShell — só scripts que o Windows executa; falha ao conferir a assinatura não conta mais como "arquivo não lido". A linha "Sem a lista" diz por quê (sem chave, chave recusada, erro, ainda baixando) com a ação certa, e o cartão das chaves abre logo abaixo do resumo quando chamado pelo resultado.
- 2026-12-02 — Proteção 3 (pedido do Dev: "algo realmente bom e funcional", sem chaves no app): a lista de vírus chega pronta — o GitHub monta todo dia a partir do abuse.ch com a chave guardada como segredo (dados CC0) e o app só baixa (completa na primeira vez, novidades nos outros dias). VirusTotal embutido confirma o que só "pareceu suspeito"; o que nenhum antivírus acusa sai da lista e vira a linha "N pareciam suspeitos, mas o VirusTotal disse que estão limpos". Proteção em tempo real (downloads, programas que abrem, conexões com servidores de vírus) com ícone perto do relógio, balões e "Começar com o Windows", os dois ligados por padrão (escolha do Dev). Fechar no X vai para a bandeja (balão explica na primeira vez). Verificação em prioridade baixa e pulando arquivos sem mudança; no PC inteiro, só tipos que rodam código. Sai o cartão de chaves. App vira um .exe único (sem createdump e sem as 262 DLLs); repositório de versões fica privado e o app lê com acesso só de leitura embutido (aviso 30 dias antes de vencer).
- 2026-12-03 — Pedidos do Dev depois da primeira verificação do PC inteiro: contagem ao vivo no "Verificando…" ("Encontrado até agora: …", ponto verde/vermelho); arquivos não abertos viram linha cinza "é normal" (sem âmbar); o antivírus ignora arquivos assinados pela Microsoft, pastas que só a Microsoft grava (WinSxS, servicing, config do registro, Defender…) e tipos que não rodam código (foto, vídeo, música, texto) em toda verificação e no tempo real; lista + assinatura válida de outra empresa vira "suspeito" em vez de "não lido". App abre sempre como administrador (manifesto highestAvailable) e começa com o Windows por tarefa agendada, com atalho no Menu Iniciar que abre pela tarefa — sem pergunta do Windows e sem reabrir. Ícone do app (escudo branco com visto em azul-petróleo) na janela, barra de tarefas e bandeja; ícone de escudo na aba Proteção.

## Open questions
- "Pôr de lado" é um nome claro para a quarentena? (assumido)
- A verificação rápida (Downloads + Área de Trabalho) é o que o Dev espera de "procurar vírus"? (assumido)
- O que pegar e o que evitar de cada referência foi deduzido das respostas (assumido).
