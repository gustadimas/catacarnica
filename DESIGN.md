# DESIGN.md · CataCarniça

> If this file and the code disagree, the code wins until the person decides. Note the conflict under Open questions.

## Product
App pessoal para Windows (desktop, janela de ~1180×780, mínimo 640×480) que responde três perguntas do dono do PC: "tem vírus?", "por que está pesado?" e "o que está ocupando espaço?". O resto (ficha de hardware, diagnóstico do Windows, comparação A/B de jogos, ajustes) é ferramenta avançada.
Tela mais usada: Início. Trabalho dela: em 5 segundos, saber o estado do PC e começar uma das três ações com um clique.

## Audience and voice
Uma pessoa, o dono do PC, que joga e não é técnico em segurança ("eu não estou entendendo nada"). Português do Brasil, frases curtas, palavras do dia a dia: "vírus", "placa de vídeo", "pôr de lado" em vez de jargão (heurística, AMSI, ETW, SHA-256), que só aparece em "Detalhes". Datas 27/11, horas 14h20, tamanhos "212 GB".
Cada bloco tem uma frase. Botões dizem o que acontece ("Verificar agora", "Pôr de lado"). Nunca prometer "PC limpo".

## Mood
Words: calmo, direto, confiável. Never like: painel de antivírus comercial gritando em vermelho; dashboard técnico cheio de tabelas; "gamer RGB".

## Brand
Destaque azul-petróleo #0E6E73 (Themes/Tema.Petroleo.xaml), escuro #0A5458. Estados: verde #2E6B30, âmbar #8A5A00, vermelho #B3261E. WPF Fluent (ThemeMode=System: claro/escuro do Windows). Fonte do sistema (Segoe UI Variable). Ícones Segoe Fluent Icons.

## References
- Configurações do Windows 11 — take: navegação lateral curta, cartões com uma ação; avoid: excesso de subpáginas.
- Segurança do Windows — take: uma frase de estado por área com ícone de status; avoid: links soltos sem explicação.

## Constraints
WPF Fluent no Windows 10/11, claro e escuro seguindo o sistema, alto contraste respeitado. Navegação por teclado com foco visível. No máximo um botão principal por tela. Texto explicativo longo só em "Detalhes"/"Opções avançadas".

## Decisions log
- 2026-11-27 — Navegação reduzida de 10 abas para 4 (Início, Proteção, Desempenho, Espaço) + "Mais ferramentas" — o Dev disse que não entende nada no app atual; as três perguntas cobrem o uso real.
- 2026-11-27 — Jargão vai para "Detalhes" — o resultado principal é uma frase simples; os motores, hashes e códigos continuam acessíveis para quem quiser.
- 2026-11-27 — Mockup em HTML antes de mexer no WPF — o Dev escolheu "mockup primeiro".

## Open questions
- Nome de "Pôr de lado" (quarentena) é claro? (assumido)
- A verificação rápida padrão (Downloads + Área de Trabalho) cobre o que o Dev espera de "procurar vírus"? (assumido)
