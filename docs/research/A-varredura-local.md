# Frente A — Varredura local (Fase 0)

Projeto CataCarniça · pesquisa de 26/11/2026 · Windows 11 x64, C# .NET 10 + WPF, conta de usuário comum, sem serviço residente.

Legenda de evidência: **[DOC]** confirmado na documentação ou no código-fonte da versão citada · **[RELATO]** relato público (issue, fórum, lista) com versão e contexto · **[PENDENTE]** teste a executar no Windows antes de fechar o contrato.

---

## 1. Resumo das decisões recomendadas

1. **Motor principal: `clamscan.exe` da release estável 1.5.5**, com a 1.4.7 LTS aceita como alternativa. A 1.5.5 saiu em 17/11/2026, e o EOL da 1.4 LTS é 15/08/2027 [DOC]. O app **não empacota** o ClamAV na v1. Ele detecta uma instalação oficial (MSI em `C:\Program Files\ClamAV`) ou uma pasta portátil (ZIP) indicada pelo usuário. Assim evitamos redistribuir binários GPLv2 e a obrigação de oferecer o código-fonte.
2. **Base de assinaturas privada e gravável pelo usuário.** Fica em `%LOCALAPPDATA%\CataCarnica\clamav\db`, com um `freshclam.conf` próprio. O `clamscan` sempre recebe `--database=<essa pasta>`. Motivo: a pasta padrão de bases fica ao lado de `libclamav.dll`, ou seja, em `Program Files` quando a instalação é por MSI, e uma conta comum não grava lá [DOC]. Isso quebraria o `freshclam` sem elevação.
3. **Uma única invocação de `clamscan` por tarefa, com `--file-list`.** O C# enumera os arquivos (filtros, pontos de nova análise, arquivos da nuvem ainda não baixados) e grava a lista em UTF-8 **sem BOM**, com caminhos absolutos. Carregar a base custa de 10 a 30 s por invocação [RELATO], então não vale fatiar em lotes pequenos. Progresso = linhas de resultado ÷ total da lista.
4. **`clamd` + `clamdscan` fica fora da v1**, porque exige um processo residente e um socket TCP local no Windows. Vale reavaliar na v2 como um "daemon efêmero", só durante a varredura.
5. **Parse por linha, não pelo código de saída.** O código 1 tem precedência sobre o 2 [DOC, código-fonte 1.5.5], então um lote com detecção **e** erro devolve 1. Cada linha `OK`/`FOUND`/`ERROR`/aviso é classificada por regex (§3.4).
6. **Limites explícitos e "não verificado" como estado próprio.** Usar `--alert-exceeds-max=yes` e `--alert-encrypted=yes` e reclassificar `Heuristics.Limits.Exceeded*` e `Heuristics.Encrypted*` como **"não verificado por completo"**, não como "infectado". Sem essas flags, um arquivo acima de `--max-filesize` (padrão 100 MB) é **pulado em silêncio como limpo** [DOC].
7. **Somente detecção.** Nunca usar `--remove`, `--move` nem `--copy`. Quarentena e outras ações reversíveis são assunto de outra frente.
8. **`freshclam` só sob demanda.** No máximo uma tentativa por hora, com controle de intervalo guardado pelo app. Os avisos 429/403 e "cool-down until" viram estados próprios na interface. Não usar `curl`/`wget` contra o CDN, porque isso é explicitamente proibido [DOC].
9. **Defender é opcional e é lido por WMI** (`root\Microsoft\Windows\Defender` → `MSFT_MpComputerStatus`, via `System.Management`), sem chamar PowerShell. O app mostra cinco estados: indisponível / inativo / passivo / ativo / acesso insuficiente (§4).
10. **`MpCmdRun` entra só como segunda opinião pontual**, sobre arquivos já sinalizados ou escolhidos à mão: `-Scan -ScanType 3 -File <alvo> -DisableRemediation`. A documentação pede prompt elevado [DOC]. Se falhar sem elevação, o estado é "acesso insuficiente" e o app oferece abrir a Segurança do Windows. **Nunca usar `-Cancel`**, que cancela varreduras rápidas e completas globais [DOC].
11. **Microsoft Safety Scanner e ESET Online Scanner são só links com aviso.** Os dois removem ameaças e o ESET oferece varredura periódica. Nenhum dos dois é integrado.
12. **Validação automatizada sem EICAR.** Usar uma assinatura de hash local (`sigtool --md5 arquivo > teste.hdb`, depois `clamscan -d teste.hdb`) [DOC]. O EICAR fica restrito a validação manual. A string EICAR **nunca** entra no binário nem no repositório.
13. **Lista de antivírus instalados** vem de `root\SecurityCenter2` → `AntiVirusProduct`, só para exibição. O `productState` não é documentado [RELATO], e há relatos de produtos já desinstalados que continuam listados.

---

## 2. Matriz de candidatos

| capacidade | candidato | Windows e arquitetura | permissão | dados enviados | licença ou termos | custo e quotas | falhas conhecidas | teste a executar | decisão |
|---|---|---|---|---|---|---|---|---|---|
| Varredura principal | `clamscan.exe` 1.5.5 (`clamav-1.5.5.win.x64.msi`/`.zip`, 17/11/2026) | Win 7+; pacotes x64, win32, arm64 [DOC] | Usuário comum para ler arquivos próprios; `--memory` exige admin [DOC] | Nenhum (sem nuvem) [DOC FAQ win32] | GPLv2 | Grátis; ~3 GiB de RAM recomendados; carga da base de 10 a 30 s por invocação [DOC]/[RELATO] | argv ANSI; `--file-list` limitado a 1024 bytes por linha; saída OEM vs UTF-8 (§5) | T1–T8 (§5) | **Adotar** |
| Varredura (LTS) | `clamscan.exe` 1.4.7 LTS | idem | idem | Nenhum | GPLv2 | EOL em 15/08/2027; bases até 15/08/2028 [DOC] | Sem as melhorias de nome UTF-8 da 1.5.0 [DOC blog] | T2 com a 1.4.7 | **Aceitar com aviso** |
| Varredura com daemon | `clamd` + `clamdscan` | idem; no Windows só socket TCP | Usuário comum (em primeiro plano) [PENDENTE] | Nenhum; porta local aberta | GPLv2 | Base carregada uma vez; `-f` 9 s vs 3 min 05 s do `clamscan` [RELATO 1.0.7 Linux] | Processo residente; qualquer processo local pode falar com a porta | — | **Descartar na v1**; reavaliar como "efêmero" na v2 |
| Atualizar bases | `freshclam.exe` + `freshclam.conf` próprio | idem | Escrita na pasta de bases | IP, User-Agent com versão e SO para o CDN | Termos do CDN: só `freshclam` ou `cvdupdate` [DOC] | 429 → espera de 4 h a 24 h [RELATO]; motor obsoleto → no máximo 6 consultas por dia [DOC] | 403 "Blocked by CDN" para versões EOL [RELATO] | T9, T10 | **Adotar**, sob demanda |
| Idade e versão da base | `sigtool --info` em `daily.cvd`/`daily.cld`; `clamscan --version` | idem | Leitura | Nenhum | GPLv2 | — | `--version` mostra só `ClamAV x.y.z` se não achar a base [DOC] | T11 | **Adotar `sigtool --info`** |
| Status do Defender | WMI `MSFT_MpComputerStatus` | Win 8.1+ [DOC] | Leitura [PENDENTE para conta comum] | Nenhum | API do Windows | — | `AMRunningMode` fora da página WMI arquivada; valores só no doc do cmdlet | T12–T14 | **Adotar** |
| AVs instalados | WMI `root\SecurityCenter2\AntiVirusProduct`; alternativa `IWSCProductList` (wscapi) | Só edição cliente; WSC não existe em Server [DOC] | Leitura | Nenhum | API do Windows | — | `productState` não documentado; entradas velhas após desinstalar [RELATO] | T15 | **Adotar só para exibir** |
| Segunda opinião local | `MpCmdRun.exe -Scan -ScanType 3 -File … -DisableRemediation` | Win 10/11 com Defender ativo | Doc exige elevação [DOC]; conta comum [PENDENTE] | Pode consultar a nuvem (MAPS), conforme a política do Defender | Componente do Windows | Uma invocação por alvo; sem lista | Código 2 = ameaça **ou** erro [DOC]; ~70% de código 2 em varreduras paralelas como SYSTEM [RELATO 2023] | T16–T19 | **Adotar como opcional**, só serial |
| Segunda opinião manual | Microsoft Safety Scanner (`msert.exe`) | Win 7–11, x86/x64 [DOC] | [PENDENTE] (UAC provável) | Não documentado | Termos da Microsoft | Expira 10 dias após o download [DOC] | **Remove** ameaças e reverte alterações [DOC] | — | **Só link e aviso** |
| Segunda opinião manual | ESET Online Scanner (v3.x) | Win 7–11 [DOC ESET] | UAC exigido [DOC ESET] | Termos de uso + opções de programa de melhoria e LiveGrid [DOC ESET KB2921] | Termos próprios ao abrir | Grátis; oferece "varredura periódica" | Remove ameaças automaticamente [DOC ESET UK FAQ]; cria atalho e tarefa periódica | — | **Só link e aviso** |
| Validação | Assinatura `.hdb` local via `sigtool` | idem | Usuário comum | Nenhum | — | — | Hash não casa com texto/HTML pré-processado [DOC] | T7 | **Adotar no CI/testes** |
| Validação manual | EICAR (eicar.org) | — | — | — | Termos da EICAR | — | Defender ativo remove na hora [RELATO 2026] | T20 | **Só manual** |
| Referência de UI | alexbeatnik/ClamAV-WindowsUI | .NET Fx 4.8 WinForms | — | — | Apache-2.0 | — | 11 commits, 0 estrelas | — | **Só referência** |
| Referência de UI | ArsenTech/clamav-gui | Tauri (multiplataforma) | — | — | `LICENSE.md` [PENDENTE: qual licença] | — | Ativo jan–abr/2026; linha v1.0.x | — | **Só referência** |

---

## 3. Contratos técnicos

### 3.1 Instalação e localização do ClamAV

- **Pacotes oficiais 1.5.5** (página de download, 17/11/2026) [DOC]: `clamav-1.5.5.win.x64.msi` (214,2 MB), `clamav-1.5.5.win.x64.zip` (215,4 MB), cada um com um `.sig` (GPG). Na LTS: `clamav-1.4.7.win.x64.msi`/`.zip` (~182 MB).
- **Pasta padrão do MSI:** `C:\Program Files\ClamAV` (exemplo da página Configuration) [DOC]. Dentro dela ficam `clamscan.exe`, `freshclam.exe`, `sigtool.exe`, `clamd.exe`, `clamdscan.exe` e `conf_examples\freshclam.conf.sample` [DOC].
- **Ordem de busca do arquivo de configuração no Windows** [DOC]: (1) registro `HKLM\Software\ClamAV\ConfDir`; (2) pasta de `libclamav.dll`; (3) `C:\ClamAV`.
- **Ordem de busca da pasta de bases** [DOC]: (1) registro `DataDir`; (2) `<pasta de libclamav.dll>\database`; (3) `C:\ClamAV\db`.
- O MSI precisar de admin é provável. A documentação 0.101 dizia isso, mas não há confirmação para a 1.5 [PENDENTE T1].
- **Descoberta pelo app:** procurar `%ProgramFiles%\ClamAV\clamscan.exe`, depois a chave `HKLM\Software\ClamAV`, depois a pasta portátil escolhida pelo usuário. Validar pela saída de `clamscan.exe --version`.

### 3.2 Versão e idade da base

- `clamscan --version` usa o formato `printf("ClamAV %s/%u/%s", versão, db_version, ctime(&db_time))` (`common/misc.c`, tag `clamav-1.5.5`) [DOC]. Se não achar `daily.cvd`/`daily.cld`, imprime apenas `ClamAV %s\n` [DOC]. A pasta vem de `freshdbdir()`, que lê o `DatabaseDirectory` do `freshclam.conf` **padrão**, não o nosso.
  - Exemplo esperado: `ClamAV 1.5.5/27830/Wed Nov 25 09:12:34 2026`. O número da base e a data são ilustrativos [PENDENTE T11].
  - O `ctime` sai no formato C `ddd MMM d HH:mm:ss yyyy`, em hora **local**, com o dia preenchido por espaço (`Nov  5`). Ao fazer o parse, colapsar espaços duplos.
- **Fonte preferida da idade:** `sigtool.exe --info=<db>\daily.cvd` (ou `.cld`). Os campos literais são `File:`, `Build time:`, `Version:`, `Signatures:`, `Functionality level:`, `Builder:`, `MD5:`, `Digital signature:`, `Verification OK.` (`sigtool/sigtool.c`, 1.5.5) [DOC]. Ler os dois arquivos e ficar com a maior `Version`.
- **Política de idade (proposta):** até 2 dias = "atualizada"; de 3 a 7 = "aviso"; mais de 7 = "desatualizada". A varredura continua permitida, com um selo na interface.
- **Tamanho das bases:** após a aposentadoria de assinaturas de 18/12/2025, `main.cvd` tem ~85 MiB e `daily.cvd` ~22 MiB [DOC blog].

### 3.3 `clamscan` — flags (man page `docs/man/clamscan.1.in`, tag `clamav-1.5.5`) [DOC]

| flag | semântica / padrão | uso no app |
|---|---|---|
| `-f, --file-list=FILE` | Lê os arquivos a varrer, um por linha; **ignora** caminhos passados na linha de comando, com aviso | **sempre** |
| `--database=DIR` | Carrega todas as bases do diretório | **sempre** (base privada) |
| `--no-summary` | Suprime o resumo | **não usar**; o resumo serve para conferência |
| `-i, --infected` / `-o, --suppress-ok-results` | Imprime só infectados / omite os `OK` | **não usar**; os `OK` alimentam o progresso |
| `-r, --recursive` | Recursão em diretórios | Desnecessária: a lista só contém arquivos |
| `--max-filesize=#n` | Padrão 100 MB, máximo 2 GB; arquivos maiores são pulados como limpos | Manter o padrão + `--alert-exceeds-max` |
| `--max-scansize=#n` | Padrão 400 MB por contêiner | manter |
| `--max-recursion=#n` | Padrão 17, máximo 100 | manter |
| `--max-files=#n` | Padrão 10000 por contêiner | manter |
| `--alert-exceeds-max[=yes/no(*)]` | Alerta `Heuristics.Limits.Exceeded` | **yes** |
| `--alert-encrypted[=yes/no(*)]` | Alerta em zip, 7z, rar e pdf criptografados | **yes** |
| `--follow-dir-symlinks` / `--follow-file-symlinks` `[0/1(*)/2]` | 0 = nunca; 1 = só os passados diretamente; 2 = sempre | `=0` nos dois; o C# resolve links antes |
| `--stdout` | Tudo no stdout, **exceto a saída da libclamav** | Não usar; capturar stdout e stderr separados |
| `--heuristic-alerts[=yes(*)]` | Detecção heurística | padrão |
| `--official-db-only` | Só assinaturas oficiais | **yes** em produção |
| `-V, --version` | Versão | §3.2 |

- **Leitura do `--file-list`** (`common/misc.c`, função `filelist()`, 1.5.5) [DOC]: usa `fopen(..., "r")` e `fgets(buff, 1024, fs)` num buffer estático de 1025 bytes. Remove `\n`/`\r` do fim da linha. **Não converte codificação.** Consequências:
  - Linhas com mais de 1023 bytes são **truncadas ou divididas**. O app deve tirar esses caminhos da lista e marcá-los como "não verificado (caminho longo)" [PENDENTE T4].
  - Um BOM UTF-8 vira parte do primeiro caminho. **Gravar sem BOM.**
  - CRLF é aceito.
- **Conversão para UTF-16** (`win32/compat/w32_stat.c`, `uncpath()`, 1.5.5) [DOC]: tenta `MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS)` e aceita o resultado se a ida e volta for idêntica. Se não for, cai para `CP_ACP`. Adiciona o prefixo `\\?\` em caminhos locais e mantém UNC sem prefixo. O buffer é de `PATH_MAX`. A documentação confirma que "a entrada da API deve ser UTF-8; ANSI é aceito por legado" [DOC Scanning].
- **Argumentos de linha de comando:** `main(int argc, char **argv)` sem `wmain` (`clamscan/clamscan.c`, 1.5.5) [DOC]. Caminhos em argv passam pela página de código ANSI, e caracteres fora dela se perdem. Por isso, **todo caminho de usuário vai pelo arquivo de lista**, e o caminho do próprio arquivo de lista e o de `--database` devem ser ASCII (ex.: `%LOCALAPPDATA%` em formato 8.3 ou copiado para uma pasta ASCII) [PENDENTE T3].

### 3.4 Formato de saída e regex (strings literais de `clamscan/manager.c` e `clamscan.c`, 1.5.5) [DOC]

Por arquivo (stdout):

```text
C:\Users\ana\Downloads\setup.exe: OK
C:\Users\ana\Downloads\a.zip: Win.Test.EICAR_HDB-1 FOUND
C:\Users\ana\Downloads\big.iso: Heuristics.Limits.Exceeded.MaxFileSize FOUND
C:\Users\ana\Downloads\x.bin: Can't allocate memory ERROR
C:\Users\ana\vazio.txt: Empty file
```

Os nomes `Win.Test.EICAR_HDB-1` e `Heuristics.Limits.Exceeded.MaxFileSize` são ilustrativos [RELATO/PENDENTE T6, T8]. A mensagem antes de `ERROR` vem de `cl_strerror()`.

Avisos (stderr; `logg(LOGG_WARNING, …)` e libclamav):

```text
WARNING: Can't open file C:\x\y.dat: Permission denied
LibClamAV Warning: <mensagem>
```

Também existem `"%s: Not supported file type"`, `"%s: Can't access file"`, `"%s: Excluded"` e `"%s: Symbolic link"`. A linha `"%s: Access denied"` só é compilada fora do Windows [DOC].

Resumo (formatos literais de `clamscan.c`):

```text
----------- SCAN SUMMARY -----------
Known viruses: 3627519
Engine version: 1.5.5
Scanned directories: 0
Scanned files: 1200
Infected files: 1
Total errors: 2
Data scanned: 812.40 MiB
Data read: 790.10 MiB (ratio 1.03:1)
Time: 95.312 sec (1 m 35 s)
Start Date: 2026:11:26 14:02:11
End Date:   2026:11:26 14:03:46
```

`Total errors:` só aparece quando é maior que 0. `End Date:` tem três espaços. Os números são ilustrativos. As barras de progresso `Loading:`/`Compiling:` só aparecem com stdout em TTY e sem `--infected`/`--no-summary` [DOC]. Redirecionado, não aparecem.

Regex sugeridas (.NET, `RegexOptions.CultureInvariant`; aplicar à linha sem `\r`):

```text
OK        ^(?<path>.+): OK$
FOUND     ^(?<path>.+): (?<sig>[^\s:]+) FOUND$
ARCHIVE   ^(?<path>.+?)!\((?<idx>\d+)\)(?<rest>.*): (?<sig>[^\s:]+) FOUND$   (só com saída verbosa de arquivo)
ERROR     ^(?<path>.+): (?<msg>.+) ERROR$
EMPTY     ^(?<path>.+): Empty file$
EXCLUDED  ^(?<path>.+): (?:Excluded(?: \(/proc\))?|Symbolic link)$
CANTOPEN  ^(?:WARNING: )?Can't open file (?<path>.+): (?<msg>.+)$
NOTSUPP   ^(?:WARNING: )?(?<path>.+): (?:Not supported file type|Can't access file)$
LIBWARN   ^LibClamAV (?<lvl>Warning|Error): (?<msg>.*)$
SUMHDR    ^-{11} SCAN SUMMARY -{11}$
SUMKV     ^(?<k>Known viruses|Engine version|Scanned directories|Scanned files|Infected files|Total errors|Data scanned|Data read|Time|Start Date|End Date):\s+(?<v>.+)$
VERSION   ^ClamAV (?<ver>\d+\.\d+\.\d+)(?:/(?<db>\d+)/(?<date>.+))?$
```

- **Classificação da assinatura:** `^Heuristics\.Limits\.Exceeded` → `NaoVerificadoLimite`; `^Heuristics\.Encrypted` → `NaoVerificadoCriptografado`; `^Heuristics\.` (outros) → `Suspeito`; `\.UNOFFICIAL$` ou base de teste → `Teste`; o resto → `Detectado`.
- **Casamento resultado ↔ arquivo:** como o `.+` é guloso, o `path` impresso é o texto que veio da lista. O app compara com o conjunto que enviou, após normalizar maiúsculas/minúsculas no NTFS e `/`→`\`. Linha que não casa com nenhum arquivo enviado → registrar "linha não reconhecida" e não descartar.

### 3.5 Códigos de saída e codificação

- **`clamscan`** [DOC man + `scanmanager()`]: `0` = nada encontrado; `1` = vírus encontrado; `2` = erro. Precedência literal: `if (info.ifiles) ret = 1; else if (info.errors) ret = 2;`. Ou seja, **detecção + erro devolve 1**. Erros de inicialização (opções, base, logger) também devolvem 2, sem linhas por arquivo. Se não houve nenhuma linha por arquivo, a falha é **global**.
- **Codificação do stdout:** há conflito entre as fontes. A documentação diz que a saída do console "é sempre OEM, mesmo redirecionada" [DOC Scanning]. O código 1.5.5 chama `SetConsoleOutputCP(CP_UTF8)` [DOC fonte], e a 1.5.0 anunciou "melhoria no tratamento de nomes UTF-8 na saída do clamscan" [DOC blog]. **Contrato provisório:** ler stdout e stderr como bytes, tentar UTF-8 estrito e, se falhar, decodificar com a página OEM do sistema [PENDENTE T2].
- **Cancelamento:** `Process.Kill(entireProcessTree: true)` no `clamscan` é seguro, porque sem `--move`/`--remove` ele não altera arquivos. O resultado parcial vale até a última linha recebida.

### 3.6 `freshclam` sob demanda

`freshclam.conf` mínimo gerado pelo app (sem a linha `Example`) [DOC Configuration + FAQ]:

```text
DatabaseDirectory C:\Users\<u>\AppData\Local\CataCarnica\clamav\db
DatabaseMirror database.clamav.net
```

- Invocação: `freshclam.exe --config-file=<nosso.conf> --stdout`. Confirmar `--config-file`/`--datadir` em `freshclam --help` da 1.5.5 [PENDENTE T9].
- Ao lado das bases, o `freshclam` grava `freshclam.dat`, que guarda o estado de cool-down [DOC/RELATO], e `mirrors.dat`.
- Mensagens a reconhecer:
  - `^WARNING: FreshClam (?:previously )?received error code (?<code>429|403)` → `LimitadoOuBloqueado`
  - `^WARNING: You are (?:still )?on cool-down until after: (?<ts>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})` → `EmEspera(ts)` [RELATO 2021–2024]
  - `Forbidden; Blocked by CDN` → `Bloqueado` (versão EOL ou bloqueio de IP) [RELATO ClamWin, nov/2025]
  - `Your ClamAV installation is OUTDATED` → só "motor desatualizado". **Não** indica falha de download [DOC]
  - `Current functionality level = X, required = Y` → aviso: nem todas as assinaturas serão usadas [DOC]
- Código de saída `11` = falha de HTTP GET [RELATO Proxmox]. A tabela completa vem da man page do `freshclam` [PENDENTE].
- Regras do app: uma tentativa por hora no máximo (guardar o horário em `settings.json`); respeitar `cool-down`; sem novas tentativas automáticas.

### 3.7 Microsoft Defender — WMI (sem PowerShell)

Namespace `root\Microsoft\Windows\Defender`, classe `MSFT_MpComputerStatus` (singleton). Requisitos: Win 8.1+; MOF `ProtectionManagement.mof` [DOC página arquivada, 31/05/2018].

| propriedade | tipo WMI | tipo C# | observação |
|---|---|---|---|
| `AMRunningMode` | string [PENDENTE: tipo] | `string` | `Normal`, `Passive Mode`, `EDR Block Mode`, `SxS Passive Mode` [DOC Defender for Windows, 05/10/2026]; o compat doc cita `Passive`; outros valores (ex.: `Not running`) [PENDENTE] |
| `AMServiceEnabled` | boolean | `bool` | motor habilitado |
| `AntivirusEnabled` | boolean | `bool` | |
| `AntispywareEnabled` | boolean | `bool` | |
| `RealTimeProtectionEnabled` | boolean | `bool` | |
| `OnAccessProtectionEnabled` | boolean | `bool` | |
| `AntivirusSignatureVersion` | string | `string` | ex.: `1.413.102.0` |
| `AntivirusSignatureLastUpdated` | DateTime | `DateTime?` | hora local; nulo se nunca atualizou |
| `AntivirusSignatureAge` | uint32 | `uint` | 65535 se nunca atualizou |
| `AMProductVersion` / `AMEngineVersion` | string | `string` | |
| `IsTamperProtected`, `DefenderSignaturesOutOfDate` | boolean [PENDENTE] | `bool?` | só no doc do cmdlet |
| `ProductStatus` | uint32 [PENDENTE] | `uint?` | bits `MP_STATUS_FLAG_*` (ex.: `1<<5` = assinaturas AV desatualizadas) [DOC lwef] |

Em C#: `System.Management` → `new ManagementObjectSearcher(new ManagementScope(@"\\.\root\Microsoft\Windows\Defender"), new ObjectQuery("SELECT * FROM MSFT_MpComputerStatus"))`, com timeout de ~10 s em `EnumerationOptions`. Datas em CIM_DATETIME → `ManagementDateTimeConverter.ToDateTime`. Sempre ler propriedades com `obj.Properties[...]`, tolerando ausência (`ManagementException` `NotFound`). Atenção: `System.Management` usa COM e não é compatível com trimming/AOT.

Erros a mapear (HRESULT de `ManagementException.ErrorCode`/`COMException`):

- `0x8004100E` WBEM_E_INVALID_NAMESPACE / `0x80041010` WBEM_E_INVALID_CLASS → **indisponível**
- `0x80041003` WBEM_E_ACCESS_DENIED / `0x80070005` E_ACCESSDENIED → **acesso insuficiente**
- `0x800106BA` (serviço do Defender desativado, segundo a tabela de erros do MpCmdRun [DOC]) → **inativo**

### 3.8 `root\SecurityCenter2` → `AntiVirusProduct`

- Propriedades: `displayName` (string), `instanceGuid` (string), `pathToSignedProductExe` (string), `pathToSignedReportingExe` (string), `productState` (uint32), `timestamp` (string).
- Só existe em edição **cliente**. `IWSCProductList` informa "servidor: nenhum suportado" [DOC].
- Decodificação de `productState` (**não documentada**, comunidade) [RELATO]:
  - `(s >> 12) & 0xF`: 1 = ligado, 0 = desligado, 2 = adiado, 3 = expirado
  - `(s >> 4) & 0xF`: 0 = assinaturas em dia, 1 = desatualizadas
  - `(s >> 8) & 0xF`: dono do produto
  - Exemplos: `397568` (0x61100) = Defender ligado e em dia; `393472` (0x60100) = Defender desligado; `266240` (0x41000) = terceiro ligado e em dia.
- Alternativa documentada: COM `IWSCProductList::Initialize(WSC_SECURITY_PROVIDER_ANTIVIRUS)` → `IWscProduct.ProductState` (`WSC_SECURITY_PRODUCT_STATE_ON=0/OFF=1/SNOOZED=2/EXPIRED=3`) e `SignatureStatus` (`OUT_OF_DATE=0/UP_TO_DATE=1`) [DOC]. Candidata para a v2.

### 3.9 `MpCmdRun.exe`

- **Localização** [DOC, 09/06/2026]: `%ProgramData%\Microsoft\Windows Defender\Platform\<versão>\MpCmdRun.exe` é a mais recente e preferida. A alternativa é `%ProgramFiles%\Windows Defender\MpCmdRun.exe`. O app escolhe a subpasta de `Platform` com a maior versão (ordenar por `Version.Parse` do nome sem o sufixo `-0`), validando a assinatura Authenticode da Microsoft.
- **Comando:** `MpCmdRun.exe -Scan -ScanType 3 -File "<alvo>" -DisableRemediation [-ReturnHR]`.
- **Efeitos de `-DisableRemediation`** [DOC]: exclusões **ignoradas**; arquivos compactados varridos; nenhuma ação; **nada no log de eventos nem na interface**; detecções **só na saída do comando**.
- **Códigos de retorno** [DOC]: `0` = nada encontrado (ou remediado); `2` = ameaça não remediada, ação manual pendente **ou erro de varredura**. `-ReturnHR` devolve o HRESULT real e é recomendado para separar ameaça de erro [PENDENTE T17].
- **Saída sem ameaça** [RELATO Cohesity]:

  ```text
  Scan starting...
  Scan finished.
  Scanning C:\Program Files\Windows Defender found no threats.
  ```

- **Saída com ameaça (formato esperado, não confirmado)** [PENDENTE T18]:

  ```text
  Scanning C:\t\x found 1 threats.
  <===========================LIST OF DETECTED THREATS==========================>
  ----------------------------- Threat information ------------------------------
  Threat                  : Virus:DOS/EICAR_Test_File
  Resources               : 1 total
      file                : C:\t\x
  ```

  Regex provisórias:
  - `^Scanning (?<path>.+) found (?<n>no|\d+) threats\.$`
  - `^Threat\s+:\s+(?<name>.+)$`
  - `^\s+file\s+:\s+(?<path>.+)$`

  Confirmar se o texto muda com o idioma do Windows (PT-BR).
- **Elevação:** a documentação manda rodar em prompt elevado [DOC]. Se a varredura personalizada funciona com conta comum ainda está [PENDENTE T16].
- **Cancelamento:** `-Cancel` "tenta cancelar varreduras rápidas ou completas ativas" [DOC]. É global e não mira a varredura personalizada, então **não usar**. Cancelar na interface = parar de esperar + matar o `MpCmdRun`. Se a varredura continua dentro do `MsMpEng` está [PENDENTE T19]. `-Timeout` só aceita dias (mínimo 1), então é inútil aqui.
- **Concorrência:** executar **em série** [RELATO Q&A 1164115: paralelismo → código 2 em ~70%].
- Logs do cliente: `%TEMP%\MpCmdRun.log` (conta comum) [RELATO Q&A 5848325].

---

## 4. Estados do Defender e como detectar cada um

Ordem de avaliação (o primeiro que casar vence):

| estado | sinais | ação no app |
|---|---|---|
| **acesso insuficiente** | A consulta WMI devolve `0x80041003`/`0x80070005`; ou `MpCmdRun` devolve HRESULT `0x80070005` (com `-ReturnHR`) ou `hr=80070005` na saída | Mostrar "sem permissão para consultar/usar o Defender". Oferecer abrir `windowsdefender://threat`. Nunca pedir elevação automática |
| **indisponível** | Namespace ou classe inexistente (`0x8004100E`/`0x80041010`); ou não há `MpCmdRun.exe` em nenhum dos dois caminhos; ou o serviço `WinDefend` não existe (`ServiceController.GetServices()`) | Ocultar as ações do Defender; mostrar "Defender não presente" (removido, edição sem Defender ou imagem modificada) |
| **inativo** | A classe responde, mas `AMServiceEnabled=false` ou `AntivirusEnabled=false`, ou `AMRunningMode` ∉ {Normal, Passive…, EDR…, SxS…} (ex.: `Not running` [PENDENTE]); ou o MpCmdRun devolve `0x800106BA` [DOC]. Contexto: com outro AV primário num Win 10/11 **não integrado ao MDE**, o Defender entra em "Disabled mode" automaticamente [DOC compat, 21/08/2026]. Cruzar com SecurityCenter2 para nomear o AV ativo | Mostrar "Defender desativado; antivírus ativo: <displayName>". Varredura do Defender indisponível |
| **passivo** | `AMRunningMode` contém `Passive` (inclui `SxS Passive Mode` = convivência com outro AV e varredura periódica limitada) ou é `EDR Block Mode` [DOC]. No Win 11 com Smart App Control ligado, o Defender pode ficar passivo sem MDE [DOC compat] | Mostrar "Defender em modo passivo". `MpCmdRun` sob demanda **pode** funcionar [PENDENTE T14]; tentar e tratar o erro |
| **ativo** | `AMRunningMode == "Normal"` **e** `AMServiceEnabled` **e** `AntivirusEnabled` | Liberar a segunda opinião. Mostrar separadamente `RealTimeProtectionEnabled` e a idade (`AntivirusSignatureLastUpdated`; aviso se `AntivirusSignatureAge > 3` ou `DefenderSignaturesOutOfDate`) |

Observação [DOC compat]: se o serviço da Central de Segurança (`wscsvc`) estiver desativado, o Defender não enxerga o AV de terceiros e continua ativo, o que gera conflito. O app deve mostrar um aviso quando SecurityCenter2 estiver inacessível.

---

## 5. Riscos, falhas conhecidas e testes

### Riscos e falhas

1. **Caminhos Unicode.** [RELATO issue #418, 0.104.x, Win10 x64] Arquivos com "ü" geravam "Can't open" e caracteres embaralhados (`├╝`). A correção foi via conversão UTF-8 → UTF-16 + `CreateFileW` (commit em `others_common.c`), com dúvida entre os comentários sobre a versão exata. O código 1.5.5 trata UTF-8 em `uncpath()` [DOC]. O risco que sobra está em argv ANSI e na codificação da saída. Mitigação: `--file-list` em UTF-8 e leitura da saída como bytes.
2. **Caminhos longos.** `--file-list` corta em 1023 bytes e `uncpath()` usa buffer `PATH_MAX`. Mitigação: caminhos que excedem o limite viram "não verificado".
3. **Silêncio sobre limites.** Arquivos acima de 100 MB são "limpos" sem aviso. Mitigação: `--alert-exceeds-max=yes` + estado próprio.
4. **Código de saída ambíguo.** O 1 esconde erros. Mitigação: contar `ERROR`/`Can't open` linha a linha e conferir com `Total errors:`. Atenção: `Can't access file` só define `ret=2`, sem incrementar `info.errors` [DOC].
5. **Custo de memória e tempo.** ~3 GiB de RAM recomendados [DOC]. Pico de 1,2 a 1,5 GB por processo [RELATO lista, jun/2024]. Carga de ~10 s (8,64 M assinaturas, issue #590, 2022) a ~23 s [RELATO 1.0.7]. Mitigação: um processo por vez, nunca `clamscan` em paralelo.
6. **Defender interferindo.** Com proteção em tempo real ativa, a leitura pelo `clamscan` dispara a varredura no acesso do Defender. Um arquivo malicioso pode ser bloqueado ou posto em quarentena **pelo Defender** no meio da varredura, gerando `Can't open file … Permission denied`. Mitigação: classificar como "bloqueado pelo sistema" e consultar `Get-MpThreatDetection` via WMI `MSFT_MpThreatDetection` [PENDENTE].
7. **OneDrive e arquivos na nuvem.** Ler um arquivo ainda não baixado dispara o download. Mitigação: o enumerador C# pula `FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS` (0x400000), `RECALL_ON_OPEN` (0x40000) e `OFFLINE` (0x1000), mostrando a contagem de pulados.
8. **CDN.** 429 → cool-down de 4 h a 24 h gravado em `freshclam.dat` [RELATO 2021/2024]. 403 para versões EOL e para ClamWin 0.103 [RELATO nov/2025]. Pedidos de exceção "não serão concedidos" [RELATO]. Mitigação: limite local de tentativas + exibir o horário do fim da espera.
9. **EOL.** A 1.4 LTS acaba em 15/08/2027. A 1.5 vai até "1.7 + 4 meses" [DOC]. Versões EOL podem ser bloqueadas no CDN, e o ClamAV pode bloquear patches antigos 4 meses após um patch novo [DOC]. Mitigação: o app avisa quando a versão do motor não é o patch mais recente conhecido (lista embutida + "OUTDATED" do freshclam).
10. **SecurityCenter2 enganoso.** Entradas de produtos desinstalados persistem [RELATO techcommunity]. O `productState` não é documentado.
11. **MpCmdRun.** Exige elevação segundo a documentação. Código 2 ambíguo. Falhas em paralelo. A saída com ameaça e o idioma não estão confirmados.
12. **EICAR no repositório ou binário.** Antivírus de usuários e de CI podem sinalizar o próprio CataCarniça. Mitigação: testes com `.hdb` de hash local; EICAR só manual, em pasta temporária, ciente de que o Defender ativo o remove na hora [RELATO Q&A fev/2026: Win11 25H2 removeu todos].
13. **Segundas opiniões que agem.** O Safety Scanner remove ameaças e expira em 10 dias [DOC]. O ESET remove automaticamente e oferece varredura periódica [DOC ESET]. Os dois contrariam "somente ações reversíveis" e "sem residente", por isso ficam só como links com aviso.

### Testes a executar no Windows 11 x64 (conta comum, salvo indicação)

- **T1** Instalar o MSI 1.5.5: pede UAC? Pasta final? Grava `HKLM\Software\ClamAV`? O ZIP extraído em `%LOCALAPPDATA%` funciona sem admin?
- **T2** Arquivo `ação_日本語_ü.txt`: varrer via `--file-list` UTF-8 sem BOM. Capturar os bytes de stdout redirecionado e verificar se vêm em UTF-8 ou OEM.
- **T3** O mesmo caminho passado em argv: confirmar a perda de caracteres fora de CP1252.
- **T4** Caminhos de 300, 1023, 1100 bytes e mais de 260 caracteres: comportamento da lista e de `uncpath`.
- **T5** Lote com 1 detecção + 1 arquivo bloqueado (aberto com `FileShare.None`): exit code = 1? Linhas `ERROR`/`Can't open`?
- **T6** `sigtool --md5 alvo.bin > t.hdb` + `clamscan -d t.hdb -f lista.txt`: o nome sai como `alvo.bin FOUND` ou com `.UNOFFICIAL`? Exit 1?
- **T7** Mesmo teste no CI (runner Windows), servindo de teste de regressão do parser.
- **T8** Arquivo de 150 MB + `--alert-exceeds-max=yes`: nome exato da assinatura `Heuristics.Limits.Exceeded.*`. Zip com senha + `--alert-encrypted`.
- **T9** `freshclam --config-file=… --stdout` com conta comum na pasta privada. Confirmar as flags e os códigos de saída.
- **T10** Rodar `freshclam` 2× seguidas: aparece a mensagem "up to date"? Nenhum 429?
- **T11** `clamscan --version` vs `sigtool --info=daily.cvd`: formatos reais e fuso horário.
- **T12** WMI `MSFT_MpComputerStatus` como conta comum: retorna os campos? Qual o tipo CIM de `AMRunningMode`?
- **T13** Instalar um AV de terceiros gratuito numa VM: valores de `AMRunningMode`/`AMServiceEnabled` e erro do MpCmdRun.
- **T14** VM com Smart App Control ligado + AV de terceiros: confirmar "passivo" e se o `MpCmdRun` sob demanda funciona.
- **T15** SecurityCenter2 antes e depois de desinstalar o AV de terceiros: entrada velha?
- **T16** `MpCmdRun -Scan -ScanType 3 -File <arquivo> -DisableRemediation` sem elevação: funciona? HRESULT?
- **T17** Mesmo comando com `-ReturnHR`: valores com e sem ameaça e com caminho inexistente.
- **T18** Saída com detecção (EICAR em pasta temporária com RTP desligada manualmente pelo testador). Repetir com Windows em PT-BR.
- **T19** Matar o `MpCmdRun` durante a varredura de uma pasta grande: a varredura continua (ver `MSFT_MpComputerStatus`/eventos)?
- **T20** EICAR manual: `clamscan` detecta? O Defender interfere ao criar o arquivo?

---

## 6. Comparação: `clamscan --file-list` vs `clamd` + `clamdscan`

| critério | `clamscan` em lote (`-f`) | `clamd` + `clamdscan` |
|---|---|---|
| Residente | Não | Sim (ou "efêmero" durante a varredura) |
| Carga da base | A cada invocação (10–30 s, ~1–1,5 GB) | Uma vez por vida do daemon |
| Paralelismo | Um processo; paralelizar multiplica a memória [RELATO Arch wiki] | Threads internas (`MaxThreads`) + `--multiscan` |
| Comunicação | stdout/stderr | Socket TCP local no Windows (sem socket Unix) |
| Segurança | Nenhuma superfície nova | Porta local que qualquer processo pode usar |
| Cancelamento | Matar o processo | `clamdscan` + parar o daemon |
| Referência | — | ClamAV-WindowsUI usa daemon efêmero + vários `clamdscan`, com fallback para `clamscan` [DOC README] |
| **Decisão** | **v1** | **Descartar na v1**; prova de conceito "efêmero em 127.0.0.1, porta aleatória, encerrado no fim" na v2 |

---

## 7. GUIs de referência (sem copiar código)

- **alexbeatnik/ClamAV-WindowsUI** (README lido em 26/11/2026): Apache-2.0; C# .NET Framework 4.8 WinForms; exe único de ~380 KB; 11 commits, 0 estrelas. Sobe o `clamd`, roda vários `clamdscan` em paralelo e desliga o daemon no fim; cai para o `clamscan` se falhar. Log colorido com progresso. Baixa a base no primeiro uso e avisa quando está velha. Quarentena em blobs `.quar` com XOR + SHA-256, com restauração. Ideia útil: o aviso de base velha e o modelo de daemon efêmero.
- **ArsenTech/clamav-gui:** Tauri (TS + Rust); commits de jan a abr/2026 (espelho no Codeberg); bandeja do sistema; multilíngue; próxima versão "v1.0.4 (GUI Updater)". A página do GitHub não pôde ser lida (limite de requisições), então licença e parsing ficam [PENDENTE].

---

## 8. Fontes (acesso em 26/11/2026)

- ClamAV, página de download (1.5.5 e 1.4.7, Windows): https://www.clamav.net/download
- ClamAV, política de EOL (tabela com 1.5.5/1.4.7): https://docs.clamav.net/faq/faq-eol.html
- ClamAV blog (1.5.5/1.4.7 em 18/11/2026; 1.5.0–1.5.4; aposentadoria de assinaturas): https://blog.clamav.net
- ClamAV, FAQ win32: https://docs.clamav.net/faq/faq-win32.html (fonte no GitHub `clamav-documentation/main/src/faq/faq-win32.md`)
- ClamAV, Configuration (caminhos no Windows, `conf_examples`): https://docs.clamav.net/manual/Usage/Configuration.html
- ClamAV, Scanning (notas de Windows: UTF-8, OEM, glob): https://docs.clamav.net/manual/Usage/Scanning.html
- ClamAV, requisitos (3 GiB+): https://docs.clamav.net/
- ClamAV, Hash Signatures (`sigtool --md5`, `clamscan -d`): https://docs.clamav.net/manual/Signatures/HashSignatures.html
- ClamAV, FAQ do freshclam (429/403/1020, OUTDATED): https://docs.clamav.net/faq/faq-freshclam.html
- Man page do clamscan, tag 1.5.5: https://raw.githubusercontent.com/Cisco-Talos/clamav/clamav-1.5.5/docs/man/clamscan.1.in
- Código-fonte, tag 1.5.5: `clamscan/manager.c`, `clamscan/clamscan.c`, `common/misc.c`, `win32/compat/w32_stat.c`, `sigtool/sigtool.c` em https://raw.githubusercontent.com/Cisco-Talos/clamav/clamav-1.5.5/
- Issue #418 (nomes com trema no Windows): https://github.com/Cisco-Talos/clamav/issues/418
- Issue #590 (tempo de Loading/Compiling): https://github.com/Cisco-Talos/clamav/issues/590
- Lista clamav-users, `clamscan -f` vs `clamdscan` (1.0.7): https://mail-archive.com/clamav-users@lists.clamav.net/msg53237.html
- Lista clamav-users, cool-down de 24 h em `freshclam.dat` (jul/2024): https://go.mail-archive.com/clamav-users@lists.clamav.net/msg53139.html
- Lista clamav-users, cool-down de 4 h (abr/2021): https://www.mail-archive.com/clamav-users@lists.clamav.net/msg50481.html
- Lista clamav-users, memória de 1,2 a 1,5 GB (jun/2024): https://go.mail-archive.com/clamav-users@lists.clamav.net/msg53085.html
- Lista ClamWin, 403 Blocked by CDN (nov/2025): https://sourceforge.net/p/clamwin/mailman/message/59261362/
- Proxmox, exit code 11 / 429: https://forum.proxmox.com/goto/post?id=380552
- Microsoft, Defender Antivirus no Windows (valores de AMRunningMode; atualizada em 05/10/2026): https://learn.microsoft.com/en-us/defender-endpoint/microsoft-defender-antivirus-windows
- Microsoft, compatibilidade com outros produtos (atualizada em 21/08/2026): https://learn.microsoft.com/en-us/defender-endpoint/microsoft-defender-antivirus-compatibility
- Microsoft, MSFT_MpComputerStatus (arquivada, 31/05/2018): https://learn.microsoft.com/en-us/previous-versions/windows/desktop/defender/msft-mpcomputerstatus
- Microsoft, Get-MpComputerStatus: https://learn.microsoft.com/powershell/module/defender/get-mpcomputerstatus
- Microsoft, MpCmdRun (atualizada em 09/06/2026): https://learn.microsoft.com/en-us/defender-endpoint/command-line-arguments-microsoft-defender-antivirus
- Microsoft Q&A 1164115 (MpCmdRun em paralelo → código 2): https://learn.microsoft.com/en-us/answers/questions/1164115/windows-defender-command-line-tool-(mpcmdrun-exe)
- Cohesity, exemplo de saída do MpCmdRun: https://docs.cohesity.com/docs/netbackup/11.0/21733320-167894921-0/v160413222-167894921
- Microsoft, IWSCProductList: https://learn.microsoft.com/en-us/windows/win32/api/iwscapi/nn-iwscapi-iwscproductlist
- Microsoft, WSC_SECURITY_PRODUCT_STATE: https://learn.microsoft.com/windows/win32/api/iwscapi/ne-iwscapi-wsc_security_product_state
- Microsoft, MPSTATUS flags: https://learn.microsoft.com/pl-pl/windows/win32/lwef/mpstatus-flag
- Comunidade, decodificação de productState: https://jdhitsolutions.com/blog/powershell/5187/get-antivirus-product-status-with-powershell/ e https://techcommunity.microsoft.com/tag/securitycenter2
- Microsoft Safety Scanner (atualizada em 04/04/2025): https://learn.microsoft.com/en-us/defender-endpoint/safety-scanner-download
- ESET Online Scanner, primeiros passos: https://help.eset.com/eos/en-US/getting_started.html (trechos via busca); KB2921: https://support.eset.com/kb2921; FAQ (remoção automática): https://www.eset.com/uk/home/online-scanner/
- EICAR: https://www.eicar.org/download-anti-malware-testfile/; Microsoft validate-antimalware: https://learn.microsoft.com/en-au/defender-endpoint/validate-antimalware; Q&A sobre o Defender remover o EICAR (fev/2026): https://learn.microsoft.com/answers/a/12599641
- alexbeatnik/ClamAV-WindowsUI: https://github.com/alexbeatnik/ClamAV-WindowsUI
- ArsenTech/clamav-gui (espelho lido): https://codeberg.org/frju365/clamav-gui; GitHub: https://github.com/ArsenTech/clamav-gui (não lido; limite de requisições)
