# J — Captura de FPS/frametime ao vivo com consumidor ETW próprio

Data: 26/11/2026 · Escopo: CataCarniça (Windows 11 x64, C# .NET 10 + WPF) · Restrição: **código 100% próprio** (sem PresentMon, TraceEvent ou outra biblioteca no produto).
O código-fonte do PresentMon (MIT) foi lido **somente para extrair fatos** (GUIDs, IDs, nomes de campo, sequência de estados).

Referência principal: `https://github.com/GameTechDev/PresentMon`, tag **v2.6.0**, commit `e13fce6acdb55a808fd8318175a56863e532d95f` (clone `--depth 1` em `/tmp/pm260`).
Abreviações de caminho: `PD/` = `PresentData/`, `ETW/` = `PresentData/ETW/`, `MC/` = `IntelPresentMon/CommonUtilities/mc/`, `PM/` = `PresentMon/`.

Marcadores: **[CÓDIGO]** lido no fonte v2.6.0 (arquivo:linha) · **[DOC]** documentação Microsoft/README · **[PENDENTE]** precisa ser validado no Windows.

---

## 0. Decisão resumida

1. **Fase 1 (viável já):** sessão ETW em tempo real com só `Microsoft-Windows-DXGI` + `Microsoft-Windows-D3D9` (+ `Kernel-Process` opcional). Gera `MsBetweenPresents`, `MsInPresentAPI`, `MsBetweenAppStart`, `MsCPUBusy/Wait` por (PID, SwapChain) para DX9–DX12. Custo: 2 eventos por quadro.
2. **Fase 1b:** Vulkan/OpenGL sem DXGI → presents "Other" criados a partir de eventos DxgKrnl (Flip/Blit/PresentHistory), como o PresentMon faz em `FindOrCreatePresent`.
3. **Fase 2:** exibição real (`PresentMode`, `AllowsTearing`, `MsBetweenDisplayChange`, `MsUntilDisplayed`) — exige DxgKrnl + Win32k + DWM e reproduzir a máquina de estados do `PresentMonTraceConsumer.cpp` (~1.500 linhas relevantes). Alto esforço e risco; só depois da fase 1 validada.
4. O CSV gravado replica o cabeçalho "V2 unificado" do PresentMon 2.6.0 (variante `--no_track_display --no_track_gpu --no_track_input` na fase 1), aceito pelo `ImportadorPresentMon.DetectarEsquema` atual (exige `MsBetweenPresents` + `MsBetweenAppStart`).
5. Protótipo de compilação em `/tmp/etwproto` (4 arquivos, ~600 linhas): **`dotnet build -c Release` → 0 avisos, 0 erros** (net10.0-windows, x64, `TreatWarningsAsErrors`). Não executado.

---

## 1. Provedores e eventos

### 1.1 Provedores (o que o PresentMon 2.6.0 habilita)

O PresentMon habilita cada provedor com `EnableTraceEx2(..., maxLevel, anyKeyword, allKeyword, 0, &params)` em que `any` = OR das keywords dos eventos escolhidos, `all` = AND, `level` = maior nível entre eles, e um **filtro por ID de evento** (`EVENT_FILTER_TYPE_EVENT_ID`, `FilterIn=TRUE`, `EVENT_ENABLE_PROPERTY_IGNORE_KEYWORD_0`) a partir do Windows 8.1 [CÓDIGO PD/PresentMonTraceSession.cpp:95-131, 159-185, 195-213, 263-272]. Ordem: Kernel-Process → DxgKrnl → Win32k → DWM → DXGI → D3D9 ("backend primeiro") [CÓDIGO :803-940].

| Provedor | GUID | Keywords efetivas (Win11) | Level | Notas |
|---|---|---|---|---|
| Microsoft-Windows-DXGI | `CA11C036-0102-4A2D-A6AD-F03CFED5D3C9` | any = all = `0x8000000000000002` (Events + canal Analytic) | 0 (LogAlways) | [CÓDIGO ETW/Microsoft_Windows_DXGI.h:11,42-45] |
| Microsoft-Windows-D3D9 | `783ACA0A-790E-4D7F-8451-AA850511C6B9` | any = all = `0x8000000000000002` | 0 | [CÓDIGO ETW/Microsoft_Windows_D3D9.h:11,38-39] |
| Microsoft-Windows-DxgKrnl | `802EC45A-1E99-4B83-9920-87C98277BA9D` | Eventos declarados com `0x4000000008000001` (Performance + Present + Base) ou `0x4000000000000001`. **Win11:** remove bit Performance → any `0x8000001`, all `0x1`. **Pré-Win11:** remove bit Present (`0x8000000`) | 4 (por causa de Blit/BlitCancel) com display; 0 sem | [CÓDIGO ETW/Microsoft_Windows_DxgKrnl.h:10,14,42,47; PD/PresentMonTraceSession.cpp:39-82] |
| Microsoft-Windows-Win32k | `8C416C79-D49B-4F01-A467-E56D3AA8234C` | any `0x8000000400001000`, all `0x8000000000001000` | 4 | [CÓDIGO ETW/Microsoft_Windows_Win32k.h:11,91-92] |
| Microsoft-Windows-Dwm-Core | `9E9BBA3C-2E38-40CB-99F4-9E8281425164` | any `0x8000000000000081`, all `0` (FlipChain_* têm keyword 0). Pré-Win11: Scheduling (`0x80`) trocado por Composition (`0x1`) | 5 (GetPresentHistory é Verbose) | [CÓDIGO ETW/Microsoft_Windows_Dwm_Core.h:11,58-65; PD/PresentMonTraceSession.cpp:35-36] |
| Microsoft-Windows-Kernel-Process | `22FB2CD6-0E7B-422B-A0C7-2FAD1FD0E716` | any = all = `0x8000000000000010` (WINEVENT_KEYWORD_PROCESS + Analytic) | 4 | `ERROR_ACCESS_DENIED` tolerado; `CAPTURE_STATE` para rundown [CÓDIGO ETW/Microsoft_Windows_Kernel_Process.h:11,48-50; PD/PresentMonTraceSession.cpp:807-819] |
| NT Kernel Logger / MSNT_SystemTrace "Process" (clássico) | `3D6FA8D0-FE05-11D0-9DDA-00C04FD7BA7C` | — | — | O PresentMon só **decodifica** (ETL); não o habilita no tempo real. Exige admin/LocalSystem [CÓDIGO ETW/NT_Process.h:10; PD/PresentMonTraceConsumer.cpp:2893-2930; DOC StartTraceW] |

Provedores Win7 legados (`65cd4c8a-…`, `8c9dd1ad-…`, GUIDs MOF Blt/Flip/QueuePacket…) são habilitados sem filtro [CÓDIGO PD/PresentMonTraceSession.cpp:877,913; ETW/*_Win7.h]; **dispensáveis** no Windows 11.

### 1.2 Eventos de runtime (fase 1)

Formato da tabela: ID hex (decimal) · versão · opcode · campos lidos **por nome TDH** e tipo usado pelo PresentMon.

| Evento | ID | Ver | Campos (nome TDH → tipo) | Fonte |
|---|---|---|---|---|
| DXGI Present_Start | 0x2A (42) | 0 | `pIDXGISwapChain` → ponteiro (u64; **u32 em processo 32 bits**), `Flags` → u32, `SyncInterval` → i32 | [CÓDIGO PD/PresentMonTraceConsumer.cpp:391-404] |
| DXGI Present_Stop | 0x2B (43) | 0 | `Result` → u32 (HRESULT) | [CÓDIGO :406-411] |
| DXGI PresentMultiplaneOverlay_Start/Stop | 0x37/0x38 (55/56) | 0 | iguais a Present_Start/Stop | [CÓDIGO :392, 407; ETW/Microsoft_Windows_DXGI.h:42-43] |
| D3D9 Present_Start | 0x01 | 0 | `pSwapchain` → ponteiro, `Flags` → u32 (D3DPRESENT_*) | [CÓDIGO :321-341] |
| D3D9 Present_Stop | 0x02 | 0 | `Result` → u32 | [CÓDIGO :343-347] |

Offsets: os nomes e tipos são certos [CÓDIGO]; a **ordem física** no payload não aparece no PresentMon (ele resolve por nome via TDH). Ordem esperada x64: ponteiro @0 (8), Flags @8, SyncInterval @12 — **[PENDENTE]** confirmar com `TdhGetEventInformation` no Windows (o protótipo calcula offsets em tempo de execução, então a ordem não precisa ser fixada no código).

Regras de runtime [CÓDIGO :2676-2690, 2714-2828]: ignorar `Flags & DXGI_PRESENT_TEST (1)`; D3D9 converte flags (`DONOTFLIP→DO_NOT_SEQUENCE`, `DONOTWAIT→DO_NOT_WAIT`, `FLIPRESTART→RESTART`; `FORCEIMMEDIATE(256)` ⇒ SyncInterval 0, senão −1). Stop com `FAILED(Result)` ⇒ `PresentFailed`; `DXGI_STATUS_OCCLUDED`, `…MODE_CHANGE_IN_PROGRESS`, `…NO_DESKTOP_ACCESS` (D3D9: `S_PRESENT_OCCLUDED`) ⇒ descartado.

### 1.3 DxgKrnl (fase 1b/2)

| Evento | ID | Ver | Campos TDH | Uso [CÓDIGO PD/PresentMonTraceConsumer.cpp] |
|---|---|---|---|---|
| PresentHistory_Start | 0xAB (171) | 2 | `Token` u64, `Model` u32 (D3DKMT_PM_*), `TokenData` u64 | sempre habilitado (:827 Session); `HandleDxgkPresentHistory` :768 |
| PresentHistoryDetailed_Start | 0xD7 (215) | 2 | idem | :894-910 |
| PresentHistory_Info | 0xAC (172) | 2 | `Token` u64 | ReadyTime / entrega ao DWM :858, :1224 |
| Blit_Info | 0xA6 (166) | 0 | `hwnd` u64, `bRedirectedPresent` u32 | :1227 → `HandleDxgkBlt` :440 |
| BlitCancel_Info | 0x1F5 (501) | 0 | — | descartado :1243 |
| Flip_Info | 0xA8 (168) | 0 | `FlipInterval` u32, `MMIOFlip` BOOL | :914 → `HandleDxgkFlip` :480 |
| FlipMultiPlaneOverlay_Info | 0xFC (252) | 0 | `VidPnSourceId` u32, `LayerIndex` u32 | :958 |
| IndependentFlip_Info | 0x10A (266) | 3 | `SubmitSequence` u32, `FlipInterval` u32 | :936 |
| QueuePacket_Start / _Start_2 | 0xB2 / 0xF4 | 1 | `PacketType` u32, `SubmitSequence` u32, `hContext` u64, `bPresent` BOOL (o _2 só hContext, SubmitSequence) | :982, :999 → `HandleDxgkQueueSubmit` :561 |
| QueuePacket_Stop | 0xB4 (180) | 1 | `hContext` u64, `SubmitSequence` u32 | :1014 → `HandleDxgkQueueComplete` :628 |
| MMIOFlip_Info | 0x74 (116) | 0 | `FlipSubmitSequence` u32, `Flags` u32 (FlipImmediate=2) | :1027 → :718 |
| MMIOFlipMultiPlaneOverlay_Info | 0x103 (259) | 3 | `FlipSubmitSequence` u64 (seq = valor>>32), `FlipEntryStatusAfterFlip` u32 (só v≥2) | :1040 |
| VSyncDPC_Info | 0x11 (17) | 0 | `FlipFenceId` u64 (seq = >>32) | :1104 → `HandleDxgkSyncDPC` :742 |
| VSyncDPCMultiPlane_Info / HSyncDPCMultiPlane_Info | 0x111 (273) / 0x17E (382) | 4 / 2 | `PlaneCount` u32, `ScannedPhysicalAddress` (VSync v≥1: `PresentIdOrPhysicalAddress`) u64[PlaneCount], `FlipEntryCount` u32, `FlipSubmitSequence` u64[FlipEntryCount] — **arrays variáveis** | :1112-1186 |
| Present_Info | 0xB8 (184) | 1 | `hWindow` u64 | :1190 |

IDs/versões/keywords: [CÓDIGO ETW/Microsoft_Windows_DxgKrnl.h:80-114]. Enums `PresentModel`, `QueuePacketType`, `SetVidPnSourceAddressFlags`: [CÓDIGO :387-424].

### 1.4 Win32k e DWM (fase 2)

| Evento | ID | Ver | Campos TDH | Uso |
|---|---|---|---|---|
| Win32k TokenCompositionSurfaceObject_Info | 0xC9 (201) | 1 | `CompositionSurfaceLuid` u64, `PresentCount` u64, `BindId` u64, `DestWidth`/`DestHeight` (v≥1) | cria chave do token, modo Composed_Flip [CÓDIGO PD/PresentMonTraceConsumer.cpp:1619-1665] |
| Win32k TokenStateChanged_Info | 0x12D (301) | 1 | `CompositionSurfaceLuid` u64, `PresentCount` **u32**, `BindId` u64, `NewState` u32, `IndependentFlip` BOOL | estados `Created 0, Pending 1, Completed 2, InFrame 3, Confirmed 4, Retired 5, Discarded 6` [CÓDIGO :1667-1772; ETW/Microsoft_Windows_Win32k.h:96-104] |
| DWM SCHEDULE_PRESENT_Start | 0x0F (15) | 0 | — (usa PID/TID do cabeçalho) | identifica thread de present do DWM [CÓDIGO :1895-1898] |
| DWM FlipChain_Pending/Complete/Dirty | 0x45/0x46/0x65 | 0 | `ulFlipChain`, `ulSerialNumber` (u32; u64 no 8.1), `hwnd` u64 | só Composed_Copy_CPU_GDI [CÓDIGO :1900-1945] |
| DWM SCHEDULE_SURFACEUPDATE_Info | 0xC4 (196) | 0 | `luidSurface`, `PresentCount` (ou `OutOfFrameDirectFlipPresentCount`), `bindId` | põe present na fila "esperando DWM" [CÓDIGO :1946-1970] |
| DWM GetPresentHistory_Info | 0x40 (64) | 0 | — | move cópias pendentes para a fila do DWM [CÓDIGO :1879-1893] |

### 1.5 Processos

`Kernel-Process` ProcessStart (ID 1, v3), ProcessStop (ID 2, v2), ProcessRundown (ID 15, v1); campos `ProcessID` u32 e `ImageName` (UnicodeString, caminho `\Device\HarddiskVolume…` → usar só o nome do arquivo) [CÓDIGO PD/PresentMonTraceConsumer.cpp:2834-2870; ETW/Microsoft_Windows_Kernel_Process.h:48-50]. Para o app, `Process.GetProcessById` + `QueryFullProcessImageName` bastam; o provedor serve para detectar fim do jogo e limpar estado.

### 1.6 Manifesto / TDH

Todos os eventos acima (inclusive FlipChain_*, "adicionados manualmente" ao header) são decodificados pelo PresentMon **por nome de propriedade** via `TdhGetEventInformation`, com cache por evento e cálculo de offsets percorrendo `TRACE_EVENT_INFO.EventPropertyInfoArray` [CÓDIGO PD/TraceConsumer.cpp:139-147, 207-262]. Ou seja: são eventos manifestados (ou com metadados TDH disponíveis) no Windows 10/11. Campos de tamanho variável (strings, arrays com `PropertyParamCount`) exigem recalcular offsets por evento.

---

## 2. Algoritmo

### 2.1 Fase 1 — cadência de apresentação (DXGI + D3D9)

Critério exato do PresentMon: `MsBetweenPresents = PresentStartTime(atual) − PresentStartTime(anterior)` **na mesma swap chain do mesmo processo** (não por thread) [CÓDIGO MC/MetricsCalculatorAnimation.cpp:138-156; agrupamento `processInfo->mSwapChain[SwapChainAddress]` PM/OutputThread.cpp:355]. A thread só é usada para casar Start↔Stop [CÓDIGO PD/PresentMonTraceConsumer.cpp:2714-2722].

1. `Present_Start` (DXGI 42/55 ou D3D9 1), PID filtrado: se `DXGI_PRESENT_TEST`, ignorar. Guardar `pendente[ThreadId] = {PID, SwapChain, Runtime, Flags, SyncInterval, t0 = TimeStamp}` (substitui pendente perdido).
2. `Present_Stop` (43/56 ou 2): remover `pendente[ThreadId]`; `TimeInPresent = TimeStamp − t0`.
3. Chave `(PID, SwapChain)`: `MsBetweenPresents = t0 − anterior.t0` (0 no primeiro); `MsInPresentAPI = TimeInPresent`.
4. `CPUStart = anterior.t0 + anterior.TimeInPresent`; `MsCPUBusy = t0 − CPUStart`; `MsCPUWait = TimeInPresent`; `MsBetweenAppStart = MsCPUBusy + MsCPUWait` [CÓDIGO MC/MetricsCalculator.cpp:332-353; MC/MetricsCalculatorCpuGpu.cpp:14-57, 155-157].
5. Emitir linha; `Result` falho/ocluso → marcar (fase 1 apenas registra; o PresentMon emite a linha com estado Discarded).
6. Swap chain "principal" para a UI: a com mais presents nos últimos 2 s (jogos podem ter swap chains auxiliares).

### 2.2 Fase 1b — Vulkan/OpenGL (sem eventos de runtime)

O PresentMon cria presents `Runtime::Other` quando o primeiro evento visto é do DxgKrnl: `FindOrCreatePresent` (procura por thread, depois o mais antigo do processo sem modo conhecido, senão cria com `PresentStartTime = TimeStamp`) [CÓDIGO PD/PresentMonTraceConsumer.cpp:2580-2637] e `HandleDxgkFlip` (cria novo present por Flip quando não há Present_Start na thread) [CÓDIGO :480-548]. Algoritmo mínimo: habilitar DxgKrnl (IDs 0xAB, 0xD7, 0xA6, 0xA8, 0xFC, 0xB8) e, por thread, abrir um present "Other" no primeiro desses eventos que não pertença a um Present_Start DXGI/D3D9 em curso; encerrá-lo no `Present_Info` (0xB8) da mesma thread. SwapChainAddress = 0 (ou `VidPnSourceId<<32|LayerIndex` em MPO, :962-976). **[PENDENTE]** quais eventos cada driver Vulkan/GL emite por quadro; drivers NVIDIA/AMD/Intel com "present em swap chain DXGI" (layered) já geram eventos DXGI e caem na fase 1.

### 2.3 Fase 2 — exibição (DxgKrnl + Win32k + DWM)

Funções de referência em `PD/PresentMonTraceConsumer.cpp`: `HandleDxgkBlt` :440, `HandleDxgkFlip` :480, `HandleDxgkQueueSubmit` :561, `HandleDxgkQueueComplete` :628, `FindPresentBySubmitSequence` :690, `HandleDxgkMMIOFlip` :718, `HandleDxgkSyncDPC` :742, `HandleDxgkPresentHistory` :768, `HandleDxgkPresentHistoryInfo` :858, `HandleDXGKEvent` :890, `HandleWin32kEvent` :1613, `HandleDWMEvent` :1875, `CompletePresent` :2166, `RuntimePresentStop` :2714.

**PresentMode** (transições):
- Blit_Info → `Hardware: Legacy Copy to front buffer` (tearing=1) ou, se `bRedirectedPresent`, `Composed: Copy with CPU GDI`.
- PresentHistory(_Detailed)_Start: modo Copy-to-front → `Composed: Copy with GPU GDI`; modo desconhecido → `Composed: Flip` (Model `REDIRECTED_COMPOSITION` é descartado; `REDIRECTED_GDI` ignorado).
- Flip_Info / FlipMultiPlaneOverlay_Info → `Hardware: Legacy Flip` (FlipInterval 0 e sem MMIOFlip ⇒ tearing).
- Win32k TokenCompositionSurfaceObject → `Composed: Flip`; TokenStateChanged=InFrame com `IndependentFlip=1`, MMIOFlip sobre Composed_Flip ou IndependentFlip_Info → `Hardware: Independent Flip`.
- VSyncDPCMultiPlane/HSync com >1 plano ativo sobre iFlip/Composed_Flip → `Hardware Composed: Independent Flip`.
Strings exatas para CSV [CÓDIGO PM/CsvOutput.cpp:28-35].

**Momento de exibição (ScreenTime)**:
1. QueuePacket_Start (MMIOFLIP=3, SOFTWARE=7 ou `bPresent`) associa `SubmitSequence` ao present da thread.
2. Legacy Flip: `VSyncDPC_Info.FlipFenceId>>32 == SubmitSequence` ⇒ ScreenTime; ou `MMIOFlip_Info` com `Flags & FlipImmediate` ⇒ ScreenTime + tearing; ou `MMIOFlipMultiPlaneOverlay_Info` com `FlipEntryStatusAfterFlip ∉ {WaitVSync, WaitHSync}`; ou `QueuePacket_Stop` se não espera flip.
3. Independent Flip: `VSync/HSyncDPCMultiPlane_Info.FlipSubmitSequence[i]>>32` casa ⇒ ScreenTime.
4. Composed (DWM): o present do app entra em "esperando DWM" (SURFACEUPDATE, GetPresentHistory, PresentHistory_Info); o próximo Flip na thread do DWM (`SCHEDULE_PRESENT_Start` dá PID/TID) adota-os como `DependentPresents`; quando o flip do DWM recebe ScreenTime, os dependentes também recebem.
5. Descartado: Win32k `Discarded` sem InFrame anterior; InFrame de um present mais novo da mesma janela descarta o anterior sem ScreenTime; BlitCancel; Result ocluso.

**Métricas** [CÓDIGO MC/MetricsCalculatorDisplay.cpp:14-48, 203-205; MC/SwapChainState.cpp:8-108]: exibido = estado `Presented` com ScreenTime; `MsUntilDisplayed = ScreenTime − PresentStart`; `MsBetweenDisplayChange = ScreenTime − últimoScreenTimeExibido` (mesma swap chain); não exibido ⇒ 0, escrito como `NA` no CSV [CÓDIGO PM/CsvOutput.cpp:964-989].

**Ordenação e perdas**: completar e emitir presents **em ordem de PresentStart por swap chain** (fila de reordenação); presents não completados quando o anel de 2048 dá a volta são "perdidos" [CÓDIGO PD/PresentMonTraceConsumer.hpp:322; .cpp:2639-2650]; a primeira conclusão descarta presents anteriores possivelmente desalinhados [CÓDIGO :2166-2180].

---

## 3. Contratos P/Invoke (C#)

Implementado e compilado em `/tmp/etwproto/Interop.cs` e `Session.cs`. Tamanhos x64 conferidos manualmente contra os headers do SDK (asserção `LayoutCheck.Assert()` no início — **[PENDENTE]** rodar no Windows):

| Struct | Tamanho x64 | Campos-chave (offset) |
|---|---|---|
| `WNODE_HEADER` | 48 | BufferSize@0, Guid@24, ClientContext@40 (1=QPC), Flags@44 |
| `EVENT_TRACE_PROPERTIES` | 120 | BufferSize(KB)@48, Min/MaxBuffers@52/56, LogFileMode@64, FlushTimer@68, EventsLost@88, LogBuffersLost@96, RealTimeBuffersLost@100, LoggerNameOffset@116 |
| `EVENT_TRACE_PROPERTIES` + nome | 120 + 2×260 | `LoggerNameOffset = 120`; `Wnode.BufferSize = sizeof(total)` (igual ao `TraceProperties` do PresentMon [CÓDIGO PD/PresentMonTraceSession.cpp:27-29]) |
| `EVENT_TRACE_LOGFILEW` | 448 | LoggerName@8, ProcessTraceMode@28, LogfileHeader@120 (280 B), EventRecordCallback@424, Context@440 |
| `TRACE_LOGFILE_HEADER` | 280 | PointerSize@44, CpuSpeedInMHz@52, PerfFreq@256, StartTime@264, ReservedFlags@272 (tipo de relógio) |
| `EVENT_HEADER` | 80 | Flags@4, ThreadId@8, ProcessId@12, TimeStamp@16, ProviderId@24, EventDescriptor@40 (Id u16, Version u8, Channel, Level, Opcode, Task u16, Keyword u64) |
| `EVENT_RECORD` | 112 | UserDataLength@86, UserData@96, UserContext@104 |
| `ENABLE_TRACE_PARAMETERS` | 48 | Version@0 (=2), EnableProperty@4, SourceId@12, EnableFilterDesc@32, FilterDescCount@40 |
| `EVENT_FILTER_DESCRIPTOR` | 16 | Ptr u64, Size u32, Type u32 |

Assinaturas (advapi32 salvo indicação):
```csharp
[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
static extern unsafe int StartTraceW(out ulong session, string name, EVENT_TRACE_PROPERTIES_EX* p);
[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
static extern unsafe int ControlTraceW(ulong session, string? name, EVENT_TRACE_PROPERTIES_EX* p, uint code);
[DllImport("advapi32.dll", ExactSpelling = true)]
static extern unsafe int EnableTraceEx2(ulong session, Guid* provider, uint controlCode, byte level,
    ulong anyKeyword, ulong allKeyword, uint timeoutMs, ENABLE_TRACE_PARAMETERS* p);
[DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
static extern unsafe ulong OpenTraceW(EVENT_TRACE_LOGFILEW* logfile);   // INVALID = ulong.MaxValue
[DllImport("advapi32.dll", ExactSpelling = true)]
static extern unsafe int ProcessTrace(ulong* handles, uint count, long* start, long* end);
[DllImport("advapi32.dll", ExactSpelling = true)] static extern int CloseTrace(ulong h);
[DllImport("tdh.dll", ExactSpelling = true)]
static extern unsafe int TdhGetEventInformation(EVENT_RECORD* e, uint n, void* ctx, byte* buf, uint* size);
// Callback: [UnmanagedCallersOnly] static void Cb(EVENT_RECORD* r); campo: delegate* unmanaged<EVENT_RECORD*, void>
```

Constantes: `WNODE_FLAG_TRACED_GUID 0x00020000` · `EVENT_TRACE_REAL_TIME_MODE 0x100` · `PROCESS_TRACE_MODE_REAL_TIME 0x100` · `PROCESS_TRACE_MODE_RAW_TIMESTAMP 0x1000` · `PROCESS_TRACE_MODE_EVENT_RECORD 0x10000000` · `EVENT_CONTROL_CODE_DISABLE/ENABLE/CAPTURE_STATE 0/1/2` · `EVENT_TRACE_CONTROL_QUERY 0`, `STOP 1` · `TRACE_LEVEL_INFORMATION 4`, `VERBOSE 5` · `ENABLE_TRACE_PARAMETERS_VERSION_2 2` · `EVENT_ENABLE_PROPERTY_IGNORE_KEYWORD_0 0x10` · `EVENT_FILTER_TYPE_EVENT_ID 0x80000200` · `EVENT_HEADER_FLAG_32_BIT_HEADER 0x20` · `ERROR_ACCESS_DENIED 5`, `ERROR_ALREADY_EXISTS 183`, `ERROR_INSUFFICIENT_BUFFER 122`.

Sequência (espelha `PMTraceSession::Start/Stop` [CÓDIGO PD/PresentMonTraceSession.cpp:475-596, 598-643]):
1. `StartTraceW` com `ClientContext=1`, `Flags=WNODE_FLAG_TRACED_GUID`, `LogFileMode=EVENT_TRACE_REAL_TIME_MODE`. Se `183` → `ControlTraceW(0, nome, props, STOP)` (sessão órfã) e repetir — o PresentMon expõe isso como `--stop_existing_session` [DOC README-ConsoleApplication.md:47-49].
2. `EnableTraceEx2` por provedor com filtro de IDs (bloco `EVENT_FILTER_EVENT_ID {FilterIn=1, Reserved=0, Count, Events[]}`; pode ser liberado após a chamada).
3. `OpenTraceW` com `LoggerName`, `ProcessTraceMode = REAL_TIME | EVENT_RECORD | RAW_TIMESTAMP`, `Context = GCHandle`. **Importante:** sem `RAW_TIMESTAMP` o ETW converte `TimeStamp` para FILETIME [DOC EVENT_TRACE_LOGFILEW; CÓDIGO :522].
4. Relógio: `LogfileHeader.ReservedFlags` (1=QPC → freq = `PerfFreq`; 2=system time → 10⁷; 3=ciclos → `CpuSpeedInMHz×10⁶`) [CÓDIGO :554-570]. `EVENT_HEADER.TimeStamp` fica no mesmo domínio que `Stopwatch.GetTimestamp()`.
5. `ProcessTrace` em thread dedicada (bloqueia). Callback: rápido, sem alocação pesada, sem exceção atravessando (try/catch), sem tocar a UI.
6. Parada: `ControlTraceW(handle, null, props, QUERY)` para `EventsLost`/buffers perdidos → `STOP` → `CloseTrace` → `Join`.

Payload: `UserData`/`UserDataLength`. Estratégia do protótipo (`Tdh.cs`): na 1ª ocorrência de (Provider, Id, Version, 32/64 bits) chamar `TdhGetEventInformation`, percorrer `TopLevelPropertyCount`@104 e `EVENT_PROPERTY_INFO[24 B]`@112 (Flags@0, NameOffset@4, InType@8, count@16, length@18), somando tamanhos fixos (POINTER = 4 se `EVENT_HEADER_FLAG_32_BIT_HEADER`, BOOLEAN = 4) até o 1º campo variável; depois leitura direta por offset (custo ~zero). Campos após arrays (VSyncDPCMultiPlane) exigem cálculo por evento (fase 2).

---

## 4. Permissões e limites

- **Privilégio:** `StartTrace` exige administrador, membro de **Performance Log Users** ou serviço LocalSystem/LocalService/NetworkService; NT Kernel Logger só admin/LocalSystem [DOC StartTraceW, verificado 26/11/2026]. App elevado resolve; alternativa sem UAC: usuário no grupo Performance Log Users (exige logoff). `Kernel-Process` pode falhar com acesso negado — tolerar como o PresentMon [CÓDIGO :813-815].
- **Nome único:** `CataCarnica-FrameCapture` (nomes são globais e case-insensitive [DOC README-ConsoleApplication.md:47]). Uma sessão por vez dentro do app.
- **Sessão órfã:** sessões em tempo real sobrevivem ao processo. Tratar: (a) ao iniciar o app, `ControlTrace STOP` por nome; (b) `183` no Start → parar e repetir; (c) `ProcessExit`, `UnhandledException`, `Application.Exit` e `SessionEnding` do WPF chamam `Stop()`; (d) diagnóstico manual: `logman query -ets` / `logman stop CataCarnica-FrameCapture -ets`.
- **Limite global:** o Windows tem número limitado de sessões simultâneas (64 por padrão) [DOC "Event Tracing Sessions" — **não reverificado nesta sessão**].
- **Buffers:** PresentMon usa 64 KB × 256–1024 buffers (16–64 MiB) por rastrear tudo [CÓDIGO :498-501]. Fase 1 (≤ 2 eventos/quadro): 64 KB × 32–256 basta. Entrega em tempo real ocorre quando o buffer enche ou no `FlushTimer` (1 s) — com pouco tráfego a UI pode atrasar até 1 s; `EVENT_TRACE_USE_MS_FLUSH_TIMER (0x10)` permite flush em ms [DOC Logging Mode Constants — **[PENDENTE]** validar].
- **CPU:** fase 1 a 500 FPS ≈ 1.000 eventos/s → desprezível. Fase 2 soma QueuePacket, VSyncDPC por vblank por monitor (ex.: 240 Hz × 2) e Win32k/DWM → alguns milhares/s; ainda baixo, mas monitorar `EventsLost`.

## 5. Seleção do processo, UWP/Xbox e anti-cheat

- **Lista principal (recomendada): "quem está apresentando agora"** — a sessão roda sem filtro de PID e agrega Present_Start por PID nos últimos 3 s; mostra nome, ícone, FPS estimado. Excluir `dwm.exe` e o próprio app. Resolve janelas hospedadas por outro processo.
- **Lista secundária:** `EnumWindows` + `IsWindowVisible` + sem `WS_EX_TOOLWINDOW` + sem dono + `GetWindowThreadProcessId`; ícone via `SHGetFileInfo`/`ExtractAssociatedIcon` do caminho obtido com `QueryFullProcessImageName` (abrir só com `PROCESS_QUERY_LIMITED_INFORMATION`).
- **UWP:** a janela visível pertence a `ApplicationFrameHost.exe`, mas o Present vem do processo do jogo — por isso a lista por eventos ETW é a correta. **Xbox/Game Pass (GDK):** processos Win32 comuns em `WindowsApps`/`XboxGames`; o caminho pode negar acesso → mostrar só o nome. **[PENDENTE]** validar com 1 jogo UWP e 1 Game Pass.
- **Anti-cheat:** o consumidor ETW é passivo — não abre handle com leitura de memória, não injeta DLL, não usa overlay/hook. É o mesmo mecanismo de Intel PresentMon, CapFrameX, NVIDIA FrameView. Não há declaração oficial de EAC/BattlEye/Vanguard sobre consumidores ETW encontrada; relatos de banimento por PresentMon não foram localizados **[PENDENTE]**. Precaução: nunca usar `Process.MainModule`/`OpenProcess(PROCESS_VM_READ)` no PID do jogo.

## 6. Métricas ao vivo e gravação

- **Pipeline:** callback ETW → rastreador (mesma thread) → `FrameRow` → (a) anel de 16.384 entradas `(t, ms)` e (b) fila para gravação CSV em thread própria. UI WPF (`DispatcherTimer` 4–10 Hz) lê `Snapshot()` sob lock curto.
- **FPS (janela 1 s):** `1000 × N ÷ Σ MsBetweenPresents` dos quadros com `t ≥ agora − 1 s` (mesma fórmula de `MetricasQuadros.FormulaFpsMedio`).
- **Frametime atual:** último `MsBetweenPresents` (mostrar também a mediana dos últimos 0,5 s para leitura estável).
- **1% low móvel (10 s):** `k = max(1, ⌈N/100⌉)`; `1000 × k ÷ soma dos k maiores` — idêntico a `MetricasQuadros.KLow`/`FormulaLow`, para coincidir com o pós-processamento.
- **Gráfico:** decimar o anel com `ComparacaoAB.Decimar(serie, larguraPixels)` já existente.
- **Rótulos honestos:** fase 1 mede **cadência de Present** (o que o jogo entrega), não o que chega à tela; com Frame Generation (DLSS FG) os quadros gerados passam pelo DXGI e entram na contagem; com geração no driver (AFMF) não entram **[PENDENTE]**.
- **CSV fase 1** (cabeçalho do PresentMon 2.6.0 com `--no_track_display --no_track_gpu --no_track_input`, unidade padrão ms [CÓDIGO PM/CsvOutput.cpp:389-525; PM/CommandLine.cpp:633-636]):
  `Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,TimeInMs,MsBetweenSimulationStart,MsBetweenPresents,MsInPresentAPI,MsRenderPresentLatency,CPUStartTimeInMs,MsBetweenAppStart,MsCPUBusy,MsCPUWait`
  Formatação: SwapChain `0x%llX` (hex sem zeros à esquerda) [CÓDIGO PM/CsvOutput.cpp:905], números com ponto (`InvariantCulture`), `NA` em `MsBetweenSimulationStart` e `MsRenderPresentLatency` (sem DxgKrnl). O importador detecta `V2Unificado` (tem `MsBetweenPresents` e `MsBetweenAppStart`) e já trata `NA` como ausente.
- **CSV fase 2:** inserir `AllowsTearing,PresentMode` após `PresentFlags`, `MsBetweenDisplayChange` após `MsBetweenPresents`, `MsUntilDisplayed` após `MsRenderPresentLatency`, e `MsAnimationError,AnimationTime,MsFlipDelay` após `MsCPUWait` (podem ir como `NA`).

## 7. Riscos

| Risco | Prob. | Impacto | Mitigação |
|---|---|---|---|
| Layout de struct errado → crash nativo | média | alto | `LayoutCheck.Assert()` + teste de fumaça no Windows; só x64 |
| Mudança de payload em atualização do Windows | baixa | médio | leitura por nome TDH com cache por (Id, Version); campo ausente ⇒ evento ignorado e contador de aviso |
| Jogo 32 bits (ponteiro 4 B) | média | médio | `EVENT_HEADER_FLAG_32_BIT_HEADER` no cálculo de offset (já no protótipo) |
| Sessão órfã após crash | média | baixo | STOP por nome ao iniciar e no `183` |
| Perda de eventos (buffers) | baixa (fase 1) | médio | `ControlTrace QUERY` a cada 1 s; exibir aviso se `EventsLost > 0` |
| Fase 2 diverge do PresentMon (MPO, VRR, multi-monitor, DWM) | alta | médio | adiar; validar contra PresentMon em A/B por cenário; rotular "experimental" |
| Vulkan/OpenGL sem eventos de runtime | média | médio | fase 1b; mensagem "API sem eventos de runtime — medição indisponível" |
| Exceção no callback derruba o processo | baixa | alto | try/catch total no `[UnmanagedCallersOnly]` |
| Anti-cheat | baixa | alto | ETW passivo; sem handles de leitura; documentar |
| Usuário sem admin | média | médio | mensagem clara + opção Performance Log Users |

## 8. Plano de testes no Windows 11

1. **Estrutura:** rodar o protótipo uma vez com `LayoutCheck.Assert()`; logar `PerfFreq`, `ReservedFlags` (esperado 1), e um dump de `TdhCache` para DXGI 42/43 e D3D9 1/2 (nomes, offsets, ordem) → fecha o [PENDENTE] de offsets.
2. **Privilégios:** não elevado → esperado `5`; elevado → OK; usuário em Performance Log Users → OK e Kernel-Process `5` tolerado.
3. **Órfã:** iniciar, matar pelo Gerenciador de Tarefas, `logman query -ets` mostra a sessão; reabrir → caminho `183` → sucesso.
4. **A/B de exatidão:** jogo DX11, DX12 e DX9 32 bits; PresentMon 2.6.0 em paralelo (`--session_name PMRef --process_name jogo.exe --no_track_display --no_track_gpu --no_track_input --output_file ref.csv`) e nossa captura; importar os dois e comparar no `ComparacaoAB`. Critério: nº de quadros por swap chain ±1, FPS médio ±0,5 %, P99 e 1% low ±1 %.
5. **Cadências sintéticas:** app de teste próprio com DXGI a 60/144 FPS fixos e V-Sync on/off; `MsBetweenPresents` médio ≈ 16,667/6,944 ms.
6. **Vulkan/OpenGL:** registrar se aparecem eventos DXGI (modo layered) ou só DxgKrnl → decide a fase 1b.
7. **UWP / Game Pass:** confirmar PID listado pela lista "apresentando agora" e nome/ícone.
8. **Carga:** jogo leve a 500+ FPS por 10 min: CPU do app < 1 % de um núcleo, `EventsLost = 0`, memória estável.
9. **Encerramento:** fechar o jogo no meio (ProcessStop) e fechar o app (sessão some do `logman query -ets`).
10. **Fase 2 (quando houver):** janela, tela cheia exclusiva, borderless (iFlip), MPO, VRR/G-Sync, 2 monitores; comparar `PresentMode` e `MsBetweenDisplayChange` com PresentMon padrão.

## 9. Protótipo de compilação

`/tmp/etwproto/` — `EtwProto.csproj` (net10.0-windows, x64, `AllowUnsafeBlocks`, `EnableWindowsTargeting`, `TreatWarningsAsErrors`), `Interop.cs` (structs/constantes/P/Invoke), `Session.cs` (Start com tratamento de órfã, filtro por ID, OpenTrace/ProcessTrace em thread, Query, Stop), `Tdh.cs` (cache de offsets), `Program.cs` (rastreador fase 1, `LiveMetrics`, `CsvV2Writer`).
Resultado: `dotnet build -c Release` (SDK 10.0.404) → **Build succeeded, 0 Warning(s), 0 Error(s)**. Não executado (Linux; e por instrução). Não é código do produto: servirá de rascunho para `CataCarnica.Core/Games/Captura/`.

## 10. Fontes

- PresentMon v2.6.0 (MIT), commit `e13fce6acdb55a808fd8318175a56863e532d95f`: https://github.com/GameTechDev/PresentMon/tree/v2.6.0
  - `PresentData/PresentMonTraceSession.cpp` (sessão, keywords, filtros, relógio) · `PresentData/PresentMonTraceConsumer.cpp/.hpp` (máquina de estados) · `PresentData/TraceConsumer.cpp` (TDH) · `PresentData/ETW/*.h` (GUIDs, IDs, keywords, enums) · `IntelPresentMon/CommonUtilities/mc/*.cpp` (fórmulas) · `PresentMon/CsvOutput.cpp`, `PresentMon/OutputThread.cpp`, `PresentMon/CommandLine.cpp` (CSV) · `README-ConsoleApplication.md` (opções de sessão).
- StartTraceW (permissões, `ERROR_ALREADY_EXISTS`): https://learn.microsoft.com/windows/win32/api/evntrace/nf-evntrace-starttracew (consultado 26/11/2026)
- EnableTraceEx2 (MatchAnyKeyword 0 = todas): https://learn.microsoft.com/windows/win32/api/evntrace/nf-evntrace-enabletraceex2 (consultado 26/11/2026)
- EVENT_TRACE_LOGFILEW (`PROCESS_TRACE_MODE_RAW_TIMESTAMP`): https://learn.microsoft.com/windows/win32/api/evntrace/ns-evntrace-event_trace_logfilew (consultado 26/11/2026)
- EVENT_TRACE_PROPERTIES, ControlTraceW, OpenTraceW, ProcessTrace, ENABLE_TRACE_PARAMETERS, EVENT_FILTER_EVENT_ID, EVENT_RECORD, TdhGetEventInformation, WNODE_HEADER, Logging Mode Constants, Event Tracing Sessions: https://learn.microsoft.com/windows/win32/etw/ (referência de layout; não reverificadas página a página nesta sessão).
- Código local: `src/CataCarnica.Core/Games/ImportadorPresentMon.cs` (detecção de esquema), `MetricasQuadros.cs` (R-8, 1% low), `ComparacaoAB.cs` (`Decimar`).
