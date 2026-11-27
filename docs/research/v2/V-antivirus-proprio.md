# Frente V — Antivírus próprio (v2)

Projeto CataCarniça · pesquisa de 26/11/2026 · Windows 11 x64, C# .NET 10 + WPF, conta de usuário comum, sem driver e sem serviço residente.

Legenda: **[DOC]** confirmado em documentação oficial (URL e data na seção 16) · **[RELATO]** relato público, não oficial · **[PENDENTE]** precisa de teste no Windows ou de confirmação. Protótipos em `/tmp/avproto/core` (net10.0, executado) e `/tmp/avproto/interop` (net10.0-windows, só compilado, 0 erros) em 26/11/2026.

Restrição de escopo: o código de detecção é 100% nosso (sem ClamAV/libclamav, YARA/YARA-X ou pacotes NuGet de terceiros). Usamos APIs do Windows (AMSI, WinTrust, Crypt32), a BCL do .NET (`SHA256`, `AesGcm`, `System.IO.Compression`, `MemoryMappedFile`) e dados públicos baixados sob demanda. Decisão registrada: a BCL e o WPF fazem parte da plataforma e não contam como "biblioteca aberta no produto". Nenhuma amostra de malware foi baixada nem criada. Os testes usam só arquivos benignos sintéticos e o EICAR montado em memória.

---

## 1. Resumo das decisões

1. **Cinco motores independentes, cada um com resultado próprio:** `hash` (malware conhecido), `permissao` (Authenticode/catálogo), `heuristica` (PE, scripts, LNK, Office), `regras` (assinaturas de conteúdo nossas) e `amsi` (provedor do Windows). A UI mostra uma linha por motor e um estado agregado.
2. **Hash conhecido vem do MalwareBazaar (abuse.ch)**, com download opcional pelo usuário. É preciso Auth-Key grátis [DOC]. Uso não comercial é permitido pelos Termos de Uso (vigentes desde 04/11/2025); uso comercial exige assinatura da Spamhaus [DOC]. Baixamos o `full` no máximo 1×/semana e o `recent` (48 h) no máximo 1×/dia. O limite diário é de 4× o tamanho do full por conta [DOC changelog 12/11/2026].
3. **VirusShare fica fora da v2.** A lista é só MD5, sem termos de uso publicados na página [DOC], e o acesso é por convite [RELATO]. ThreatFox (SHA-256) é fonte opcional secundária. NSRL é catálogo de software *conhecido*, não *bom*, então não entra como lista de permissão na v2.
4. **Base local é um arquivo binário ordenado de SHA-256 (32 bytes por entrada) com busca binária via `MemoryMappedFile`.** Protótipo: 100 001 hashes ocupam 3,2 MB, e a busca mmap acerta e erra corretamente [executado]. A atualização faz merge ordenado e troca atômica do arquivo.
5. **A permissão só reduz pontuação heurística, nunca apaga detecção por hash.** Um arquivo que bate com hash de malware e tem assinatura válida vira **Inconclusivo (conflito)**, com os dois fatos exibidos. Catálogo do Windows dispensa heurística.
6. **WinVerifyTrust sem revogação online por padrão** (`WTD_REVOKE_NONE` + `WTD_CACHE_ONLY_URL_RETRIEVAL`). Assim a varredura não faz rede nem trava em CRL/OCSP. A revogação online entra só como "verificação detalhada" sob clique. O estado mostra "revogação não verificada".
7. **A heurística só produz "Suspeito (heurística)", nunca "malware".** O limiar é 60 pontos, com pelo menos 2 motivos de famílias diferentes. Assinatura válida multiplica a pontuação por 0,4 e impõe teto de 40, salvo se o certificado estiver na CSCB do MalwareBazaar.
8. **Regras de conteúdo em JSON nosso** (`cc-regras/1`): strings texto/hex com curinga `??`, condição `all`/`any`/`n`, limites de tamanho e offset. O casamento usa Aho-Corasick escrito por nós (protótipo: ~270 MiB/s em 1 núcleo do contêiner [executado]). O EICAR entra como regra de *prefixo por hash*, sem o literal no arquivo de regras.
9. **AMSI é um motor opcional para scripts e conteúdo decodificado (≤ 2 MiB).** `AmsiResultIsMalware` é **macro**, então reimplementamos `r >= 32768` [DOC]. Falha de HRESULT vira estado `Falha` do motor, nunca "limpo".
10. **Monitoramento só com o app aberto** (`FileSystemWatcher` em Downloads/Desktop + pastas escolhidas, buffer de 64 KiB, debounce de 2 s). A espera de "arquivo pronto" usa **tamanho estável sem lock exclusivo**, para não quebrar o navegador que está gravando.
11. **Quarentena só por clique.** O conteúdo é cifrado em blocos AES-GCM, com chave de 32 bytes protegida por DPAPI (`CryptProtectData` via P/Invoke, sem pacote NuGet). Os metadados guardam caminho, SHA-256, SDDL e Zone.Identifier. Restaurar confere o hash; excluir pede confirmação.
12. **Uma leitura por arquivo:** SHA-256 incremental, Aho-Corasick e contadores de entropia no mesmo laço. A análise de conteúdo vai até 64 MiB e o hash até 512 MiB. Acima disso o estado é `Ignorado (tamanho)`.
13. **Mensagens honestas:** sem nuvem, sem emulação, sem proteção residente, sem desempacotamento. "Sem detecção local" nunca é exibido como "limpo".

---

## 2. Matriz de motores

| motor | fonte/API | custo | falsos positivos | teste | decisão |
|---|---|---|---|---|---|
| `hash` SHA-256 | MalwareBazaar export txt SHA-256 `recent` (48 h, gerado a cada 5 min) e `full` (de hora em hora) [DOC]; Auth-Key obrigatória [DOC] | Grátis para uso não comercial [DOC ToU]. Base estimada em dezenas de MB [PENDENTE: contagem atual]. Busca O(log n) com ~20 comparações | Baixo, mas não zero: há revogações `false_positive` (feed `/malwarebazaar/v1/revocations`, 07/08/2026) e retiradas reversíveis (12/08/2026) [DOC] | T-H1..H4 com base sintética contendo o hash de um arquivo benigno | **Adotar** (opt-in, com chave) |
| `hash` SHA-256 secundário | ThreatFox export "SHA256 hashes" recent/full (zip) [DOC] | Grátis para uso não comercial. O FAQ antigo diz CC0 e os ToU de 2025 exigem assinatura para uso comercial: há conflito, e uso pessoal fica OK nos dois | IOCs expiram e são removidos [DOC] | Igual ao anterior | **Opcional**, desligado por padrão |
| `hash` MD5 | VirusShare `VirusShare_00000..00511.md5`, 131 072 ou 65 536 hashes por arquivo [DOC] | Sem termos na página; acesso por convite [RELATO] | MD5 permite colisão deliberada | — | **Rejeitar na v2** [PENDENTE: termos por e-mail ao admin] |
| `permissao` Authenticode | `WinVerifyTrust` + `WINTRUST_ACTION_GENERIC_VERIFY_V2` [DOC] | Local, alguns ms por PE [PENDENTE medir]. Sem rede no modo cache-only | Não gera FP; gera *falso negativo* (malware assinado com certificado roubado) → CSCB | T-P1..P3 | **Adotar** |
| `permissao` catálogo | `CryptCATAdminAcquireContext2` / `CalcHashFromFileHandle2` / `EnumCatalogFromHash` + WinVerifyTrust `WTD_CHOICE_CATALOG` [DOC] | Local; a primeira chamada carrega o banco de catálogos [PENDENTE medir] | Nenhum | T-P4 com `notepad.exe` e `kernel32.dll` | **Adotar** para `%WINDIR%` e arquivos sem assinatura embutida |
| `permissao` bloqueio de certificado | MalwareBazaar CSCB (CSV, a cada 5 min, Auth-Key) [DOC] | Grátis para uso não comercial | Baixo | T-P5 com uma CSCB sintética contendo o thumbprint de um certificado de teste | **Adotar** junto com o `hash` |
| `heuristica` PE | Parser PE nosso | ~1 ms por PE pequeno [PENDENTE]. Lê cabeçalhos e seções | **Médio**: packers legítimos (UPX), instaladores NSIS/Inno, proteção anti-cópia de jogos | T-E1..E8 com PEs sintéticos | **Adotar**, com pontuação e redutores |
| `heuristica` scripts/LNK/Office | Parsers nossos (texto, MS-SHLLINK, MS-CFB, MS-OVBA, ZIP via BCL) | Baixo; MS-OVBA exige descompressor nosso | **Médio-alto** em scripts de administração legítimos | T-S1..S6, T-L1, T-O1..O2 | **Adotar** com limiar alto |
| `regras` | JSON `cc-regras/1` + Aho-Corasick nosso | ~270 MiB/s/núcleo no protótipo [executado]; meta ≥ 500 MiB/s com tabela plana [PENDENTE] | Depende da regra; regras genéricas pontuam, não detectam | T-R1..R5 | **Adotar** |
| `amsi` | `amsi.dll` [DOC] | Depende do provedor (Defender) | Do provedor; detecção AMSI pode disparar alerta do Defender [RELATO] | T-A1..A4 | **Adotar opcional** (ligado se houver provedor) |
| Allowlist NSRL | NIST RDS v3 (trimestral, domínio público) [DOC] | GBs, SQLite | "Conhecido" ≠ "bom" | — | **Adiar** (v3) |

---

## 3. Arquitetura e resultado por motor

```
EnumeradorAlvos ─► Fila (Channel<Alvo>, limitada) ─► Trabalhador (N)
   └─ LeitorUnico: abre 1×, FileShare.ReadWrite|Delete, SequentialScan, buffer 1 MiB
        ├─ IncrementalHash SHA-256 ───────────► MotorHash (busca mmap) ─┐
        ├─ Aho-Corasick (estado contínuo) ────► MotorRegras ────────────┤
        ├─ Classificador por magia (MZ, OLE, ZIP, LNK, texto) ──────────┤
        │     └─ PE: RandomAccess p/ cabeçalhos/seções ► MotorHeuristica┤
        ├─ (script ≤ 2 MiB / payload decodificado) ─► MotorAmsi ────────┤
        └─ Ao final: MotorPermissao (WinVerifyTrust/catálogo) ──────────┴─► Agregador ─► ResultadoItem
```

Proposta de modelo, sem quebrar `IMotorVarredura`: o motor combinado `CataCarnica` implementa a interface e preenche `ResultadoItem.Motivo` com o resumo. Os detalhes vão num novo registro paralelo:

```csharp
public enum VereditoMotor { Detectado, Suspeito, SemAchado, Permitido, NaoAplicavel, Ignorado, Falha }
public sealed record AchadoMotor(string Motor, VereditoMotor Veredito, int Pontos,
    IReadOnlyList<string> Motivos, string? VersaoBase, DateTimeOffset? DataBase);
public sealed record ResultadoCombinado(string Caminho, string Sha256, long Tamanho,
    IReadOnlyList<AchadoMotor> PorMotor, EstadoItem Agregado);
```

Também propomos acrescentar `EstadoItem.Suspeito`, com rótulo "Suspeito (heurística)", em `Modelos.cs`. Sem ele, a heurística teria de ser forçada em `DeteccaoLocal` (seria desonesto) ou em `Inconclusivo` (seria vago).

Regras do agregador, na ordem:
1. `hash` Detectado e `permissao` Permitido (assinatura válida ou catálogo) → **Inconclusivo**: "hash consta em lista pública; arquivo tem assinatura válida de X; verifique revogações".
2. `hash`, `regras` com efeito `deteccao` ou `amsi` Detectado → **DeteccaoLocal**. O motivo cita a fonte, a data da base e o nome da regra ou provedor.
3. `heuristica` com ≥ 60 pontos e ≥ 2 famílias de motivo → **Suspeito**.
4. Qualquer motor obrigatório (`hash` se configurado, `regras`, `heuristica`) em `Falha` → **Falha** com o motor nomeado.
5. Leitura parcial (arquivo em uso, acesso negado no meio) → **Inconclusivo**.
6. Arquivo acima do limite → **Ignorado (tamanho)**; nuvem não baixada ou ponto de nova análise → **Ignorado** (regra já existente em `EnumeradorAlvos`).
7. Caso contrário → **SemDeteccaoLocal**. Pontuação de 35 a 59 aparece só nos detalhes como "atenção".

---

## 4. Motor `hash`: fontes, armazenamento e atualização

**MalwareBazaar.** A página de exportação lista CSV e TXT nas variantes recent (últimas 48 h, a cada 5 min) e full (todos os hashes, de hora em hora), além da CSCB [DOC]. Os URLs exatos ficam visíveis só com login. O exemplo público é `https://mb-api.abuse.ch/v2/files/exports/<AUTH-KEY>/recent.csv` [DOC]. Pontos de atenção:
- A chave vai no **caminho** do URL. O próprio changelog avisa que isso aparece em logs de proxy e navegador e prefere cabeçalho quando a ferramenta suportar (28/07/2026) [DOC]. Ação: nunca logar o URL; mascarar a chave como `****`; guardá-la protegida por DPAPI.
- Full: o servidor entrega até 4× o tamanho por conta por dia UTC. Downloads parciais contam. Acima disso a resposta é `429` com `Retry-After` até 00:00 UTC [DOC 12/11/2026]. Política do app: full manual com intervalo mínimo de 7 dias, recent no máximo 1× a cada 24 h, `429` vira o estado "Limite diário da fonte atingido".
- Termos: o acesso é para fins sem lucro, com limites de volume "razoavelmente esperados para uso não comercial". Usar os dados para treinar IA exige consentimento [DOC ToU]. O app é pessoal e não redistribui a base: cada usuário baixa a própria com a própria chave.
- Formato do TXT SHA-256: uma linha por hash, com comentários `#` [PENDENTE: confirmar com conta logada]. Se o full vier zipado, abrimos com `System.IO.Compression.ZipArchive` (BCL).

**Formato local `.ccb` (nosso):**

| offset | tamanho | campo |
|---|---|---|
| 0 | 4 | magia `CCH1` |
| 4 | 2 | versão do formato (1) |
| 6 | 1 | algoritmo (1 = SHA-256, 2 = SHA-1, 3 = MD5) |
| 7 | 1 | bytes por hash (32/20/16) |
| 8 | 8 | contagem `n` (int64 LE) |
| 16 | 8 | data da fonte (Unix s; `Last-Modified` ou o próprio arquivo) |
| 24 | 8 | data de importação local |
| 32 | 32 | SHA-256 do corpo (detecta corrupção local) |
| 64 | n×k | hashes ordenados por bytes (`SequenceCompareTo`), sem duplicatas |

O protótipo usa um cabeçalho reduzido de 16 bytes; a especificação final é a de 64 bytes acima. Há um arquivo por fonte e algoritmo (`mb-sha256.ccb`, `tf-sha256.ccb`, `usuario-sha256.ccb` para listas pessoais importadas). Para MD5/SHA-1 (só se uma fonte futura oferecer apenas isso), calculamos também esses hashes no mesmo laço de leitura, só quando existir base com esse algoritmo. Um acerto só por MD5 é rebaixado para **Inconclusivo**, por causa da colisão.

Por que não `HashSet<byte[]>`: 1 M entradas custariam ~100 B por objeto no heap gerenciado, mais tempo de carga. Com mmap, o SO pagina só o necessário e a abertura é instantânea. O `HashSet` fica para o delta recente em memória (< 10 mil entradas) antes do merge.

**Atualização incremental:**
1. Baixar para `%LocalAppData%\CataCarnica\bases\tmp\` com `HttpClient` (TLS validado pelo Windows, sem pinning, timeout de 10 min, User-Agent genérico `CataCarnica/2`).
2. Validar: `Content-Length` igual aos bytes recebidos; ZIP íntegro (CRC do próprio ZIP); cada linha não-comentário casa com `^[0-9a-f]{64}$`; rejeitar se > 1% de linhas inválidas. No full, rejeitar se a contagem cair > 20% em relação ao full anterior (proteção contra arquivo truncado ou página de erro).
3. Merge em streaming (base atual ordenada + novas ordenadas − revogadas) para `*.ccb.new`, gravar o SHA-256 do corpo, `Flush(true)`, `File.Move(overwrite:true)`, que é atômico no mesmo volume.
4. Revogações: consultar `/malwarebazaar/v1/revocations?since=<última>` (JSON, paginado por `after`) [DOC]. As retiradas podem ser revertidas sem sinal, então o full semanal ressincroniza [DOC]. Formato e autenticação do endpoint: [PENDENTE].
5. Mostrar ao usuário a fonte, a data da fonte, a data de importação e a contagem. Base com mais de 7 dias fica em "Desatualizada", reaproveitando `EstadoBase`.

Não há assinatura digital dos exports. A integridade em trânsito depende só de TLS mais as checagens de formato [DOC: nenhuma assinatura mencionada].

---

## 5. Motor `permissao`: Authenticode e catálogo

Fluxo por PE (e por `.ps1`/`.msi`/`.cab`, que também carregam Authenticode):
1. `WinVerifyTrust(INVALID_HANDLE_VALUE, WINTRUST_ACTION_GENERIC_VERIFY_V2, WTD_CHOICE_FILE)` com `dwUIChoice = WTD_UI_NONE`, `fdwRevocationChecks = WTD_REVOKE_NONE` e `dwProvFlags = WTD_REVOCATION_CHECK_NONE | WTD_CACHE_ONLY_URL_RETRIEVAL`. Sempre fechar com `WTD_STATEACTION_CLOSE` [DOC constantes].
2. Se o retorno for `TRUST_E_NOSIGNATURE` (0x800B0100) e o arquivo estiver em `%WINDIR%` ou `Program Files`: catálogo. Os passos são `CryptCATAdminAcquireContext2(DRIVER_ACTION_VERIFY, "SHA256")`, `CalcHashFromFileHandle2` e `EnumCatalogFromHash`. Se achar, `CryptCATCatalogInfoFromContext` dá o caminho do `.cat`, e `WinVerifyTrust` com `WTD_CHOICE_CATALOG`, `pcwszMemberTag` igual ao hash em hexadecimal maiúsculo e `hCatAdmin` preenchido. Se não achar com SHA256, repetir com `"SHA1"`, porque o padrão do Windows 8 era SHA1 e pode mudar [DOC]; a ordem é [PENDENTE no Win11].
3. Resultado: `Permitido (assinado por <CN do signatário>)`, `Permitido (catálogo do Windows)`, `Assinatura inválida` (por exemplo, 0x80096010 `TRUST_E_BAD_DIGEST`: soma +20 na heurística, porque arquivo assinado e adulterado é sinal forte), `Sem assinatura`, ou `Não confiável` (raiz desconhecida, 0x800B0109).
4. Extrair o thumbprint do signatário com `WTHelperProvDataFromStateData` e `WTHelperGetProvSignerFromChain`, ou mais simples via `X509Certificate.CreateFromSignedFile` (BCL), e comparar com a CSCB.

**Revogação, discussão.** Revogação online (`WTD_REVOKE_WHOLECHAIN` + `CHAIN_EXCLUDE_ROOT`) faz chamadas CRL/OCSP por arquivo. Em varredura em massa isso significa tráfego de rede, metadados enviados às CAs e travamentos de dezenas de segundos sem rede [RELATO comum; PENDENTE medir]. O cache-only usa apenas CRLs já em cache. Decisão: padrão sem revogação, com o rótulo "assinatura válida — revogação não verificada", e o botão "Verificar revogação agora" faz a chamada online só para aquele arquivo. Isso conversa com a política de dados do projeto (nada sai sem ação explícita).

---

## 6. Motor `heuristica`: parser e pontuação

**Parser PE nosso** (protótipo validado com PE sintético e PE truncado → `null` sem exceção [executado]):
- DOS (`MZ`, `e_lfanew` dentro do arquivo), assinatura `PE\0\0`, FileHeader (máquina, nº de seções ≤ 96, `SizeOfOptionalHeader`), OptionalHeader PE32/PE32+ (EP, ImageBase, diretórios de dados).
- Tabela de seções: nome, VA, VirtualSize, RawPtr, RawSize, características (`0x20000000` X, `0x80000000` W).
- Imports: diretório 1, com RVA→offset pelas seções; nomes por `IMAGE_IMPORT_BY_NAME`. Limites: 2 000 funções e 256 DLLs; laço com contador contra ciclos.
- TLS (diretório 9) com `AddressOfCallBacks ≠ 0`; recursos (diretório 2): só tipo, tamanho e magia `MZ` no início de RCDATA; assinatura (diretório 4, offset de arquivo); overlay = tamanho − max(RawPtr+RawSize, fim do diretório de assinatura).
- Toda leitura é por `ReadOnlySpan<byte>` com checagem de limites. Arquivo malformado vira motivo "PE malformado" (+10), nunca exceção.

**Tabela de pontuação (v1, ajustável por arquivo `heuristica.json` versionado):**

| id | família | condição | pts |
|---|---|---|---|
| PE01 | empacotamento | seção executável com entropia ≥ 7,2 e RawSize ≥ 4 KiB | 20 |
| PE02 | empacotamento | nome de seção de packer: `UPX0/1/2`, `.aspack`, `.adata`, `.themida`, `.vmp0/1`, `.enigma1/2`, `.petite`, `MPRESS1/2`, `.nsp0/1` | 15 |
| PE03 | estrutura | seção W+X (RWX) | 20 |
| PE04 | estrutura | EP fora de qualquer seção ou em seção não executável | 25 |
| PE05 | estrutura | EP na última seção, que não é `.text`/`CODE` | 10 |
| PE06 | estrutura | ≤ 4 imports e inclui `LoadLibrary*` + `GetProcAddress` | 15 |
| PE07 | injeção | `VirtualAllocEx` + `WriteProcessMemory` + (`CreateRemoteThread`\|`NtCreateThreadEx`\|`QueueUserAPC`) | 25 |
| PE08 | espionagem | `SetWindowsHookExA/W` + (`GetAsyncKeyState`\|`GetKeyState`\|`GetKeyboardState`) | 15 |
| PE09 | cifragem | (`CryptEncrypt`\|`BCryptEncrypt`) + `FindFirstFile*`/`FindNextFile*` + (`MoveFileEx*`\|`DeleteFile*`) | 10 |
| PE10 | estrutura | TLS callbacks presentes | 5 |
| PE11 | empacotamento | overlay > 50% do arquivo e entropia ≥ 7,5 | 10 |
| PE12 | embutido | recurso RCDATA ≥ 32 KiB começando com `MZ` | 15 |
| PE13 | engano | extensão dupla (`*.pdf.exe`, `*.docx.scr`, `*.jpg.com`), U+202E (RLO) no nome ou ≥ 5 espaços antes da extensão | 30 |
| PE14 | contexto | sem assinatura em Downloads/Desktop/`%TEMP%`/`AppData\Roaming` | 5 |
| PE15 | estrutura | assinatura presente, mas `TRUST_E_BAD_DIGEST` | 20 |
| SC01 | download-exec | (`IEX`\|`Invoke-Expression`) + (`DownloadString`\|`DownloadFile`\|`Invoke-WebRequest`\|`iwr `\|`Net.WebClient`) | 35 |
| SC02 | ofuscação | `-enc`/`-EncodedCommand`/`-e ` seguido de base64 ≥ 200 caracteres | 25 |
| SC03 | carga-mem | `FromBase64String` + (`Reflection.Assembly]::Load`\|`IEX`) | 30 |
| SC04 | evasão | (`-w hidden`\|`-WindowStyle Hidden`) + (`-nop`\|`-ExecutionPolicy Bypass`\|`-ep bypass`) | 15 |
| SC05 | download-exec | VBS/JS: `WScript.Shell` `.Run` + (`MSXML2.XMLHTTP`\|`WinHttp.WinHttpRequest`) + `ADODB.Stream` `SaveToFile` | 35 |
| SC06 | download-exec | BAT/CMD: `certutil` `-urlcache`, `bitsadmin /transfer`, `mshta http` ou `powershell` + URL | 30 |
| SC07 | download-exec | HTA: `<script` + `ActiveXObject("WScript.Shell")` | 25 |
| SC08 | ofuscação | > 30 `` ` ``/`^`/`+"` por KiB ou blob base64 ≥ 1 KiB | 10 |
| LN01 | download-exec | LNK cujo alvo é `powershell`/`cmd`/`mshta`/`wscript`/`cscript`/`rundll32` e cujos argumentos contêm `-enc`, `IEX`, `http` ou `FromBase64` | 35 |
| LN02 | engano | LNK com `IconLocation` de documento (`.pdf`/`.docx`/`shell32,-…`) e alvo de shell | 15 |
| LN03 | ofuscação | argumentos do LNK com > 260 caracteres ou espaços de preenchimento | 10 |
| OF01 | macro | `vbaProject.bin` (OOXML) ou storage `VBA` (OLE) presente | 10 |
| OF02 | macro-exec | `AutoOpen`/`Auto_Open`/`Document_Open`/`Workbook_Open`/`AutoExec` + (`Shell`\|`WScript.Shell`\|`URLDownloadToFile`\|`powershell`\|`CreateObject("MSXML2`) | 35 |

Notas: casamento sem distinção de maiúsculas, com normalização prévia (remover `` ` ``, `^` e `"+"` simples) antes de SC01–SC07. O código VBA está comprimido (MS-OVBA, revisão 15.0 de 19/05/2026 [DOC]). Escrevemos um descompressor e um leitor CFB (MS-CFB), ambos nossos. A licença das Open Specifications permite implementar; a cobertura por patente fica como [PENDENTE leitura da Open Specifications Promise].

**Limiares e redutores:**
- Soma por família, com teto de 40 por família (evita que 3 sinais de empacotamento sozinhos virem "Suspeito").
- **≥ 60 pontos e ≥ 2 famílias → "Suspeito (heurística)"**; de 35 a 59 → "atenção" só nos detalhes; < 35 → nada.
- Authenticode válido: pontuação × 0,4, com teto de 40. Catálogo do Windows: heurística nem roda. Certificado na CSCB: +40 e sem redutor.
- Instalador reconhecido (marcadores próprios: `Nullsoft.NSIS` no manifesto, `Inno Setup Setup Data` no overlay, tabela MSI): zera PE01, PE11 e PE12. UPX sozinho (PE02 + PE01) dá no máximo 35, abaixo do limiar.
- Exceções do usuário por SHA-256 (não por caminho), com data e motivo, e reversíveis.
- Cada motivo é exibido em linguagem simples: "Importa funções usadas para escrever na memória de outro processo (VirtualAllocEx, WriteProcessMemory, CreateRemoteThread). Depuradores e anti-cheats também fazem isso."

**Taxa de falsos positivos:** sem corpus rotulado não há número honesto. Plano: rodar em modo "somente medir" sobre `Program Files`, `Program Files (x86)`, `%LOCALAPPDATA%\Programs` e a pasta de jogos do usuário (são benignos presumidos e não são baixados). Contar quantos PEs não assinados passam de 35 e de 60. Meta da v2: < 0,5% dos PEs não assinados acima de 60 [PENDENTE]. Os FPs esperados são proteções de jogos (Themida/VMProtect: PE01+PE02+PE03 = 55 → só "atenção", salvo se houver uma terceira família), ferramentas de sistema (Process Hacker: PE07) e scripts de administração (SC01/SC04).

---

## 7. Motor `regras`: formato `cc-regras/1`

```json
{
  "formato": "cc-regras/1",
  "versao": "2026.11.26.1",
  "autor": "CataCarniça",
  "regras": [
    {
      "id": "CC.Teste.EICAR",
      "descricao": "Arquivo de teste antivírus EICAR (não é malware)",
      "efeito": "deteccao", "rotulo": "Teste EICAR",
      "tamanho": { "min": 68, "max": 128 },
      "prefixoHash": { "bytes": 68, "sha256": "275a021bbfb6489e54d471899f7db9d1663fc695ec2fe2a2c4538aabf651fd0f" },
      "sufixoPermitido": "whitespace-eicar"
    },
    {
      "id": "CC.Script.DownloadExec.PS",
      "descricao": "PowerShell que baixa e executa texto remoto",
      "efeito": "pontos", "pontos": 35, "familia": "download-exec",
      "alvo": ["ps1", "psm1", "txt", "lnk-args", "decodificado"],
      "tamanho": { "max": 2097152 },
      "strings": [
        { "id": "a", "texto": "downloadstring", "nocase": true, "wide": true },
        { "id": "b", "texto": "invoke-expression", "nocase": true },
        { "id": "c", "texto": "iex", "nocase": true, "palavra": true }
      ],
      "condicao": { "tipo": "all", "de": ["a", { "tipo": "any", "de": ["b", "c"] }] }
    },
    {
      "id": "CC.Exemplo.Hex",
      "efeito": "pontos", "pontos": 10, "familia": "estrutura",
      "strings": [ { "id": "h", "hex": "4D 5A ?? ?? 03 00", "offset": { "max": 0 } } ],
      "condicao": { "tipo": "any", "de": ["h"] }
    }
  ]
}
```

Especificação:
- `strings[].texto` (UTF-8 → bytes) com `nocase` (dobra ASCII A–Z), `wide` (gera também a variante UTF-16LE) e `palavra` (exige não-alfanumérico nas bordas). `hex` aceita pares hexadecimais e `??` (byte qualquer). Sem regex na v2: o desempenho fica previsível.
- Todo padrão precisa de uma **âncora literal ≥ 3 bytes**. O carregador recusa regras sem âncora. O Aho-Corasick casa a âncora mais longa e o verificador confere o padrão completo no offset (com os curingas).
- `condicao`: `all`, `any` ou `{"tipo":"n","n":2,"de":[...]}`, aninháveis, com profundidade ≤ 4. `offset.min/max` restringe a posição; `tamanho.min/max` restringe o arquivo.
- `efeito`: `deteccao` (só regras exatas como o EICAR, ou hashes) ou `pontos` (vai para a heurística, com família). Regras genéricas **nunca** detectam sozinhas.
- `prefixoHash`: SHA-256 dos primeiros N bytes, mais o sufixo permitido. Para o EICAR o sufixo é espaço, TAB, LF, CR ou CTRL-Z, com total ≤ 128 [DOC eicar.org]. Isso evita guardar o literal EICAR no arquivo de regras, que poderia ser sinalizado por outros antivírus.
- Implementação: autômato com tabela plana `int[estados*256]` (o protótipo usa `List<int[]>`). Há dois autômatos (sensível e dobrado), e o estado persiste entre blocos de leitura. O protótipo detecta padrões que cruzam fronteiras de blocos de 7 bytes [executado].
- Pacote de regras: `regras.json` versionado no repositório, compilado para um cache binário na primeira carga. Atualização só por versão do app (sem download de regras de terceiros). Não copiamos regras YARA, Sigma ou ClamAV de terceiros; todas as regras iniciais saem das tabelas da seção 6.
- Risco: um arquivo de regras com strings como `DownloadString` + `IEX` pode ser sinalizado pelo Defender [PENDENTE]. Mitigação: guardar os textos em `hex` no JSON distribuído e testar o pacote com `MpCmdRun -Scan -ScanType 3`.

---

## 8. Motor `amsi`

- Ciclo: `AmsiInitialize("CataCarnica", out ctx)` uma vez por processo; `AmsiOpenSession` por tarefa de varredura; `AmsiScanBuffer(ctx, buf, len, contentName=caminho, session, out r)`; `AmsiCloseSession`; `AmsiUninitialize` no encerramento. Requisito mínimo: Windows 10 desktop [DOC].
- Interpretação: `S_OK` e `r >= 32768` → Detectado ("AMSI: provedor do Windows sinalizou"). `0x4000 ≤ r ≤ 0x4FFF` → "Bloqueado por política do administrador" (Inconclusivo). `r` em 0/1 → SemAchado (0 = conhecido bom, 1 = não detectado, pode mudar [DOC]). Valores entre 2 e 32767 são estimativa de risco do provedor → apenas mostrar nos detalhes. `HRESULT ≠ S_OK` → `Falha` do motor, com o código.
- `AmsiResultIsMalware` é **macro** em `amsi.h` (página atualizada em 19/11/2025) [DOC], por isso não existe exportação e usamos `r >= 32768`.
- Sem provedor ou com Defender desligado: a documentação não diz o retorno [PENDENTE]. Há relatos de `HRESULT 0x80070015` (dispositivo não pronto) com a proteção em tempo real desligada, e de `S_OK`/não detectado sem provedor [RELATO]. Como "não detectado" é indistinguível de "ninguém olhou", o app lê `HKLM\SOFTWARE\Microsoft\AMSI\Providers` (somente leitura) e o estado do Defender via WMI (frente A). Se não houver provedor, o motor aparece como "Indisponível", não como "sem achado".
- Autoteste: escanear o EICAR **em memória** só quando o usuário clicar em "Testar AMSI". Isso gera alerta ou registro no histórico do Defender [RELATO: AMSITrigger usa um gatilho conhecido justamente para isso], e o app avisa antes.
- Limites: a documentação não fixa tamanho máximo [DOC: omissão]. Política nossa: só scripts (`.ps1 .psm1 .vbs .js .jse .wsf .hta .bat .cmd`), payloads decodificados (argumento `-enc` de LNK/script, código VBA descomprimido), ≤ 2 MiB por chamada, com o texto inteiro (sem fatiar, para não perder contexto). PE não vai para o AMSI.
- Privacidade: o provedor pode enviar conteúdo para a nuvem dele (Defender MAPS) [PENDENTE confirmar]. Por isso o motor AMSI fica **desligado por padrão** e tem explicação na tela de configuração.

---

## 9. Assinaturas P/Invoke (compiladas em `net10.0-windows`, 0 erros)

```csharp
// amsi.dll
[LibraryImport("amsi.dll", StringMarshalling = StringMarshalling.Utf16)]
static partial int AmsiInitialize(string appName, out IntPtr amsiContext);
[LibraryImport("amsi.dll")] static partial void AmsiUninitialize(IntPtr amsiContext);
[LibraryImport("amsi.dll")] static partial int AmsiOpenSession(IntPtr amsiContext, out IntPtr session);
[LibraryImport("amsi.dll")] static partial void AmsiCloseSession(IntPtr amsiContext, IntPtr session);
[LibraryImport("amsi.dll", StringMarshalling = StringMarshalling.Utf16)]
static unsafe partial int AmsiScanBuffer(IntPtr ctx, byte* buffer, uint length, string contentName, IntPtr session, out int result);
static bool AmsiResultIsMalware(int r) => r >= 32768;   // macro em amsi.h

// wintrust.dll
[StructLayout(LayoutKind.Sequential)] struct WINTRUST_FILE_INFO { public uint cbStruct; public IntPtr pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }
[StructLayout(LayoutKind.Sequential)] struct WINTRUST_CATALOG_INFO { public uint cbStruct, dwCatalogVersion; public IntPtr pcwszCatalogFilePath, pcwszMemberTag,
    pcwszMemberFilePath, hMemberFile, pbCalculatedFileHash; public uint cbCalculatedFileHash; public IntPtr pcCatalogContext, hCatAdmin; }
[StructLayout(LayoutKind.Sequential)] struct WINTRUST_DATA { public uint cbStruct; public IntPtr pPolicyCallbackData, pSIPClientData; public uint dwUIChoice,
    fdwRevocationChecks, dwUnionChoice; public IntPtr pInfo; public uint dwStateAction; public IntPtr hWVTStateData, pwszURLReference;
    public uint dwProvFlags, dwUIContext; public IntPtr pSignatureSettings; }
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct CATALOG_INFO { public uint cbStruct; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string wszCatalogFile; }
// GUIDs: WINTRUST_ACTION_GENERIC_VERIFY_V2 = 00AAC56B-CD44-11d0-8CC2-00C04FC295EE ; DRIVER_ACTION_VERIFY = F750E6C3-38EE-11d1-85E5-00C04FC295EE
// WTD_UI_NONE=2, WTD_REVOKE_NONE=0, WTD_REVOKE_WHOLECHAIN=1, WTD_CHOICE_FILE=1, WTD_CHOICE_CATALOG=2, WTD_STATEACTION_VERIFY=1, WTD_STATEACTION_CLOSE=2,
// WTD_REVOCATION_CHECK_NONE=0x10, WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT=0x80, WTD_CACHE_ONLY_URL_RETRIEVAL=0x1000 [DOC]
[LibraryImport("wintrust.dll")] static partial int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);
[LibraryImport("wintrust.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)]
static partial bool CryptCATAdminAcquireContext2(out IntPtr phCatAdmin, ref Guid pgSubsystem, string pwszHashAlgorithm, IntPtr pStrongHashPolicy, uint dwFlags);
[LibraryImport("wintrust.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
static unsafe partial bool CryptCATAdminCalcHashFromFileHandle2(IntPtr hCatAdmin, SafeFileHandle hFile, ref uint pcbHash, byte* pbHash, uint dwFlags);
[LibraryImport("wintrust.dll", SetLastError = true)]
static unsafe partial IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr hCatAdmin, byte* pbHash, uint cbHash, uint dwFlags, ref IntPtr phPrevCatInfo);
[DllImport("wintrust.dll", SetLastError = true, CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)]
static extern bool CryptCATCatalogInfoFromContext(IntPtr hCatInfo, ref CATALOG_INFO psCatInfo, uint dwFlags);
[LibraryImport("wintrust.dll")] [return: MarshalAs(UnmanagedType.Bool)] static partial bool CryptCATAdminReleaseCatalogContext(IntPtr hCatAdmin, IntPtr hCatInfo, uint dwFlags);
[LibraryImport("wintrust.dll")] [return: MarshalAs(UnmanagedType.Bool)] static partial bool CryptCATAdminReleaseContext(IntPtr hCatAdmin, uint dwFlags);

// crypt32.dll (DPAPI, evita o pacote NuGet System.Security.Cryptography.ProtectedData)
[StructLayout(LayoutKind.Sequential)] struct DATA_BLOB { public uint cbData; public IntPtr pbData; }
[LibraryImport("crypt32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
static partial bool CryptProtectData(ref DATA_BLOB pDataIn, IntPtr szDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, uint dwFlags, out DATA_BLOB pDataOut);
[LibraryImport("crypt32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
static partial bool CryptUnprotectData(ref DATA_BLOB pDataIn, IntPtr ppszDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, uint dwFlags, out DATA_BLOB pDataOut);
// liberar pDataOut.pbData com LocalFree; dwFlags = CRYPTPROTECT_UI_FORBIDDEN (0x1)
```

Observação: a página de `CryptCATAdminAcquireContext2`/`CalcHashFromFileHandle2` diz que não há biblioteca de importação, mas a tabela de requisitos lista `Wintrust.lib` [DOC, contraditório]. `DllImport`/`LibraryImport` resolve por `GetProcAddress` em tempo de execução, então o efeito prático é nulo [PENDENTE: confirmar a exportação no Win11 com `dumpbin /exports`].

---

## 10. Monitoramento enquanto o app está aberto

- Um `FileSystemWatcher` por pasta: Downloads e Desktop (sem subpastas por padrão) e pastas escolhidas (com subpastas opcionais). `NotifyFilter = FileName | LastWrite | Size`; `InternalBufferSize = 65536` (padrão de 8 KiB, mínimo de 4 KiB, máximo de 64 KiB, memória não paginada [DOC]).
- Estouro (`Error` com `InternalBufferOverflowException`): agendar uma revarredura da pasta, limitada a arquivos com `LastWriteTimeUtc` > último evento processado.
- Eventos vão para um `Channel<string>` limitado (1 000, `DropOldest` + marcação de "revarrer pasta"). Debounce de 2 s por caminho; `Renamed` substitui o caminho antigo.
- Ignorar nomes temporários: `*.crdownload`, `*.part`, `*.partial`, `*.download`, `*.tmp`, `~$*`. O arquivo final chega por `Renamed`.
- "Terminou de gravar": **não usar abertura exclusiva**. `FileShare.None` falharia com o navegador ainda gravando e, pior, poderia fazer o *navegador* falhar se pegássemos o lock primeiro. Usamos tamanho e `LastWriteTime` estáveis em 2 leituras espaçadas por backoff 0,5 → 1 → 2 → 4 → 8 s, até 60 s; depois disso → Inconclusivo "arquivo ainda em uso". A leitura sempre usa `FileShare.ReadWrite | FileShare.Delete`.
- CPU: 1 trabalhador dedicado com `ThreadPriority.BelowNormal`. Opcionalmente, dica de E/S baixa via `SetFileInformationByHandle(FileIoPriorityHintInfo)` [PENDENTE]. Pausa automática com bateria abaixo de 20% [PENDENTE].
- Aviso: por padrão, faixa na janela e item no histórico. Opcionalmente, ícone na bandeja com balão via `Shell_NotifyIcon` (P/Invoke) ou `NotifyIcon` do Windows Desktop. No Win11 o balão aparece como notificação [RELATO; PENDENTE]. Não usamos pacotes de toast de terceiros. Fechar a janela encerra o monitoramento, e isso é dito na UI ("O monitoramento para quando você fecha o CataCarniça").

---

## 11. Quarentena por ação do usuário

Layout: `%LocalAppData%\CataCarnica\quarentena\` com ACL só do usuário. Dentro, `chave.dpapi` e uma pasta `<guid>\` por item, com `dados.ccq` e `meta.json`.
- Chave: 32 bytes aleatórios (`RandomNumberGenerator`), protegidos com `CryptProtectData` no escopo do usuário atual, gerados na primeira quarentena.
- `dados.ccq`: cabeçalho `CCQ1` + blocos de 1 MiB cifrados com `AesGcm` (BCL; o protótipo compila). Nonce de 12 bytes = 4 aleatórios + contador de 8 bytes. AAD = guid + índice do bloco + flag de último bloco, o que impede truncar e reordenar. A tag tem 16 bytes.
- `meta.json`: caminho original, nome, tamanho, SHA-256 original, data, motor e motivo, SDDL (`FileSystemAclExtensions.GetAccessControl(...).GetSecurityDescriptorSddlForm(AccessControlSections.Access)`), atributos e conteúdo do ADS `Zone.Identifier` (Mark of the Web), para restaurar o arquivo como "veio da internet".
- Mover: (1) abrir a origem com `FileShare.Read` (falha → "em uso: feche o programa e tente de novo"; nunca matar processo); (2) cifrar em streaming para `.tmp` calculando o SHA-256; (3) conferir com o hash da detecção (divergência → abortar, porque o arquivo mudou); (4) `Flush(true)` e renomear; (5) apagar o original. Se o passo 5 falhar, a quarentena fica e a UI diz "cópia cifrada criada; o original não pôde ser removido".
- Restaurar: decifrar para um temporário **na pasta de destino**, conferir o SHA-256, reaplicar o ADS de zona e tentar reaplicar o SDDL (falha → aviso, sem abortar). Se já existir arquivo com o mesmo nome, usar `nome (restaurado).ext`. Exige confirmação com o motivo da detecção visível.
- Excluir: confirmação dupla; apagar `dados.ccq` e `meta.json`. O conteúdo já está cifrado, então não há necessidade de sobrescrever.
- Riscos: perda da chave DPAPI (perfil recriado, senha redefinida por administrador) torna os itens irrecuperáveis, e isso é documentado. Arquivos em `Program Files` exigem elevação: o app não eleva e só orienta. Antivírus comerciais podem detectar e remover o original antes de nós. Arquivos com hardlinks ou dentro de OneDrive (placeholder) ficam fora da quarentena na v2.

---

## 12. Desempenho

- Leitura única por arquivo (`FileOptions.SequentialScan`, buffer de 1 MiB). Cada bloco alimenta o SHA-256 (`IncrementalHash`), o Aho-Corasick e o histograma de bytes. Para PE, `RandomAccess.Read` busca os cabeçalhos e as seções na mesma `SafeFileHandle`.
- Protótipo no contêiner: SHA-256 de 64 MiB em 58 ms e Aho-Corasick com 10 padrões em 237 ms (~270 MiB/s) [executado; hardware do contêiner, PENDENTE no Windows].
- Limites: conteúdo (regras, heurística, AMSI) ≤ 64 MiB; hash ≤ 512 MiB; acima disso, `Ignorado (tamanho)`. Os limites são configuráveis e o estado por motor deixa claro que "hash verificado, conteúdo não".
- Paralelismo: `clamp(núcleos/2, 1, 4)` em SSD e 1 em HDD (detecção via `IOCTL_STORAGE_QUERY_PROPERTY` seek penalty [PENDENTE]).
- Tipos por **magia**, não por extensão: `MZ` (PE), `D0 CF 11 E0` (OLE), `PK\x03\x04` (ZIP → só OOXML; outros ZIPs: hash + regras, sem descompactar na v2), `4C 00 00 00` + CLSID (LNK). Texto (scripts) por extensão + heurística de UTF-8/UTF-16 válido.
- Cache por (caminho, tamanho, `LastWriteTime`, versão das bases) → reusa o resultado em varreduras repetidas.

---

## 13. Mensagens honestas (textos da UI)

- Cabeçalho do resultado: "Verificação local do CataCarniça. Compara com listas públicas de malware conhecido baixadas em <data>, regras próprias e sinais heurísticos. **Não é um antivírus comercial.**"
- "Sem detecção local" ≠ "limpo". O tooltip diz: "Nenhum dos motores locais encontrou algo. Malware novo, empacotado ou que só age na memória pode passar."
- Limitações permanentes: sem nuvem/reputação em tempo real; sem emulação ou sandbox; sem desempacotar UPX/instaladores/ZIP; sem proteção residente (fechou o app, parou); sem varredura de memória ou de boot; sem remoção automática.
- "Suspeito (heurística)": "Este arquivo tem características comuns em malware, mas também em programas legítimos (motivos abaixo). Isso não confirma infecção. Para uma segunda opinião, use o Microsoft Defender (botão) ou envie o *hash* (não o arquivo) para consulta manual."
- Como reportar: um botão copia um relatório de texto (hash, motores, motivos, versões das bases, sem caminho completo nem nome de usuário) para o usuário enviar onde quiser. Falso positivo de hash → link da página do hash no MalwareBazaar; falso positivo de regra nossa → issue no repositório do projeto.

---

## 14. Plano de testes (somente fixtures benignas)

Todas as fixtures são geradas por código de teste em tempo de execução, na pasta temporária do teste. O EICAR é montado em memória a partir de duas metades e só é gravado em disco no teste manual T-R1m.

| id | o quê | fixture | esperado |
|---|---|---|---|
| T-H1 | busca na base | `.ccb` com 100 mil hashes aleatórios + SHA-256 de "arquivo benigno sintético" | acerto = Detectado; outro = SemAchado (protótipo OK) |
| T-H2 | merge incremental | base A + recent B + revogação C | ordenada, sem duplicatas, sem C, SHA-256 do corpo válido |
| T-H3 | download corrompido | TXT truncado, HTML de erro, 50% de linhas inválidas, `Content-Length` divergente | rejeitado, base anterior preservada |
| T-H4 | conflito | hash do `notepad.exe` local injetado numa base de teste | Inconclusivo (conflito), não DeteccaoLocal |
| T-P1..P3 | Authenticode | `notepad.exe`, um `.exe` assinado de Program Files, cópia com 1 byte alterado na overlay de assinatura | Permitido / Permitido / assinatura inválida (+20) [PENDENTE Windows] |
| T-P4 | catálogo | `C:\Windows\System32\kernel32.dll` | Permitido (catálogo) via SHA256 ou SHA1 [PENDENTE] |
| T-P5 | CSCB | CSCB sintética com o thumbprint do signatário do T-P2 | sem redutor + 40 pts, com motivo explícito |
| T-E1 | PE sintético | `.text` + `UPX0` RWX com EP em `UPX0` | 15 + teto(20+25 → 40) = 55 → só "atenção"; variante com bytes aleatórios em `UPX0` (+PE01) = 75 → Suspeito (protótipo detecta RWX e EP) |
| T-E2 | PE truncado/malformado | `e_lfanew` fora do arquivo, 500 seções, imports cíclicos | sem exceção; motivo "PE malformado" |
| T-E3 | imports | PE sintético com tabela de imports gerada (só nomes; o código não executa nada) | PE07 = 25 |
| T-E4 | extensão dupla | `fatura.pdf.exe` = PE mínimo sem código, e nome com U+202E | PE13 |
| T-E5 | redutor | mesmo PE de T-E1 com assinatura de teste (certificado autoassinado instalado só na máquina de teste) | ≤ 40 → sem Suspeito |
| T-E6 | entropia | seções com bytes aleatórios vs. zeros vs. texto | 7,997 / 0,000 / 2,855 (protótipo) |
| T-E7 | instalador | overlay sintético com marcador `Inno Setup Setup Data` | PE11 zerado |
| T-E8 | FP real | modo "medir" em Program Files | taxa registrada [PENDENTE] |
| T-S1..S6 | scripts | `.ps1`/`.vbs`/`.bat`/`.hta` textuais com os padrões das regras, apontando para `http://exemplo.invalid/` (domínio reservado, nunca executados) | SC01–SC07 conforme a tabela |
| T-L1 | LNK | `.lnk` gerado por código (MS-SHLLINK) com alvo `powershell.exe` e argumentos `-enc <base64 de "Write-Output oi">` | LN01; o payload decodificado passa por regras e AMSI |
| T-O1..O2 | Office | `.docm` gerado com `vbaProject.bin` contendo `Sub AutoOpen(): MsgBox "oi"` e uma variante com `Shell "calc"` | OF01 = 10 / OF01+OF02 = 45 (abaixo do limiar sozinho) |
| T-R1 | EICAR em memória | buffer de 68 bytes; + sufixo `\r\n`; + 61 bytes extras (> 128) | Detectado / Detectado / SemAchado |
| T-R1m | EICAR manual | o usuário grava `eicar.com` por um botão de teste | Detectado; o Defender também pode agir (avisar) |
| T-R2 | fronteira de bloco | padrão cruzando blocos de 7 bytes e de 1 MiB | encontrado (protótipo OK) |
| T-R3 | regra inválida | sem âncora ≥ 3 bytes, hex ímpar, condição com id inexistente | carregador recusa com mensagem |
| T-A1..A4 | AMSI | texto benigno; EICAR em memória (com aviso); AMSI indisponível (simulado com `Initialize` falhando); HRESULT ≠ 0 | SemAchado / Detectado / Indisponível / Falha [PENDENTE Windows] |
| T-M1..M3 | monitor | gravar 100 MB em 1 MB/s; criar `x.crdownload` → renomear; 5 000 arquivos em 1 s | escaneia após estabilizar; 1 varredura; estouro → revarredura |
| T-Q1..Q4 | quarentena | arquivo benigno com ADS de zona; arquivo aberto por outro processo; restaurar com nome existente; chave DPAPI ausente | ida e volta com mesmo SHA-256 e zona; "em uso"; `(restaurado)`; erro claro |

---

## 15. Riscos

1. **Termos de uso mudam:** os ToU da abuse.ch estão em "Last Updated 21/10/2026" [DOC]. Reler a cada versão do app; a chave e a responsabilidade são do usuário.
2. **Cobertura baixa por natureza:** listas de hash só pegam amostras idênticas já vistas. A UI deixa claro que "sem detecção" não significa "seguro".
3. **Falsos positivos heurísticos** com jogos protegidos, ferramentas de sistema e scripts de administração. Mitigações: limiar com 2 famílias, redutor de assinatura e exceções por hash.
4. **Nosso arquivo de regras ou nossos testes detectados por outro AV:** EICAR por hash de prefixo, strings em hex, fixtures geradas em tempo de execução [PENDENTE testar com Defender].
5. **Parsers como superfície de ataque:** um arquivo malicioso pode mirar *nosso* parser. Mitigações: código gerenciado, `Span` com limites, contadores contra laços, tempo máximo por arquivo (2 s → Inconclusivo) e fuzzing com entradas aleatórias em CI.
6. **AMSI ambíguo** sem provedor: tratado como Indisponível. O alerta do Defender no autoteste fica avisado.
7. **Revogação não verificada** por padrão: um certificado revogado ainda reduz a pontuação. A CSCB e o botão de verificação online cobrem parte disso.
8. **Quarentena:** perda da chave DPAPI, arquivo em uso, falta de permissão; nunca forçar.
9. **Vazamento da Auth-Key** via URL em logs: mascarar e preferir cabeçalho quando disponível [DOC].
10. **Expectativa do usuário:** chamar de "antivírus" pode passar segurança falsa. Nome sugerido na UI: "Verificação local (motores próprios)".

---

## 16. Fontes (consultadas em 26/11/2026)

- MalwareBazaar — Export (CSV/TXT recent/full, CSCB, Auth-Key): https://bazaar.abuse.ch/export/ — [DOC]
- abuse.ch — Terms of Use (vigência 04/11/2025, atualização 21/10/2026): https://abuse.ch/terms-of-use/ — [DOC]
- abuse.ch — Website Terms & Conditions: https://abuse.ch/terms-and-conditions/ — [DOC]
- MalwareBazaar — FAQ (uso comercial, lotes): https://bazaar.abuse.ch/faq/ — [DOC]
- abuse.ch API docs — Changelog (revocations 07/08/2026, chave no caminho 28–29/07/2026, limite 4× do full 12/11/2026): https://abusech-docs.spamhaus.com/changelog — [DOC]; datas lidas como DD/MM/AAAA [PENDENTE: confirmar o formato]
- abuse.ch — Community First (autenticação obrigatória desde 30/06/2025): https://abuse.ch/blog/community-first/ — [DOC]
- ThreatFox — Export (SHA256/MD5 recent/full zip): https://threatfox-api.abuse.ch/export — [DOC]; FAQ (CC0, anterior aos ToU): https://threatfox-api.abuse.ch/faq — [DOC, conflita com os ToU]
- VirusShare — Hashes (MD5, 512 listas): https://virusshare.com/hashes — [DOC]; acesso por convite: https://echo.archivarix.net/pt/archive/virusshare — [RELATO]
- NIST NSRL — Download (RDS 2026.06.1): https://www.nist.gov/itl/csd/secure-systems-and-applications/national-software-reference-library-nsrl/nsrl-download-0 — [DOC]; domínio público: https://www.nist.gov/itl/csd/secure-systems-and-applications/national-software-reference-library-nsrl/subscribe-0 — [DOC]
- AmsiScanBuffer (atualizada em 22/02/2024): https://learn.microsoft.com/en-us/windows/win32/api/amsi/nf-amsi-amsiscanbuffer — [DOC]
- AMSI_RESULT (atualizada em 22/02/2024): https://learn.microsoft.com/en-us/windows/win32/api/amsi/ne-amsi-amsi_result — [DOC]
- AmsiResultIsMalware, macro (atualizada em 19/11/2025): https://learn.microsoft.com/en-us/windows/win32/api/amsi/nf-amsi-amsiresultismalware — [DOC]
- AMSI dev audience (registro de provedores): https://learn.microsoft.com/en-us/windows/win32/amsi/dev-audience — [DOC]
- AMSITrigger issue #4 (gatilho gera alerta do Defender): https://github.com/RythmStick/AMSITrigger/issues/4 — [RELATO]
- WINTRUST_DATA (atualizada em 20/11/2024): https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_data — [DOC]
- WINTRUST_CATALOG_INFO (atualizada em 22/02/2024): https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_catalog_info — [DOC]
- CryptCATAdminCalcHashFromFileHandle2: https://learn.microsoft.com/en-us/windows/win32/api/mscat/nf-mscat-cryptcatadmincalchashfromfilehandle2 — [DOC]
- CryptCATAdminAcquireContext2: https://learn.microsoft.com/en-us/windows/win32/api/mscat/nf-mscat-cryptcatadminacquirecontext2 — [DOC]
- FileSystemWatcher.InternalBufferSize (.NET 10, atualizada em 01/07/2026): https://learn.microsoft.com/en-us/dotnet/api/system.io.filesystemwatcher.internalbuffersize?view=net-10.0 — [DOC]
- ProtectedData/DPAPI: https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata?view=net-10.0 — [DOC]
- MS-OVBA (rev. 15.0, 19/05/2026): https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-ovba/575462ba-bf67-4190-9fac-c275523c75fc — [DOC]
- EICAR — arquivo de teste (68 bytes, ≤ 128, espaços permitidos): https://www.eicar.org/download-anti-malware-testfile/ — [DOC]
