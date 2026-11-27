# Frente B — Reputação e privacidade (Fase 0)

Projeto: CataCarniça — app desktop pessoal, Windows 11 x64, C# .NET 10 LTS + WPF, local, sob demanda, conta comum.
Data da pesquisa: 26/11/2026. Nenhuma chave de API foi usada e nenhuma chamada real às APIs foi feita.

Legenda de evidência:
- **[DOC]**: confirmado na documentação oficial (URL e data/versão na seção 6).
- **[RELATO]**: issue, fórum, blog de terceiro ou snippet de busca não confirmado na página oficial.
- **[PENDENTE]**: não confirmado; precisa de teste ou leitura adicional.
- **[TEC]**: conhecimento técnico de .NET/Win32 não relido nesta sessão; confirmar na Fase 1.

---

## 1. Resumo das decisões recomendadas

1. **Provedor 1: VirusTotal API v3 (Public API)**, só `GET /api/v3/files/{sha256}`. Nunca chamar upload (`POST /files`), rescan (`/analyse`) nem URL scan. Cada usuário usa a própria chave (BYO key). [DOC]
2. **Enquadramento dos termos:** a Public API só pode ser usada em produto **gratuito e não comercial**. Está proibida em "produtos ou serviços comerciais" e em "workflows empresariais que não contribuem novos arquivos". Também não se pode criar várias contas para contornar limites. O CataCarniça (pessoal, gratuito, chave do próprio usuário) cabe nisso. **Não** se deve embutir uma chave compartilhada no binário. [DOC]
3. **Limites do VT:** 4 req/min e 500 req/dia. A quota diária reseta às 00:00 UTC. O app aplica limitador local **conservador**: 1 requisição a cada 15 s via `TokenBucketRateLimiter` e teto diário persistido de 500, com reset às 00:00 UTC. [DOC limites; TEC implementação]
4. **Provedor 2 (opcional, depois do MVP): MalwareBazaar (abuse.ch).** É gratuito para uso sem fins lucrativos e exige `Auth-Key` desde 30/06/2025. Só responde "é amostra de malware conhecida?". `hash_not_found` **não** significa limpo. Serve como confirmação ou família, não como veredito. [DOC]
5. **MetaDefender Cloud: não implementar agora.** A conta comunitária é "para demonstração e uso pessoal". Os limites publicados se contradizem (800/dia em 2024 contra 4000/dia no exemplo da API). O corpo de not found não foi confirmado. Fica como reserva. [DOC/RELATO/PENDENTE]
6. **Chave de API:** guardar com **DPAPI** (`ProtectedData.Protect`, `DataProtectionScope.CurrentUser`, entropia fixa por app) em arquivo sob `%LOCALAPPDATA%\CataCarnica\`. A alternativa aceitável é o Credential Manager (`CRED_TYPE_GENERIC` + `CRED_PERSIST_LOCAL_MACHINE`). Recomendo DPAPI porque não tem P/Invoke, tem API gerenciada e a remoção é trivial. [DOC]
7. **Tela de chave:** campo mascarado, sem eco em log e com botão "Remover chave". Na janela de configurações, usar `SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)` (Windows 10 2004+, então sempre disponível no Win11). É apenas defesa em profundidade e não garante proteção. [DOC]
8. **HttpClient:** um cliente por provedor com `AllowAutoRedirect=false` e origem fixa (`https://www.virustotal.com`). Qualquer 3xx vira erro. Timeout de 15 s, sem retry automático em 4xx e respeito a `Retry-After` se vier. [TEC; Retry-After do VT PENDENTE]
9. **Privacidade:** sai da máquina apenas o SHA-256, a chave, o IP e o User-Agent. O VT registra IP e User-Agent de "amostras submetidas ou **requisitadas**" e associa as consultas à conta da chave. Isso precisa constar no consentimento opt-in. [DOC]
10. **Cache e coalescência:** cache local por (provedor, sha256). TTL de 24 h para resultado com análise e de 6 h para "desconhecido". Erros não entram no cache. Requisições simultâneas do mesmo hash são coalescidas em uma única `Task`. [TEC/decisão de projeto]

---

## 2. Matriz de capacidades

| capacidade | candidato | Windows e arquitetura | permissão | dados enviados | licença ou termos | custo e quotas | falhas conhecidas | teste a executar | decisão |
|---|---|---|---|---|---|---|---|---|---|
| Reputação por hash (principal) | VirusTotal API v3 `GET /files/{id}` | Qualquer (HTTPS); x64 OK | Conta comum; internet de saída 443 | SHA-256 + `x-apikey` + IP + User-Agent | Public API: proibida em produto comercial e em workflow empresarial sem contribuição; 1 conta por pessoa [DOC] | Grátis; 4/min, 500/dia, reset 00:00 UTC [DOC]; 404 provavelmente consome quota [PENDENTE] | 429 `QuotaExceededError`/`TooManyRequestsError` [DOC]; `Retry-After` não documentado [PENDENTE]; ToS hoje redireciona para Google Cloud [DOC, observado] | Com chave do dev: hash EICAR (200), hash aleatório (404), chave inválida (401), 5 req em <60 s (429) e conferir headers | **Implementar no MVP** |
| Verificar quota do VT | `GET /api/v3/users/{id}/overall_quotas` (`id` = user ID ou a própria chave) | Idem | Idem | Chave (no header e possivelmente no path) | Idem | **Não consome quota** [DOC] | Uso da chave no path pode expô-la em logs de proxy [TEC] | Chamar com `{id}` = nome de usuário, não a chave | Opcional (tela "Status da chave"); usar user ID |
| Confirmação de malware conhecido | MalwareBazaar `POST https://mb-api.abuse.ch/api/v1/` `query=get_info` | Qualquer | Conta abuse.ch (auth.abuse.ch) | SHA-256 + `Auth-Key` + IP | Grátis para fins não lucrativos e "fair use" sem número; uso comercial pode exigir assinatura Spamhaus; MalwareBazaar **sem** CC0 declarado (CC0 só Feodo/SSLBL/YARAify) [DOC] | Grátis; sem limite numérico público [DOC]; 429 com `Retry-After` até 00:00 UTC nos hosts comunitários [DOC, doc Spamhaus] | Sem Auth-Key: bloqueado desde 30/06/2025 [DOC, blog]; integrações quebraram em jul/2025 [RELATO Fortinet] | `get_info` com hash conhecido, hash inexistente, hash malformado e sem Auth-Key | **Fase 2 opcional** |
| Reputação multi-AV alternativa | MetaDefender Cloud v4 `GET /v4/hash/{hash}` | Qualquer | Conta OPSWAT | Hash + `apikey` + IP | Comunidade: "demo e uso pessoal"; proíbe usar os dados "de qualquer forma" [DOC] | Reputation: 800/dia e 500/h (blog 2024) contra 4000/dia (exemplo da doc) [conflito, PENDENTE]; reset 24 h após a 1ª chamada [DOC]; 429 código 429000 [DOC] | Corpo e código de not found não confirmados [PENDENTE] | `GET /v4/apikey/limits/status` e hash inexistente | **Não implementar agora** |
| Armazenar chave | DPAPI `ProtectedData` (CurrentUser) | Windows only; x64 OK | Conta comum; sem UAC | Nada | MIT (.NET) | Nenhum | `CryptographicException` se o perfil mudar ou em impersonação [DOC]; reset de senha por admin pode perder a chave [TEC] | Proteger, fechar, reabrir e desproteger; trocar usuário e confirmar falha | **Recomendado** |
| Armazenar chave (alt.) | Credential Manager `CredWriteW`/`CredReadW`/`CredDeleteW` | Windows; P/Invoke | Conta comum | Nada | Win32 | Nenhum | Blob ≤ 2560 bytes [DOC]; visível em "Gerenciador de Credenciais" [TEC] | Gravar, ler e apagar; ver no painel | Alternativa |
| Ocultar janela de captura | `SetWindowDisplayAffinity` + `WDA_EXCLUDEFROMCAPTURE` (0x11) | Win10 2004+; Win11 OK [DOC] | Conta comum | Nada | Win32 | Nenhum | Só janela top-level do processo; exige DWM; sem garantia [DOC] | Snipping Tool e OBS sobre a janela de configurações | Aplicar só no diálogo da chave |
| Limitador de taxa | `System.Threading.RateLimiting` (`TokenBucketRateLimiter`/`SlidingWindowRateLimiter`) | .NET 7+ (no framework compartilhado do .NET 10) [TEC] | — | — | MIT | — | O limitador fica só em memória; o teto diário precisa de persistência | Teste unitário com relógio falso | **Implementar** |

---

## 3. Contratos técnicos

### 3.1 VirusTotal API v3

- **Requisição** [DOC]
  - `GET https://www.virustotal.com/api/v3/files/{sha256}`, com `{sha256}` em 64 hex minúsculos (a API também aceita SHA-1 e MD5, mas o app envia só SHA-256).
  - Headers: `x-apikey: <chave>`, `Accept: application/json`, `User-Agent: CataCarnica/<versão>` (genérico, sem dados pessoais).
  - Sem corpo, sem query string. A chave nunca vai na URL.
- **Formato:** JSON inspirado em JSON:API. Erros usam `{"error":{"code","message"}}` [DOC].

**200 (reduzido)** [DOC: objeto File]
```json
{
  "data": {
    "id": "<sha256>",
    "type": "file",
    "attributes": {
      "last_analysis_date": 1592141610,
      "last_analysis_stats": {
        "malicious": 3, "suspicious": 0, "undetected": 2, "harmless": 0,
        "timeout": 0, "confirmed-timeout": 0, "type-unsupported": 0, "failure": 0
      },
      "last_analysis_results": {
        "AVG": { "category": "malicious", "engine_name": "AVG", "engine_version": "18.4.3895.0",
                 "engine_update": "20200614", "method": "blacklist", "result": "<nome>" }
      },
      "reputation": 0,
      "total_votes": { "harmless": 0, "malicious": 0 },
      "meaningful_name": "o4oz44Z4E444.exe",
      "type_description": "Win32 EXE",
      "size": 374272,
      "sha256": "<sha256>",
      "first_submission_date": 1592134853,
      "times_submitted": 3
    }
  }
}
```
- `last_analysis_date` e `*_submission_date` são epoch em segundos UTC [DOC].
- `last_analysis_stats` pode não ter todas as chaves. O parser deve tratar chave ausente como 0 [TEC; defensivo].
- `last_analysis_results` pode ser grande. Para a UI basta extrair até N nomes de motores com `category ∈ {malicious, suspicious}` e o `result` de cada um.

**404 (hash desconhecido)** [DOC: formato e código]
```json
{ "error": { "code": "NotFoundError", "message": "File \"<sha256>\" not found" } }
```
(O texto de `message` é ilustrativo. A UI não deve depender dele.)

**401** [DOC]
```json
{ "error": { "code": "WrongCredentialsError", "message": "Wrong API key" } }
```
Outros 401: `AuthenticationRequiredError` (chave ausente) e `UserNotActiveError` (conta não ativada).

**403** `ForbiddenError` (operação não permitida para a chave) [DOC].

**429** [DOC]
```json
{ "error": { "code": "QuotaExceededError", "message": "..." } }
```
- `QuotaExceededError`: estourou a quota de minuto, dia ou mês. A diária reseta às 00:00 UTC.
- `TooManyRequestsError`: rajada de requisições.
- `Retry-After`: **não documentado** [PENDENTE]. Uma fonte de terceiros recomenda respeitá-lo "se presente" e, se não vier, esperar 60 s [RELATO]. A FAQ oficial sugere esperar de 30 a 60 s antes de tentar de novo [DOC, higher-quota].

**Outros:** 400 `BadRequestError`/`InvalidArgumentError` (hash malformado), 503 `TransientError` (retry pode funcionar), 504 `DeadlineExceededError` [DOC].

**Quota:** `GET /api/v3/users/{id}/overall_quotas` devolve `api_requests_hourly`, `api_requests_daily` e `api_requests_monthly`, cada um com `user.allowed`/`user.used`. **Não consome quota** [DOC]. Recomendo `{id}` = nome de usuário informado pelo usuário, para não colocar a chave no path.

### 3.2 MalwareBazaar (Fase 2)

- `POST https://mb-api.abuse.ch/api/v1/`, com header `Auth-Key: <chave>` e corpo `application/x-www-form-urlencoded` `query=get_info&hash=<sha256>` [DOC].
- `query_status` documentados para `get_info`: `ok`, `hash_not_found`, `illegal_hash`, `no_hash_provided`, `http_post_expected` [DOC]. `unknown_auth_key` **não aparece** na página atual [PENDENTE]. A chave inválida deve ser descoberta em teste (HTTP 401/403 ou `query_status`).
- 200 com `ok` traz `data[0]` com `sha256_hash`, `first_seen`, `last_seen`, `file_name`, `file_type`, `signature` (família), `tags` e `vendor_intel` [DOC].
- Existe uma API Spamhaus/abuse.ch nova (`api.spamhaus.com/malwarebazaar/v1/samples/{hash}`, JWT ou chave no path, 404 para hash inexistente, 429 com `Retry-After` até 00:00 UTC) [DOC, abusech-docs.spamhaus.com v1.14.0]. Ela é orientada a assinantes, por isso o MVP não a usa.

### 3.3 MetaDefender Cloud (reserva)

- `GET https://api.metadefender.com/v4/hash/{hash}`, com header `apikey: <chave>` [DOC].
- Toda resposta traz `X-RateLimit-Limit`, `X-RateLimit-Remaining`, `X-RateLimit-Reset-In` (s), `X-RateLimit-Used` e `X-RateLimit-For` [DOC].
- 429: código `429000`, "Rate limit exceeded, retry after the limit is reset" [DOC].
- Campos de interesse: `scan_results.scan_all_result_i`, `total_detected_avs`, `total_avs`, `start_time` [DOC parcial]. 404 de hash desconhecido: código/corpo [PENDENTE].

### 3.4 Mapeamento resposta → estado de UI (VirusTotal)

| Condição | Estado de UI | Texto sugerido | Cache |
|---|---|---|---|
| 200 e `malicious + suspicious ≥ 1` | **Detecções** (vermelho/âmbar) | "N de M motores sinalizaram (análise de dd/mm/aaaa)" | 24 h |
| 200 e `malicious = suspicious = 0` | **Zero motores sinalizando** (neutro, **não** "seguro") | "Nenhum motor sinalizou em M motores. Isso não garante que o arquivo é seguro." | 24 h |
| 200 sem `last_analysis_stats`/data | Desconhecido (análise incompleta) | "Sem análise disponível" | 6 h |
| 404 `NotFoundError` | **Desconhecido** | "O VirusTotal não conhece este arquivo. Nada foi enviado." | 6 h |
| 400 `InvalidArgumentError`/`BadRequestError` | Erro interno (bug: hash malformado) | "Erro ao consultar" + log local | não |
| 401 `WrongCredentialsError`/`AuthenticationRequiredError`/`UserNotActiveError` | **Credencial inválida** | "Chave inválida ou conta não ativada. Revise em Configurações." Pausa a fila. | não |
| 403 `ForbiddenError` | Credencial sem permissão | "Esta chave não pode fazer esta consulta." | não |
| 429 `QuotaExceededError`/`TooManyRequestsError` | **Limite atingido** | "Limite do VirusTotal atingido. Volta após hh:mm (UTC 00:00)" ou "em ~60 s" | não; pausa a fila |
| `TaskCanceledException` por timeout (15 s) | **Timeout** | "Sem resposta do VirusTotal. Tente de novo." | não |
| 5xx, `HttpRequestException`, DNS/TLS | **Indisponível** | "VirusTotal indisponível ou sem internet." | não |
| 3xx qualquer | Indisponível (redirect bloqueado) | Idem + log "redirect recusado" | não |
| JSON não parseável ou sem `data.attributes` | **JSON inválido** | "Resposta inesperada do provedor." | não |
| Teto diário local atingido (sem chamar a rede) | Limite atingido (local) | "Você usou as 500 consultas de hoje." | — |

Regras: o 429 diário pausa a fila até 00:00 UTC e o 429 de minuto pausa por 60 s (ou pelo `Retry-After`, se vier). Nunca fazer retry automático em 401/403/400.

### 3.5 HttpClient e controle de taxa (.NET 10) [TEC]

- `SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = 5 min, AutomaticDecompression = All }`. Um `HttpClient` por provedor, com `BaseAddress = https://www.virustotal.com/` e `Timeout = 15 s`. Validar que `request.RequestUri.Host == "www.virustotal.com"` e que o esquema é `https` antes de enviar. O hash é validado com regex `^[0-9a-f]{64}$` antes de montar a URL.
- Sem proxy customizado, porque o proxy do sistema é respeitado por padrão. Sem desligar a validação TLS.
- `Retry-After`: ler `response.Headers.RetryAfter` (`RetryConditionHeaderValue`), que traz `Delta` (TimeSpan) ou `Date` (DateTimeOffset). Limitar entre 1 s e 1 h. Se não vier, usar 60 s para 429 de minuto e o próximo 00:00 UTC para `QuotaExceededError` quando `overall_quotas` indicar a diária esgotada.
- Limitador: `TokenBucketRateLimiter { TokenLimit = 1, TokensPerPeriod = 1, ReplenishmentPeriod = 15 s, QueueLimit = 1000, QueueProcessingOrder = OldestFirst, AutoReplenishment = true }`. Isso garante ≤ 4/min mesmo com relógio do servidor desalinhado. `SlidingWindowRateLimiter` (PermitLimit 4, Window 60 s, SegmentsPerWindow 4) também serve, mas permite rajadas de 4.
- Teto diário: um contador persistido (`%LOCALAPPDATA%\CataCarnica\quota.json`, `{provider, utcDate, used}`) é incrementado **antes** do envio e não é devolvido em caso de erro de rede, porque o lado servidor pode já ter contado a chamada. O contador zera quando `utcDate` muda.
- Cache: SQLite ou JSON local, com chave `(provider, sha256)`, valor `{state, stats, analysisDate, fetchedAtUtc}` e TTL conforme a 3.4. Não cachear a chave, IP nem cabeçalhos.
- Coalescência: `ConcurrentDictionary<(string provider, string sha256), Lazy<Task<Result>>>`. A entrada sai do dicionário ao concluir, e o resultado vai para o cache.
- Cancelamento: `CancellationToken` vindo da UI. Ao cancelar, as requisições enfileiradas saem do limitador sem consumir o teto.

### 3.6 Armazenamento da chave [DOC + TEC]

**DPAPI (recomendado)**
- Pacote `System.Security.Cryptography.ProtectedData` (NuGet; a doc lista v11.0.0; para .NET 10 usar a 10.x) [DOC].
- Uso: `ProtectedData.Protect(utf8Key, entropy, DataProtectionScope.CurrentUser)` grava os bytes em `%LOCALAPPDATA%\CataCarnica\vt.key`. Entropia: constante do app (por exemplo, GUID fixo). Ela não é segredo e apenas separa o blob de outros usos DPAPI do mesmo usuário.
- Prós: API gerenciada, sem P/Invoke, ligada ao usuário Windows; outro usuário não decifra [DOC]. Contras: qualquer processo rodando como o mesmo usuário consegue decifrar (vale para ambos); impersonação causa falhas [DOC].
- Remoção: apagar o arquivo e zerar os buffers (`CryptographicOperations.ZeroMemory`). Na desinstalação, oferecer "apagar dados do app".

**Credential Manager (alternativa)**
- `CredWriteW` com `CREDENTIALW { Type = CRED_TYPE_GENERIC (1), TargetName = "CataCarnica:VirusTotal", Persist = CRED_PERSIST_LOCAL_MACHINE (2), CredentialBlob ≤ 2560 bytes }`. Leitura com `CredReadW` + `CredFree`. Remoção com `CredDeleteW` [DOC estruturas; TEC `CredDeleteW`/`CredFree`].
- `LOCAL_MACHINE` persiste entre logons naquela máquina e não faz roaming. `ENTERPRISE` faz roaming; evitar [DOC].
- Prós: visível e removível pelo usuário no painel do Windows. Contras: P/Invoke, marshalling e o mesmo modelo de ameaça do DPAPI.

**Captura de tela:** `SetWindowDisplayAffinity(hwnd, 0x11)` está disponível desde o Windows 10 2004. Em versões anteriores o efeito cai para `WDA_MONITOR`. Funciona só em janela top-level do próprio processo, com DWM, e não é garantia [DOC]. No WPF, obter o `hwnd` via `WindowInteropHelper(window).Handle` após `SourceInitialized` [TEC].

---

## 4. Política de privacidade (o que sai da máquina)

**Sai, somente quando o usuário escolhe "Consultar reputação" para itens específicos:**
- O **SHA-256** de cada item escolhido, calculado localmente.
- A **chave de API** do usuário (header), que identifica a conta dele no provedor.
- Metadados de transporte: **IP público**, **User-Agent** (genérico, `CataCarnica/x.y`) e horário. O VT registra IP e User-Agent para amostras "submetidas ou requisitadas" e coleta "search terms" como atividade [DOC, Privacy Policy VT 2022/2023]. A Privacy Notice atual do Google SecOps (vigente desde 28/09/2026) cita IP e retenção típica de até 180 dias [DOC, leitura parcial].

**Nunca sai:** conteúdo de arquivo, nome, caminho, tamanho, nome de usuário Windows, lista de processos, telemetria ou crash reports. O app não chama nenhum endpoint de upload.

**Lookup e submissão no VirusTotal:**
- **Submissão (upload):** o arquivo e o relatório ficam permanentemente no corpus. Os resultados são compartilhados com parceiros e a comunidade, e o conteúdo pode ir para clientes premium [DOC, "How it works"].
- **Lookup por hash:** só o hash trafega. A documentação **não diz** se outros usuários veem que um hash foi consultado [PENDENTE]. Há relato de que clientes Enterprise veem matches de YARA em lookups que eles mesmos fazem, sem indicação de que vejam lookups de terceiros [RELATO, release notes VT 10/2023]. Fontes secundárias afirmam que lookup não expõe o arquivo [RELATO]. Hipótese conservadora para a UI: **o provedor sabe que esta conta e este IP consultaram este hash nesta hora.**
- Para hash de arquivo privado único (documento pessoal), o hash por si só raramente revela conteúdo. Mesmo assim, consultar já indica posse. Por isso a consulta é opt-in por item.

**Texto de consentimento (rascunho):** "Ao consultar, o CataCarniça envia ao VirusTotal apenas a impressão digital (SHA-256) dos itens selecionados, junto com sua chave de API. O VirusTotal (Google) registra seu IP e associa a consulta à sua conta. Nenhum arquivo é enviado."

**Dados locais:** cache de reputação e contador diário em `%LOCALAPPDATA%\CataCarnica\`, com o botão "Limpar cache de reputação". A chave fica protegida por DPAPI, com o botão "Remover chave".

---

## 5. Riscos

| # | Risco | Prob. | Impacto | Mitigação |
|---|---|---|---|---|
| R1 | Termos do VT mudam (Google Cloud absorveu ToS e Privacy: as URLs de docs hoje fazem 302 para `cloud.google.com/terms`) | Média | Alto | Revisar os termos a cada release; link na tela de chave; provedor plugável |
| R2 | Leitura "0 motores = seguro" pelo usuário | Alta | Alto | Texto neutro, ícone neutro, data da última análise visível |
| R3 | 404 consome quota e usuários com muitos arquivos desconhecidos gastam a cota diária | Alta | Médio | Teto diário, confirmação antes de lotes > 50, cache de 6 h para desconhecido |
| R4 | `Retry-After` ausente no VT | Alta | Baixo | Defaults de 60 s ou 00:00 UTC |
| R5 | Chave vazada (log, screenshot, dump) | Baixa | Médio | Nunca logar headers; `WDA_EXCLUDEFROMCAPTURE`; DPAPI; zerar buffers |
| R6 | Redirect ou DNS hijack envia chave a outro host | Baixa | Alto | `AllowAutoRedirect=false`, host fixo, TLS padrão |
| R7 | MalwareBazaar ou MetaDefender mudam auth/endpoint (abuse.ch migrando para infraestrutura Spamhaus) | Média | Baixo | Não estão no MVP; isolar atrás de interface |
| R8 | Limites do MetaDefender inconsistentes entre docs | — | Baixo | Consultar `/v4/apikey/limits/status` antes de qualquer adoção |
| R9 | Mudança de perfil do Windows invalida o blob DPAPI | Baixa | Baixo | Tratar `CryptographicException` como "chave ausente" e pedir de novo |
| R10 | Usuário em ambiente corporativo viola "business workflows" do VT | Baixa | Médio | Aviso no onboarding: uso pessoal |

---

## 6. Fontes (acessadas em 26/11/2026)

**VirusTotal**
- Get a file report — https://docs.virustotal.com/reference/file-info (metadata 2025-12-23) [DOC]
- Files (objeto File) — https://docs.virustotal.com/reference/files (2025-12-23) [DOC]
- Errors — https://docs.virustotal.com/reference/errors (2025-12-23) [DOC]
- Public vs Premium API — https://docs.virustotal.com/reference/public-vs-premium-api (2025-12-23) [DOC]
- Get a user's quota summary — https://docs.virustotal.com/reference/get-user-overall-quotas (2025-12-23) [DOC]
- Understanding Consumption — https://docs.virustotal.com/docs/quota-consumption (2026-01-22) [DOC]
- How consumption quotas are handled — https://docs.virustotal.com/docs/consumption-quotas-handled (snippet de busca) [DOC]
- How can I have access to a higher quota? — https://docs.virustotal.com/docs/higher-quota (snippet: retry de 30 a 60 s) [DOC]
- How it works — https://docs.virustotal.com/docs/how-it-works (2025-12-23) [DOC]
- API Overview (uso gratuito ao consumidor, proibições) — https://docs.virustotal.com/docs/api-overview (snippet) [DOC]
- Getting started — https://docs.virustotal.com/reference/getting-started (snippet) [DOC]
- Terms of Service — https://docs.virustotal.com/docs/terms-of-service → 302 para https://cloud.google.com/terms (observado; conteúdo não lido) [PENDENTE]
- Privacy Policy VT (Last Updated 30/11/2022, Effective 01/01/2023) — https://www.virustotal.com/sv/about/privacy/ [DOC]
- docs.virustotal.com/docs/privacy-policy → 302 para https://cloud.google.com/terms/secops/privacy-notice (vigente desde 28/09/2026; lida até 100k caracteres) [DOC parcial]
- Release notes out/2023 (lookups e YARA) — https://releases.virustotal.com/2023/10/ [RELATO]
- Terceiros: https://apis.io/rate-limits/virustotal/virustotal-rate-limits/ ; https://www.decryptiondigest.com/blog/virustotal-api-rate-limit-429-error-troubleshooting ; https://inventivehq.com/blog/hash-lookup-vs-virustotal-file-upload-privacy [RELATO]

**abuse.ch / MalwareBazaar**
- MalwareBazaar Community API — https://bazaar.abuse.ch/api/ (sem data) [DOC]
- Community First (auth obrigatória a partir de 30/06/2025; post de 18/11/2024) — https://abuse.ch/blog/community-first/ [DOC]
- Terms of Use (Effective 04/11/2025, Last Updated 21/10/2026) — https://abuse.ch/terms-of-use/ [DOC]
- abuse.ch API (Spamhaus) OpenAPI v1.14.0 — https://abusech-docs.spamhaus.com/ [DOC]
- Fortinet Community, "API now requires authentication" (22/07/2025) — https://community.fortinet.com/fortisoar-community-217/malwarebazaar-feed-connector-not-working-api-now-requires-authentication-210538 [RELATO]
- Elastic Discuss, rate limit sem Auth-Key — https://discuss.elastic.co/t/abuse-ch-api-key-required-but-no-option-in-integration/376165 [RELATO]

**OPSWAT MetaDefender**
- Rate Limiting — https://www.opswat.com/docs/mdcloud/integrations/rate-limiting (v4, sem data) [DOC]
- Public APIs (demo e uso pessoal) — https://www.opswat.com/docs/mdcloud/integrations/public-apis (sem data) [DOC]
- API v4 reference — https://www.opswat.com/docs/mdcloud/metadefender-cloud-api-v4 (exemplo `limit_reputation: 4000`) [DOC parcial]
- The New MetaDefender Cloud Community (06/09/2024: 800/dia reputação, 500/h) — https://www.opswat.com/blog/the-new-metadefender-cloud-community [DOC/blog]
- Release notes (maio/2026, v2.13.0) — https://www.opswat.com/docs/mdcloud/v-4/release-notes [DOC]

**Microsoft**
- SetWindowDisplayAffinity — https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity (updated 2025-07-01) [DOC]
- CredWriteW — https://learn.microsoft.com/en-us/windows/win32/api/wincred/nf-wincred-credwritew (2024-11-20) [DOC]
- CREDENTIALW — https://learn.microsoft.com/en-us/windows/win32/api/wincred/ns-wincred-credentialw (2025-11-25) [DOC]
- ProtectedData — https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata (página windowsdesktop-11.0, pacote 11.0.0) [DOC]
- SlidingWindowRateLimiter — https://learn.microsoft.com/en-us/dotnet/api/system.threading.ratelimiting.slidingwindowratelimiter (página net-11.0 preview) [DOC]
- Não relidos nesta sessão (confirmar na Fase 1): `SocketsHttpHandler.AllowAutoRedirect`, `RetryConditionHeaderValue`, `TokenBucketRateLimiterOptions`, `CredDeleteW` [TEC]

### Pendências para a Fase 1 (testes com chave do desenvolvedor, fora desta pesquisa)
1. VT: confirmar se 404 consome quota (`overall_quotas` antes e depois). Ver se 429 traz `Retry-After`. Capturar o corpo real de 404/401/429.
2. VT: ler o ToS atual em cloud.google.com/terms (seção VirusTotal) e confirmar que BYO key em app gratuito continua permitido.
3. MalwareBazaar: comportamento com Auth-Key inválida (HTTP e `query_status`).
4. MetaDefender: limite real via `/v4/apikey/limits/status` e corpo de hash não encontrado.
