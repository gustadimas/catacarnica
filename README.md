<img src="src/CataCarnica.App/Assets/Logo.png" alt="Ícone do CataCarniça: um urubu dourado com um osso no bico" width="96" height="96">

# CataCarniça

App para Windows, em português, que junta antivírus, otimização para jogos e limpeza de disco. Este repositório é o código, aberto sob a [licença MIT](LICENSE). Para baixar o app, use o [repositório de versões](https://github.com/gustadimas/catacarnica-releases), que tem os instaladores.

## O que tem no app

O menu lateral tem cinco telas e mais um grupo de ferramentas:

- Início: uma linha por área (proteção, última verificação, travamentos do Windows na semana, disco quase cheio) e atalhos para o que mais se usa.
- Proteção: antivírus próprio. Compara arquivos com a lista diária de vírus conhecidos (MalwareBazaar, ThreatFox e certificados usados por vírus), confere a assinatura digital e analisa executáveis, scripts, atalhos e macros. O que só parecer suspeito vai ao VirusTotal, que recebe apenas o SHA-256. Também verifica programas abertos, instalados e o que abre com o Windows, extensões do navegador e programas indesejados. Com o app aberto, a proteção em tempo real olha downloads novos, programas que abrem e conexões com servidores de vírus; o que for vírus conhecido sai do lugar na hora (fechado antes, se estiver aberto) e pode ser devolvido. Pelo botão direito do Explorer dá para verificar um arquivo, uma pasta ou um disco. Uma vez por semana ele verifica o PC sozinho, com o computador parado e sem jogo em tela cheia.
- Otimizar PC: confere monitor, plano de energia, modo de jogo, agendamento de GPU, cabo do monitor, memória (XMP), drivers (NVIDIA, chipset AMD e opcionais do Windows Update), aceleração do mouse, economia de energia da placa de rede e programas pesados. O que dá para corrigir é aplicado com ponto de restauração antes e desfazer depois. Tem ainda o teste da taxa do mouse e a lista de erros e travamentos recentes.
- Otimizar jogos: acha os jogos instalados (Steam, Epic, Riot, EA, Ubisoft, Battle.net, GOG e outros) e ajusta, jogo por jogo, a placa de vídeo e o perfil no driver NVIDIA. Mede o ping até o servidor de cada jogo e o FPS antes e depois das mudanças. O Modo partida fecha programas pesados, deixa a energia no máximo e segura o Windows Update enquanto o jogo está aberto. O bloco "Pronto para jogar online" mostra o que FACEIT, Gamers Club e Vanguard pedem do PC.
- Espaço em disco: lê todos os discos pela MFT e mostra do que cada um é feito. Limpa temporários, restos do Windows Update e cache de navegadores, lançadores e programas como Discord e Spotify. Lista jogos e programas por tamanho, arquivos repetidos e arquivos esquecidos.
- Mais ferramentas: Ficha do PC (peças e temperaturas), Registro do app (tudo o que ele fez nos últimos 14 dias) e Configurações.

## O que o app nunca faz

- Apagar ou mover arquivo sem o clique de quem usa.
- Mexer em antitrapaças (FACEIT, Gamers Club, Vanguard, Easy Anti-Cheat, BattlEye e outros) ou desligar recursos de segurança que eles exigem. O "Pronto para jogar online" só lê e explica.
- Mexer nos arquivos ou nas configurações dos jogos, ou no processo do jogo.
- Mandar telemetria. Não há conta nem servidor do app.
- Usar código copiado de outro programa. O código é próprio. De projetos abertos foram estudadas só ideias, e nenhum programa fechado foi descompilado. Detalhes em [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Instalação, atualização e dados

O mesmo `.exe` faz tudo. Aberto fora de `C:\Program Files\CataCarniça`, ele mostra o instalador. Instalado, aparece em "Aplicativos instalados", sempre roda como administrador, começa com o Windows por uma tarefa agendada e fica no ícone perto do relógio. Com `--desinstalar`, ele se desinstala e, por padrão, guarda o histórico e os arquivos postos de lado.

O app procura versão nova ao abrir, a cada 6 horas e pelo botão "Verificar atualizações". Ele só aceita um ZIP assinado com a chave do projeto e com o SHA-256 certo.

Tudo o que o app guarda fica em `%LocalAppData%\CataCarnica`: configurações, histórico, quarentena, listas de vírus, diário da otimização e registro.

Para ver o app com dados de exemplo: `CataCarnica.exe --demo`.

## Compilar e testar

Precisa do SDK do .NET 10 (o `global.json` aceita a versão mais nova da linha 10.0).

```powershell
dotnet restore --locked-mode
dotnet build -c Release
dotnet test -c Release
```

O Core e os testes rodam em qualquer sistema. Para compilar a interface fora do Windows, passe `-p:EnableWindowsTargeting=true`. Se o restore travado falhar com NU1004 depois de uma atualização do SDK, rode `dotnet restore --force-evaluate` e envie os `packages.lock.json` novos.

No Windows, `scripts/Test-Local.ps1` faz a verificação completa sem pedir administrador. O roteiro do que testar à mão está em [docs/TESTES-LOCAIS.md](docs/TESTES-LOCAIS.md).

## Como sai uma versão

Cada push na `main` roda o CI (`.github/workflows/ci.yml`) num Windows: compila, testa, procura pacotes vulneráveis e publica um `.exe` único (`-p:PublishSingleFile=true -p:CcExeUnico=true`). A versão é `0.1.<número da execução>`. Os segredos ficam só no GitHub: `VT_API_KEY` entra no `.exe` pelo `scripts/Gerar-Embutidos.ps1` e `UPDATE_SIGNING_KEY` assina o ZIP. O artefato traz o ZIP, o `.sha256`, a assinatura `.sig` e o `CataCarnica-Setup-0.1.N.exe`.

Para publicar, baixe o artefato, confira os SHA-256 e crie a versão no repositório de versões:

```powershell
gh release create v0.1.N -R gustadimas/catacarnica-releases CataCarnica-0.1.N-win-x64.zip CataCarnica-0.1.N-win-x64.zip.sha256 CataCarnica-0.1.N-win-x64.zip.sig CataCarnica-Setup-0.1.N.exe CataCarnica-Setup-0.1.N.exe.sha256 --latest
```

O repositório de versões também roda um robô diário que monta a lista de vírus a partir do abuse.ch e anota o driver NVIDIA mais novo e os servidores da Valve em São Paulo.

## Estrutura

```
src/CataCarnica.Core      regras, modelos e análise testável (net10.0, roda em qualquer sistema)
src/CataCarnica.Windows   o que só existe no Windows: registro, WMI, DXGI, ETW, MFT, Shell, rede
src/CataCarnica.App       interface WPF (Fluent), telas, temas claro e escuro, instalador
tests/CataCarnica.Tests   testes xUnit v3 do Core
docs/                     estados das telas, mockup, pesquisa, status e testes locais
```

## Documentos

- [DESIGN.md](DESIGN.md): público, tom, cores e o registro de cada decisão de design.
- [docs/design/estados.md](docs/design/estados.md): o que cada tela mostra em cada situação.
- [docs/mockup/index.html](docs/mockup/index.html): o desenho das telas.
- [docs/STATUS.md](docs/STATUS.md): o que foi feito em cada etapa e como foi testado.
- [docs/POLITICA-DE-DADOS.md](docs/POLITICA-DE-DADOS.md): o que fica no PC e o que pode sair.
- [docs/TESTES-LOCAIS.md](docs/TESTES-LOCAIS.md): roteiro de testes no Windows.
- [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md): dependências e licenças.

## Licença

MIT. Veja [LICENSE](LICENSE). As dependências e as licenças delas estão em [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
