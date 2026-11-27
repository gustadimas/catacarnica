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
- Padrão — aplica: 6 cartões, cada um com uma frase.
- Vazio, erro, carregando — não aplica: é uma lista fixa.

## Interação
Normal, passar o mouse, pressionado, foco do teclado, desligado: vêm do WPF Fluent (design system no código), não são redesenhados por tela.
