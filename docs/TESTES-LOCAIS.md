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
| L3 | (removido em 01/12: ClamAV saiu do app) | — | — | — |
| L4 | (removido em 01/12: ClamAV saiu do app) | — | — | — |
| L5 | Cancelamento | Varra uma pasta grande e cancele | Estado "Cancelada", itens restantes "Ignorado", mensagem sobre parada do scanner | A §3.5 |
| L6 | EICAR (opcional) | Somente se quiser, em pasta descartável, com a proteção vigente | Detecção local; nada é removido pelo app; o Defender ativo pode remover antes | A-T20 |
| L7 | Lixeira | Armazenamento → "Testar a Lixeira neste PC" | Mensagem de sucesso e o arquivo de teste aparece na Lixeira | E-T-R1 |
| L8 | Limpeza com fixture | Crie `%TEMP%\cc-teste\a.bin` (1 MB), analise a pasta, selecione, prévia Lixeira, confirme | Item enviado à Lixeira; restaurável; saldo medido por volume | E §4 |
| L9 | Item alterado | Repita L8, mas altere o arquivo depois da prévia | "Mudou desde a análise", arquivo preservado | E-T-R8 |
| L10 | Diagnóstico | Diagnóstico → Executar | Achados com fonte e horário; Kernel-Power 41 com a ressalva de causa | C-T7 |
| L11 | (removido em 01/12: "Comparar jogos" saiu; volta como medição antes/depois na etapa 3) | — | — | — |
| L12 | Plano de energia | Ações → escolher outro plano → Aplicar → Reverter | Releitura confirma; registro com antes/depois | Fase 7 |
| L13 | Interface | 1024×768 com escala 125% e 150%; navegue só com teclado; tema escuro e alto contraste | Sem cortes (rolagem), foco visível, rótulo junto de cada cor | F-01…F-04 |
| L14 | Encerramento | Feche o app e abra o Gerenciador de Tarefas → Inicializar | Nenhum processo `CataCarnica` restante; nenhum item de inicialização criado | Fase 8 |

### 2.1 Versão 2 (código próprio, ao vivo)

| # | Teste | Como | Esperado | Ref. |
|---|---|---|---|---|
| L15 | Sensores ao vivo | Aba "Sensores ao vivo" sem elevação, depois "Reabrir como administrador" | Uso/clock de CPU, RAM, GPU (uso, VRAM; temperatura/clock/ventoinha da GPU NVIDIA/AMD/Intel quando o driver expõe), discos; temperatura de CPU marcada como indisponível; valores próximos ao Gerenciador de Tarefas; coleta para ao sair da aba | v2/S |
| L16 | Jogo ao vivo — permissão | Aba "Jogo ao vivo (FPS)" sem elevação → Iniciar captura | Mensagem pedindo administrador ou grupo "Usuários de log de desempenho" (não trava, não fecha) | v2/J §4 |
| L17 | Jogo ao vivo — FPS | Como administrador: abra um jogo DirectX 11/12 com limite de FPS fixo (ex.: 60), Iniciar captura, escolha o processo | FPS ≈ limite, frametime ≈ 16,7 ms, gráfico andando; a própria janela do CataCarniça não aparece na lista | v2/J §8 |
| L18 | Jogo ao vivo × Xbox Game Bar | Grave 60 s no app com o contador de FPS do Game Bar aberto | FPS médio parecido com o do Game Bar; "eventos perdidos" = 0 | v2/J §8 |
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

### 2.3 Otimizar para jogos (01/12)

| # | Teste | Como | Esperado |
|---|---|---|---|
| L36 | Verificar | Otimizar jogos → Verificar agora (sem administrador) | Em poucos segundos: cartão "O que mais segura seu jogo hoje", grupos Monitor/Placa de vídeo/Windows/Energia/Sistema; nada mudou no PC |
| L37 | Dados certos | Compare com o Windows: Hz do monitor (Configurações › Tela avançada), velocidade da RAM (Gerenciador de Tarefas › Memória), RTX com o monitor ligado nela | Mesmos valores; "Cabo do monitor" certo |
| L38 | NVIDIA | Com a RTX: veja os itens "NVIDIA ·"; depois abra o Painel de Controle NVIDIA › Configurações de programa › VALORANT | Itens aparecem (ou "Não deu para ver" sem quebrar a tela); depois de aplicar, "Gerenciamento de energia = Preferir desempenho máximo" só no VALORANT; Configurações globais intactas |
| L39 | Aplicar sem admin | Marque só itens sem administrador → Aplicar → "Não" na pergunta | Aplica o que dá; itens de administrador mostram o motivo; nada trava |
| L40 | Aplicar com admin | Aplicar → "Sim" | Reabre como administrador e aplica sozinho; faixa "N correções aplicadas", "Criei um ponto de restauração" (ou o motivo de não ter criado) e "Reiniciar agora" se houver item que pede |
| L41 | Ponto de restauração | Painel de Controle › Recuperação › Abrir Restauração do Sistema | Ponto "CataCarniça: otimizar para jogos" (se a Proteção do Sistema estiver ligada) |
| L42 | Desfazer tudo | Feche e abra o app → Otimizar jogos → Desfazer tudo | Tudo volta (Hz, Modo de Jogo, NVIDIA no perfil do Valorant…); o que você mudou depois fica "como você deixou" |
| L43 | Mudou desde a verificação | Verifique, mude o Modo de Jogo nas Configurações do Windows, depois aplique esse item | "Mudou desde a verificação; nada foi alterado aqui" |
| L44 | Programas pesados | Abra Chrome com várias abas e o Discord → Verificar → Aplicar | Chrome fecha pelo X (abas voltam ao reabrir); Discord não entra na lista |
| L45 | Modo partida | Deixe "Modo partida" ligado, Chrome aberto, abra o Valorant | Em até 5 s o Chrome fecha e aparece o aviso cinza "O Valorant abriu: fechei…"; nada acontece com o jogo nem com o Vanguard |
| L46 | FPS antes/depois | No treino do Valorant, grave 60 s em Desempenho antes e depois de aplicar | Anote média e 1% low dos dois; mande os números |

### 2.4 Atualização dentro do app (02/12)

| # | Teste | Como | Esperado |
|---|---|---|---|
| L47 | Versão no menu | Abra a 0.1.14 | Pé do menu mostra "Versão 0.1.14"; em segundos aparece a faixa "Versão 0.1.15 disponível" |
| L48 | Atualizar | "Atualizar agora" | Botão mostra "Baixando… N%"; o app fecha e abre sozinho em poucos segundos com "Versão 0.1.15"; configurações e histórico continuam |
| L49 | Sem internet | Desligue a rede e abra o app | Nenhuma faixa, nenhum erro |

### 2.5 Otimizar jogos, por jogo (02/12)

| # | Teste | Como | Esperado |
|---|---|---|---|
| L50 | Achar jogos | Otimizar jogos | Em poucos segundos aparecem os jogos de Steam/Epic/Riot/EA/Ubisoft/Battle.net/GOG e os que o Game Bar conhece, todos marcados, sem repetidos; anote se faltou algum |
| L51 | Executável certo | "Ver ajustes" num jogo da Steam e num da Epic; Configurações › Sistema › Tela › Gráficos | Depois de aplicar, o jogo aparece em Gráficos com "Alto desempenho" e o .exe é o do jogo (não o lançador) |
| L52 | NVIDIA por jogo | Aplicar no Valorant e num jogo da Steam; Painel de Controle NVIDIA › Configurações de programa | Cada jogo com "Preferir desempenho máximo" e "Modo de baixa latência: Ligado"; Configurações globais intactas |
| L53 | Desfazer neste jogo | "Desfazer neste jogo" num jogo | Só aquele jogo volta; os outros e o "Otimizar PC" ficam |
| L54 | Adicionar jogo | "Adicionar jogo…" com um .exe qualquer; depois "Tirar" | Entra com a etiqueta "adicionado por você" e sai |
| L55 | Modo partida com outro jogo | Modo partida ligado, Chrome aberto, abra um jogo marcado que não seja o Valorant | O Chrome fecha e o aviso diz o nome do jogo |
| L56 | Chaves | Proteção › "Ligue as listas de vírus": cole a chave do abuse.ch e a do VirusTotal, "Salvar chaves" | O cartão some; a linha "Lista de vírus atualizada hoje…" aparece depois de alguns minutos (primeira vez baixa a lista completa) |
| L57 | Verificar tudo | "Verificar agora" | Passos Arquivos → Programas abertos → Instalados → VirusTotal; resultado em grupos; nada fechado nem desinstalado sozinho |
| L58 | Programas abertos | Abra um programa sem assinatura da pasta Downloads (ex.: um trainer) e verifique | Aparece em "Programas abertos suspeitos" com "Fechar" e "Ignorar"; se o VirusTotal disser que está limpo e só tiver sinais fracos, some |
| L59 | Ignorar | "Ignorar" num item; "Desfazer"; de novo "Ignorar"; abra "Ignorados" e "Voltar a avisar" | Some da lista e volta com Desfazer; na próxima verificação não aparece; depois de "Voltar a avisar", aparece de novo |
| L60 | Tirar da inicialização | Num item de "Instalados e inicialização", "Tirar da inicialização"; depois "Desfazer" | Some do Gerenciador de Tarefas › Inicializar e volta com Desfazer (HKLM e serviços pedem administrador) |
| L61 | Desinstalar | Num programa indesejado, "Desinstalar…" | Pergunta antes, abre o desinstalador do próprio programa; ao terminar, a linha some ou diz "Ainda está instalado" |
| L62 | Sem administrador | Verifique sem administrador | Linha "Não deu para ver N programas abertos (precisa de administrador)" com "Abrir como administrador" |
| L63 | Um .exe só | Atualize pelo app a partir da 0.1.19 | O app reabre sozinho uma vez e a pasta fica só com CataCarnica.exe (as DLLs antigas e o createdump somem) |
| L64 | Lista pronta | Proteção, sem colar chave nenhuma | Linha "Lista de vírus de hoje…" com números; sem cartão de chaves |
| L65 | Bandeja | Feche no X | Ícone perto do relógio, balão "continua aqui" só na primeira vez; clique abre; Sair fecha de vez |
| L66 | Começar com o Windows | Reinicie o PC | O CataCarniça abre escondido perto do relógio |
| L67 | Tempo real | Com o app escondido, baixe um arquivo de teste EICAR (eicar.org) em Downloads | Balão "Vírus no download…"; clique abre a Proteção no item |
| L68 | Segunda verificação | "Verificar agora" duas vezes | Na segunda, "N sem mudança, pulados" e bem mais rápido |
| L69 | Prioridade baixa | Jogue enquanto verifica o PC inteiro | Sem queda perceptível de FPS |
| L70 | Sempre administrador | Atualize pelo app; reinicie o PC; abra pelo atalho "CataCarniça" do Menu Iniciar | Uma pergunta do Windows só na atualização; depois abre sem perguntar e "Verificar o PC inteiro" não pede para reabrir |
| L71 | Contagem ao vivo | "Verificar agora" | Linha "Nada encontrado até agora" (verde) que muda se achar algo |
| L72 | Microsoft ignorada | "Verificar o PC inteiro" | cmstp.exe e arquivos do registro não aparecem; linha cinza "… não deu para abrir … É normal" |
| L73 | Ícones | Abra e minimize | Ícone do escudo na janela, na barra de tarefas, na bandeja e na aba Proteção |
| L74 | Programas no PC | Proteção → Programas no PC → Ver | Abas com contagem; Chrome/Discord "Confiável" com o que é; programas do Windows numa linha fechada; vários processos como "× N"; sem "Fechar" nos confiáveis |
| L75 | Antitrapaça | Programas no PC → Abrem com o Windows → Tirar da inicialização no Vanguard/EAC | Pergunta avisa que o jogo não abre; ao confirmar, Desfazer devolve |
| L76 | Extensões | "Verificar agora" com uma extensão instalada fora da loja (modo desenvolvedor não conta) | Grupo "Extensões do navegador"; Abrir extensões abre a página do navegador certo |
| L77 | Semanal | Ligue a chave, apague a data da última verificação (ou espere 7 dias) e deixe o PC parado 10 min | Começa sozinha; dica do ícone com %; se abrir um jogo em tela cheia, pausa e continua depois; balão só se achar algo; "automática" na última verificação |
| L78 | Lista velha | Sem internet por mais de 3 dias (ou workflow parado) | Linha âmbar "A lista de vírus é de dd/MM (desatualizada)" + Tentar de novo; um balão por dia |
| L79 | Início | Abra o app | Linha "Proteção em tempo real ligada · lista de vírus de hoje"; travamentos da semana com Ver; cartões Verificar agora / Otimizar PC / Espaço em disco |
| L80 | Otimizar PC (pé) | Otimizar PC → Erros e travamentos recentes → Ver; Atalhos do Windows → Ver | Diagnóstico roda e lista; atalhos e plano de energia aparecem; as duas saíram de Mais ferramentas |
| L82 | Instalação protegida | Abra o CataCarnica.exe da sua pasta (E:\…) | Abre a cópia de C:\Program Files\CataCarniça (o registro do app diz "Instalado em Arquivos de Programas"); a tarefa e o atalho do Menu Iniciar apontam para lá; a sua cópia continua onde estava |
| L83 | Atualização assinada | Atualize pelo app para uma versão com .sig | Atualiza normalmente; uma versão sem .sig ou com .sig errado é recusada com "Nada foi trocado" |
| L84 | Antitrapaças | Com FACEIT/Gamers Club/Vanguard instalados: Otimizar PC → Verificar agora; Proteção → Verificar agora; Programas no PC; abra um jogo com o Modo partida ligado | Nenhum item de Integridade de Memória; nenhum antitrapaça como suspeito; em Programas no PC eles aparecem "Confiável" sem Fechar/Tirar; o Modo partida não fecha Steam, Riot Client, FACEIT nem Gamers Club |
| L85 | Espaço em disco 2 | Espaço em disco → Ver do que o disco é feito (com C: e outro disco ligados); marque/desmarque itens; Por quê?; Limpar; Jogos e programas → Desinstalar…; Repetidos → escolha a cópia que fica | Um cartão por disco com barra por categoria; leitura em segundos no NTFS; nenhuma mensagem de "sem permissão"; o que estava em uso aparece como "sai no próximo reinício"; Windows Update volta a rodar depois; cópias e instaladores vão para a Lixeira; o app não reinicia o PC |
| L86 | Mais ferramentas | Mais ferramentas → Ficha do PC; Configurações | Só três ferramentas (Ficha do PC, Registro do app, Configurações); "Temperatura agora" mostra a placa de vídeo e o disco mais quente e muda a cada segundo; Configurações só com privacidade, dias de histórico e histórico |
| L87 | Conexão para jogos | Otimizar jogos → espere o cartão (uns 15 s); compare com o ping dentro do Valorant e do CS2; depois desligue a internet e "Medir de novo"; abra um jogo e "Medir de novo" | Uma linha por jogo instalado: CS2 (~30–34 ms), Valorant (~49–50 ms), Fortnite (~49 ms) e os sem servidor com "—"; blocos Oscilação e Perda ao lado; sem internet: "Sem internet agora"; com jogo aberto: "meço quando ele fechar" |
| L91 | Aviso ao fechar | Feche a janela no X duas vezes (abrindo pela bandeja no meio) | Notificação do Windows "O CataCarniça ficou minimizado" nas duas vezes |
| L92 | Atualização sozinha | Deixe o app aberto na bandeja quando sair uma versão nova; abra a janela pela bandeja | Faixa "Versão … disponível" sem precisar sair e abrir o app |
| L88 | FPS antes e depois | Jogue uma partida de Valorant ou CS2 de mais de 1 min com o app aberto (na bandeja); volte em Otimizar jogos | A linha do jogo mostra o FPS da partida; o registro do app tem "FPS: <jogo> …"; o jogo e o FACEIT/Vanguard não reclamam |
| L89 | Driver NVIDIA | Otimizar PC → Verificar agora (depois do robô diário de 08/12) | "Driver de vídeo" compara a versão (ex.: 621.47) e o botão abre a página da NVIDIA; em dia aparece em "Já está certo" |
| L90 | Memória | Otimizar PC → Verificar agora (com o XMP ligado) | "Velocidade da memória: 3200 MT/s." em "Já está certo" |
| L93 | Instalador | Num PC sem o app (ou depois de desinstalar), abra `CataCarnica-Setup-0.1.N.exe` → Instalar | Tela de boas-vindas com a pasta `C:\Program Files\CataCarniça`; barra de progresso; "CataCarniça instalado" → Concluir abre o app; aparece em Configurações do Windows › Aplicativos instalados; atalho no Menu Iniciar e na Área de Trabalho |
| L94 | Instalador com o app já instalado | Abra o Setup da mesma versão; depois um mais velho | "Você já tem o CataCarniça …" com Abrir; "Você já tem uma versão mais nova" |
| L95 | Desinstalar | Configurações do Windows › Aplicativos › CataCarniça › Desinstalar (ou Configurações do app › Desinstalar…) | Pergunta com "Manter meu histórico…" marcado; desmarcando com quarentena, aviso de quantos serão apagados; o app fecha; somem atalhos, tarefa e a pasta de Arquivos de Programas |
| L96 | Verificar atualizações | Mais ferramentas › Configurações › Verificar atualizações; e pelo menu do ícone | "Verificando…" sem mudar de tamanho; "Você está na versão mais nova" ou "Versão … disponível" com Atualizar agora; sem internet: aviso |
| L97 | Cópia antiga | Configurações do app (com o `CataCarnica.exe` antigo em E:\Misc Projects\catacarnica) | Linha "Cópia antiga do app"; "Apagar cópia antiga" pergunta antes e apaga só esse arquivo |
| L98 | Preto e dourado | Abrir o app no tema claro do Windows, depois trocar para o escuro (Configurações › Personalização › Cores) com o app aberto | Botões dourados com texto preto, links e ícones dourados legíveis nos dois temas; ao trocar o tema, as cores mudam sozinhas sem reabrir; interruptores e caixas de seleção dourados; atenção em laranja |
| L99 | Modo partida completo | Abrir o Valorant com o app aberto e o Modo partida ligado; depois fechar o jogo | Aviso "VALORANT aberto: … energia no máximo, Windows Update segurado."; em Configurações › Windows Update aparece pausado; ao fechar: "A partida acabou e tudo voltou como estava." e o plano de energia volta ao de antes |
| L100 | Partida interrompida | Com o Valorant aberto e o Modo partida agindo, sair do app (ícone › Sair), fechar o jogo e abrir o app | Ao entrar em Otimizar jogos, energia e Windows Update voltam; registro do app diz "O app tinha fechado durante uma partida…" |
| L101 | Mouse | Otimizar PC com "Aumentar a precisão do ponteiro" ligado; aplicar; "Testar o mouse" | Item some para "Já está certo" e a aceleração desliga na hora (sem reiniciar); "Desfazer tudo" religa; o teste mostra 1000 (ou a taxa do seu mouse) |
| L102 | Drivers | Otimizar PC no Ryzen | Linha do chipset AMD (instalado/versão ou "Instale"); linha dos drivers opcionais do Windows Update (ou "Nenhum esperando"); "Abrir Windows Update" abre a página de atualizações opcionais |
| L103 | Pronto para jogar online | Otimizar jogos com FACEIT e Vanguard instalados | Linhas "FACEIT: …" e "Vanguard (Valorant): …" batendo com msinfo32 (Estado da Inicialização Segura, Modo BIOS) e tpm.msc; "Ver o que falta" mostra os passos da marca da sua placa |
| L104 | Placa de rede e limpeza de programas | Otimizar PC no cabo: marcar "Economia de energia da placa de rede" e aplicar (sem jogo); Espaço em disco com o Discord aberto | A internet cai uns segundos e volta; item vira "Desligada"; com jogo aberto aparece "Feche o jogo para aplicar"; no Espaço, "Cache do Discord" desmarcado com "Feche o Discord para limpar" |
| L105 | Consertar o Windows | Mais ferramentas › Consertar o Windows: rodar "Internet com problema", "Sem som" e "Conferir o disco" | Pergunta antes (menos o disco); mostra o passo rodando; termina com "Pronto: …"; o Registro do app tem cada comando com o código de saída |
| L106 | DISM e SFC | Rodar "Arquivos do Windows corrompidos" | Barra com porcentagem durante o DISM e o SFC; termina em 15–40 min com "Pronto: DISM e SFC terminaram." (ou a frase do problema) |
| L107 | Teclas, USB, início rápido, TRIM | Otimizar PC: aplicar os quatro itens novos; depois "Desfazer tudo" | Shift 5 vezes não abre mais o aviso (na hora); powercfg mostra a suspensão de USB em 0; "Desfazer tudo" volta os quatro |
| L108 | Extensão dos arquivos | Proteção: marcar "Mostrar a extensão dos arquivos" | O Explorer passa a mostrar ".exe", ".pdf" etc. sem reabrir; desmarcar volta |
| L109 | Pontos e drivers | Mais ferramentas › Pontos de restauração: "Criar um ponto agora" duas vezes; Drivers instalados | O primeiro cria (ou diz quando foi o último do dia); o segundo explica o limite de um por dia; "Voltar a um ponto…" abre a Restauração do Sistema; a lista de drivers bate com o Gerenciador de Dispositivos |
| L110 | Botão direito | Clique direito num arquivo, numa pasta e num disco › "Verificar com o CataCarniça" (Windows 11: "Mostrar mais opções"); com o app fechado e com ele aberto | Sem a pergunta do Windows; o app abre na Proteção e verifica só o escolhido; vários arquivos escolhidos viram uma verificação; uma janela preta pisca rápido |
| L111 | Último uso dos jogos | Espaço em disco › Jogos e programas, com jogos do Steam e o Valorant | Data do último uso nos jogos que você abriu (antes: "desconhecido") |
| L112 | "Outros" do disco | Espaço em disco › Analisar num disco com jogos | A soma das categorias não passa do usado; se o Registro do app tiver "passou do usado", mandar essa linha |
| L113 | Pôr de lado sozinho | Proteção ligada: baixar o EICAR (eicar.org) pelo navegador | Balão "Vírus posto de lado: …", o arquivo some de Downloads, aparece em Arquivos postos de lado como "Vírus conhecido (arquivo de teste)" e Devolver traz de volta |
| L114 | Pôr de lado sozinho desligado | Desmarcar a opção e baixar o EICAR de novo | Só o aviso "Vírus no download: …" (faixa com o mesmo título); nada sai do lugar até o clique |
| L81 | Registro do app | Mais ferramentas → Registro do app → Só erros → Copiar registro | Linhas de tudo o que foi feito, sem o seu nome de usuário; texto copiado com cabeçalho de versão; Abrir pasta abre %LocalAppData%\CataCarnica\logs |

## 3. O que mandar de volta

Só campos sanitizados: versão/build do Windows, resultado de cada linha (ok/falhou + mensagem). Não envie listagens de disco, relatórios completos de CPU-Z/HWMonitor, chaves ou caminhos pessoais.
