# S — Sensores em tempo real com código próprio (v2)

Pesquisa de 26/11/2026. Restrições: nada de biblioteca de terceiros de código aberto no produto (LibreHardwareMonitor, OpenHardwareMonitor, PawnIO, WinRing0), nenhum driver de kernel. Só APIs do Windows e DLLs oficiais que vêm com o driver de vídeo, chamadas por P/Invoke escrito por nós. Headers e código aberto foram lidos **apenas para extrair fatos de interface**.

Marcas: **[DOC]** documentação oficial · **[HEADER]** conferido no header oficial (versão abaixo) · **[RELATO]** comunidade/fórum/experiência, sem confirmação oficial · **[PENDENTE]** precisa de teste no Windows físico.

## 1. Resumo

1. **NVIDIA (NVML)** é a fonte mais simples e estável. Temperatura do núcleo, hotspot (`NVML_TEMPERATURE_GPU_MAX`, novo no header 13.x), clocks, potência, ventoinha (% e RPM), uso e VRAM. GeForce tem "Limited Support" [HEADER]: cada chamada pode voltar `NVML_ERROR_NOT_SUPPORTED`, então tratar sensor a sensor. Não usar NVAPI (o hotspot da NVAPI é privado).
2. **AMD**: recomendar **ADLX** (`amdadlx64.dll`) por *vtable* C chamada com ponteiros de função `delegate* unmanaged[Stdcall]`. É viável em C# puro e expõe hotspot, potência total da placa, RPM e uso. O ADL legado (`atiadlxx.dll`) fica só como plano B: `ADL2_New_QueryPMLogData_Get` foi **descontinuada no ADL 18.1** [HEADER/DOC].
3. **Intel (IGCL)**: `ControlLib.dll` é viável (API C plana com structs versionadas). Exige `CTL_INIT_FLAG_USE_LEVEL_ZERO` para telemetria [HEADER]. Em iGPU muitos sensores voltam `UNSUPPORTED_FEATURE` [RELATO].
4. **Genérico (qualquer GPU)**: PDH `\GPU Engine(*)\Utilization Percentage` e `\GPU Adapter Memory(*)\Dedicated Usage`, agrupados por LUID e casados com o DXGI que a v1 já usa. `D3DKMTQueryStatistics` foi rejeitado: struct enorme do WDK e o PDH já cobre.
5. **CPU**: uso e frequência efetiva via PDH `Processor Information`; identificação via `X86Base.CpuId` + `GetLogicalProcessorInformationEx`. **Não existe temperatura de CPU sem driver.** O que existe é a "zona térmica ACPI", que deve aparecer com esse nome.
6. **Memória**: `GlobalMemoryStatusEx`, PDH `\Memory\*` e SMBIOS tipo 17 (`GetSystemFirmwareTable 'RSMB'`, sem admin [DOC]).
7. **Discos**: temperatura via `IOCTL_STORAGE_QUERY_PROPERTY` + `StorageDeviceTemperatureProperty` (=52) com handle de acesso 0 (esperado sem admin, [PENDENTE]). SMART NVMe (log 0x02) via `StorageDeviceProtocolSpecificProperty` (=50); a necessidade de admin é [PENDENTE]. Atividade via PDH `PhysicalDisk`.
8. **Bateria**: `GetSystemPowerStatus` mais `IOCTL_BATTERY_QUERY_STATUS` (mW, mV, mWh). **Rede**: PDH `Network Interface`.
9. **Ventoinhas e tensões da placa-mãe: indisponível.** Não há WMI documentado por ASUS, MSI ou Gigabyte. O WMI da ASUS usado pelo Linux é engenharia reversa e tem BIOS que **param ventoinhas** sob polling [RELATO]. `Win32_Fan`/`Win32_TemperatureProbe` não trazem leitura ao vivo [DOC].
10. Os blocos P/Invoke da §4 **compilaram** em protótipo `net10.0-windows` (`/tmp/proto`, `TreatWarningsAsErrors`). Os tamanhos das structs NVML, ADL e IGCL foram conferidos com `_Static_assert` do clang contra os headers oficiais (só compilação, nada executado).

### Versões conferidas

| Fonte | Versão/commit | URL |
|---|---|---|
| `nvml.h` | NVML 13.5.37 (`NVML_API_VERSION 13`), via go-nvml 06c6f88 (25/11/2026) | https://github.com/NVIDIA/go-nvml/blob/main/gen/nvml/nvml.h |
| ADL SDK | ADL 18.1 (headers 84c881c, 11/04/2025) | https://github.com/GPUOpen-LibrariesAndSDKs/display-library |
| ADLX | 2.0.0.125 (32b5a74, 21/09/2026) | https://github.com/GPUOpen-LibrariesAndSDKs/ADLX |
| IGCL | `igcl_api.h` 1db55c3 (28/10/2026), `CTL_IMPL_VERSION` 1.1 | https://github.com/intel/drivers.gpu.control-library |
| Win32 (fatos de layout) | mingw-w64 1c6b06b (26/11/2026): `winioctl.h`, `pdh.h`, `pdhmsg.h`, `poclass.h`, `winnt.h` | https://github.com/mingw-w64/mingw-w64 |
| SMBIOS tipo 17 | dmidecode 0aa2887 (24/11/2026), só offsets | https://git.savannah.gnu.org/cgit/dmidecode.git |

## 2. Matriz de decisão

| Sensor | Fonte | Admin? | Assinatura/constante-chave | Falha conhecida | Teste a executar | Decisão |
|---|---|---|---|---|---|---|
| GPU NVIDIA temp. núcleo | NVML | não [RELATO] | `nvmlDeviceGetTemperatureV`, `nvmlTemperature_v1 = 0x0100000C`, sensor 0 | `ARGUMENT_VERSION_MISMATCH`/símbolo ausente em driver antigo → cair para `nvmlDeviceGetTemperature` (DEPRECATED 13.0) | S-N1: driver atual e antigo; comparar com o Gerenciador de Tarefas | **adotar** |
| GPU NVIDIA hotspot | NVML | não | `NVML_TEMPERATURE_GPU_MAX = 1` ("hottest part of the GPU die") [HEADER] | driver anterior ao 13.x → `INVALID_ARGUMENT`/`NOT_SUPPORTED` [PENDENTE] | S-N2: RTX 30/40/50 | **adotar se suportado** |
| GPU NVIDIA temp. memória | NVML field | não | `nvmlDeviceGetFieldValues`, `NVML_FI_DEV_MEMORY_TEMP = 82` | em GeForce costuma vir `NOT_SUPPORTED` [RELATO] | S-N3 | tentar; ocultar |
| GPU NVIDIA clocks | NVML | não | `nvmlDeviceGetClockInfo` `GRAPHICS=0, SM=1, MEM=2, VIDEO=3` (MHz) | "Fermi or newer fully supported" [HEADER] | S-N4 | **adotar** |
| GPU NVIDIA potência | NVML | não | `nvmlDeviceGetPowerUsage` (mW) | GPU de notebook pode voltar `NOT_SUPPORTED` [RELATO] | S-N5 | **adotar** |
| GPU NVIDIA ventoinha | NVML | não | `nvmlDeviceGetNumFans` + `nvmlDeviceGetFanSpeed_v2` (% do máximo); RPM: `nvmlDeviceGetFanSpeedRPM` | sem ventoinha/notebook → `NOT_SUPPORTED` [HEADER] | S-N6 | **adotar** |
| GPU NVIDIA uso/VRAM | NVML | não | `nvmlDeviceGetUtilizationRates`; `nvmlDeviceGetMemoryInfo_v2` (`0x02000028`) | período de amostra entre 1/6 s e 1 s [HEADER] | S-N7: comparar com PDH | **adotar** |
| GPU AMD (todos) | ADLX | não [RELATO] | `ADLXInitialize(ADLX_FULL_VERSION, &sys)`; `GetCurrentGPUMetrics` = slot 18 | Adrenalin antigo sem `amdadlx64.dll` → plano B ADL | S-A1: RX 6000/7000/9000 | **adotar** |
| GPU AMD (plano B) | ADL PMLog | não; código `-23` existe | `ADL2_New_QueryPMLogData_Get` (descontinuada), índices 8/27/9/1/23/14/19 | descontinuada; inexistente em APU antiga [RELATO] | S-A2 | fallback |
| GPU Intel Arc/Xe | IGCL | não; `INSUFFICIENT_PERMISSIONS` existe | `ctlInit` + `USE_LEVEL_ZERO`; `ctlTemperatureGetState`, `ctlFrequencyGetState`, `ctlPowerGetEnergyCounter` (µJ/µs) | sem loader Level Zero → `0x40000019`; iGPU sem temperatura [RELATO] | S-I1: Arc + iGPU | **adotar (Arc)** |
| GPU qualquer: uso | PDH | não | `\GPU Engine(*)\Utilization Percentage` por `luid`/`engtype` | coleta cara com muitos processos [RELATO] | S-G1: medir ms/coleta | **adotar** |
| GPU qualquer: memória | PDH | não | `\GPU Adapter Memory(*)\Dedicated Usage`, `Shared Usage` (bytes) | iGPU tem dedicated ≈ 0 | S-G2 | **adotar** |
| GPU memória (kernel) | `D3DKMTQueryStatistics` (gdi32) | não | struct do WDK `d3dkmthk.h` | layout grande/variável | — | **rejeitar** |
| CPU uso total/por núcleo | PDH | não | `\Processor Information(*)\% Processor Utility` (`PDH_FMT_NOCAP100`) e `% Processor Time` | Utility passa de 100% [DOC v1] | S-C1: vs Gerenciador de Tarefas | **adotar** |
| CPU frequência efetiva | PDH | não | `Processor Frequency` × `% Processor Performance` / 100 | `CurrentMhz` do powrprof tende a ficar fixo no clock base [RELATO] | S-C2: carga e ociosidade | **adotar PDH**; powrprof só para MaxMhz |
| CPU identificação | `X86Base.CpuId`, `GetLogicalProcessorInformationEx` | não | folhas 0, 1, 0x80000002–4; `RelationProcessorCore = 0` | ARM64: `X86Base.IsSupported == false` | S-C3 | **adotar** |
| "Temperatura" ACPI | PDH | não [RELATO] | `\Thermal Zone Information(*)\Temperature` (K), `High Precision Temperature` (0,1 K) | zona estática ou da placa, não da CPU | S-C4 | adotar **rotulado "zona térmica ACPI"** |
| "Temperatura" ACPI WMI | `MSAcpi_ThermalZoneTemperature` (root\WMI) | **sim** [RELATO] | `CurrentTemperature` em décimos de K | valor fixo (ex.: 27,8 °C) em muitos PCs [RELATO] | S-C5 | rejeitar (PDH equivale, sem admin) |
| RAM uso | `GlobalMemoryStatusEx`, PDH `\Memory\*` | não | `MEMORYSTATUSEX` 64 B | — | S-M1 | **adotar** |
| RAM módulos | SMBIOS tipo 17 | não [DOC] | `GetSystemFirmwareTable('RSMB',0,…)` | VM sem tipo 17; strings "Unknown" | S-M2 | **adotar** (estático) |
| Disco temperatura | `IOCTL_STORAGE_QUERY_PROPERTY` (0x2D1400), propriedade 52 | esperado não (FILE_ANY_ACCESS, acesso 0) [PENDENTE] | `STORAGE_TEMPERATURE_DATA_DESCRIPTOR` 24 B + N×16 B | SATA atrás de RAID/USB → `ERROR_NOT_SUPPORTED`/`INVALID_FUNCTION`; `0x8000` = não reportado | S-D1: NVMe, SATA, USB; com e sem admin | **adotar** |
| Disco SMART NVMe | propriedade 50, `ProtocolTypeNvme=3`, `NVMeDataTypeLogPage=2`, log 2 | [PENDENTE] (pode exigir admin) | `STORAGE_PROTOCOL_SPECIFIC_DATA` 40 B, offset 40, tamanho 512 | driver de terceiros (Intel RST, Samsung) ignora | S-D2 | tentar; degradar |
| Disco atividade | PDH | não | `\PhysicalDisk(*)\% Idle Time`, `Disk Read Bytes/sec`, `Disk Write Bytes/sec` | `% Disk Time` passa de 100% | S-D3 | **adotar** (100 − Idle) |
| Bateria | `GetSystemPowerStatus`; `IOCTL_BATTERY_QUERY_STATUS` (0x29404C) | não [RELATO] | `BATTERY_STATUS` 16 B (mW, mV, mWh) | desktop: flag 128 = sem bateria | S-B1: notebook | **adotar** |
| Rede | PDH | não | `\Network Interface(*)\Bytes Received/sec`, `Bytes Sent/sec` | nomes com `(`→`[` [RELATO] | S-R1 | adotar (opcional) |
| Ventoinha/tensão da placa | — | — | nenhum WMI documentado | ASUS WMI (engenharia reversa) pode parar ventoinha | — | **indisponível** |

## 3. Notas por fonte

**NVML.** O header indica `%ProgramW6432%\NVIDIA Corporation\NVSMI\` e manda carregar por `LoadLibrary` com esse caminho [HEADER]. Drivers DCH atuais instalam `nvml.dll` em `System32` [RELATO]. Ordem de busca: `System32\nvml.dll` → `NVSMI\nvml.dll`, com `NativeLibrary.SetDllImportResolver`. Se ambos falharem, o provedor fica "indisponível: driver NVIDIA não encontrado". Produtos suportados: Tesla/Quadro "Full", **GeForce "Limited Support"** [HEADER]. Funções marcadas "fully supported devices" (clocks, potência, uso) funcionam em GeForce na prática [RELATO]. Chamar `nvmlInit_v2` uma vez e `nvmlShutdown` no fim. Handles por índice são estáveis durante a sessão. O casamento com DXGI é feito pelo PCI (`nvmlDeviceGetPciInfo_v3`) ou pelo nome. Custo esperado: dezenas a centenas de µs por chamada [RELATO]. Medir em S-N8 com `Stopwatch` (8 chamadas por GPU por tick). Indisponível: código ≠ 0. Mapear `3` → "não suportado por esta GPU", `4` → "sem permissão", `15` → "GPU perdida" (reinicializar o provedor com backoff), `9`/`12` → "driver ausente". **Hotspot via NVAPI (`NvAPI_GPU_ThermChannelGetStatus`) não é público: não usar.**

**AMD — ADLX × ADL.** O ADLX publica interfaces C (`typedef struct IADLX…Vtbl { … }`, `struct IADLXGPU { const Vtbl* pVtbl; }`) [HEADER]. Em C# isso vira `*(nint**)obj` + índice de slot + `delegate* unmanaged[Stdcall]` (no x64 só existe uma convenção). Não precisa de COM, de wrapper C++ nem de DLL nossa. Fluxo: `NativeLibrary.Load("amdadlx64.dll")` → `ADLXInitialize(FULL_VERSION, out sys)` (cdecl) → `sys.GetPerformanceMonitoringServices` (slot 8) → `sys.GetGPUs` (slot 1) → `list.Size`/`list.At` (slots 3/7; `At` devolve `IADLXInterface*`, então fazer `QueryInterface(L"IADLXGPU")`) → por tick, `pms.GetCurrentGPUMetrics(gpu, out m)` (slot 18) → ler slots 4–14 → **`m.Release()` (slot 1) a cada tick**. Sem esse Release, `ADLXTerminate` devolve `ADLX_ORPHAN_OBJECTS` [HEADER]. Na inicialização, `GetSupportedGPUMetrics` (slot 21) e `IsSupportedGPUTemperature/Hotspot/Power/FanSpeed` (slots 6/7/8/10) definem a disponibilidade. Unidades [HEADER]: uso %, clock MHz, temperatura °C (double), potência W, ventoinha RPM, VRAM MB, tensão mV. O ADL legado exige callback de alocação `void* __stdcall (int)` que **o ADL não libera**. Os valores PMLog vêm em inteiros, com temperatura em °C e potência em W [RELATO]; conferir no S-A2. **Recomendação: ADLX primário; ADL só se `amdadlx64.dll` não carregar.**

**Intel IGCL.** O wrapper oficial carrega `ControlLib.dll` com `LOAD_LIBRARY_SEARCH_SYSTEM32` [HEADER, `Source/cApiWrapper.cpp`]. Fazer igual: `NativeLibrary.Load(Path.Combine(Environment.SystemDirectory,"ControlLib.dll"))`. Toda struct começa com `Size` (uint) e `Version` (byte). Preencher `Size = sizeof(T)` e `Version = 0`. `ApplicationUID` é um GUID nosso, fixo. Potência = Δenergy(µJ) / Δtimestamp(µs) = **W** [HEADER]. Na primeira leitura não há valor. Frequência: `ctl_freq_state_t.actual` (MHz) no domínio cujo `ctlFrequencyGetProperties.type == CTL_FREQ_DOMAIN_GPU`. Temperatura: escolher o handle com `type == CTL_TEMP_SENSORS_GPU` (1). Ventoinha: `ctlFanGetState(…, RPM, out v)`, onde `-1` significa "não mensurável" [HEADER]. `ctlGetDeviceProperties` tem struct longa e versionada (`ctl_firmware_version_t`, `ctl_adapter_bdf_t`). Usar o nome e o ID do DXGI e casar pelo `pci_device_id` só quando necessário [PENDENTE]. `ctlPowerTelemetryGet` (struct única com tudo) fica como alternativa em S-I2.

**PDH (comum a GPU/CPU/disco/rede).** Uma única query com todos os contadores e um `PdhCollectQueryData` por tick. Contadores de taxa só valem a partir da 2ª coleta (`PDH_INVALID_DATA`/`CSTATUS_INVALID_DATA` na 1ª). Com curinga na instância, `PdhGetFormattedCounterArrayW` devolve um item por instância [DOC]. Chamar duas vezes: a 1ª com tamanho 0 devolve `PDH_MORE_DATA` e o tamanho em bytes. Instâncias do `GPU Engine` têm a forma `pid_1234_luid_0x00000000_0x0000D1B5_phys_0_eng_0_engtype_3D` [RELATO]. Uso por GPU no estilo do Gerenciador de Tarefas: somar os pids por (`luid`, `engtype`) e tomar o **máximo** entre os engtypes [RELATO]. `luid_0xHIGH_0xLOW` casa com `DXGI_ADAPTER_DESC1.AdapterLuid` (HighPart/LowPart). O `GPU Engine` cresce com o número de processos. Medir a coleta em S-G1. Se passar de ~50 ms, mover esse contador para uma query separada a cada 2 s.

**CPU.** Instâncias de `Processor Information` têm o formato `"grupo,núcleo"` (`0,0`, `0,1`…), mais `_Total` e `0,_Total` [RELATO]. Frequência efetiva por núcleo = `Processor Frequency` (MHz nominal) × `% Processor Performance` / 100 (passa de 100 com turbo). `CallNtPowerInformation(ProcessorInformation=11)` (índice conferido no enum `POWER_INFORMATION_LEVEL` [HEADER]) devolve um `PROCESSOR_POWER_INFORMATION` (24 B) por processador lógico. Usar só `MaxMhz`. CPUID: o vendor sai da folha 0 (EBX, EDX, ECX). Brand string: folhas 0x80000002–4 (48 bytes ASCII, aparar). A folha 1 EAX traz stepping[3:0], model[7:4], family[11:8], extModel[19:16], extFamily[27:20]. Família exibida = family + extFamily quando family = 0xF. Modelo exibido = (extModel<<4) + model quando family ∈ {6, 0xF}. Núcleos e threads: `GetLogicalProcessorInformationEx(RelationProcessorCore)` → cada registro é um núcleo, e `Flags & LTP_PC_SMT` (=1) indica SMT. `EfficiencyClass` separa núcleos P de E em CPU híbrida. Threads = soma dos bits de `GroupMask`.

**Zona térmica ACPI.** `\Thermal Zone Information(*)\Temperature` em Kelvin e `High Precision Temperature` em décimos de K [RELATO]. O nome da instância é o objeto ACPI (`\_TZ.TZ00`, `\_TZ.THRM`). Mostrar sempre "Zona térmica ACPI \_TZ.xxx — não é a temperatura do processador", e ocultar quando o valor ficar constante por 5 min (sensor estático) [RELATO]. `MSAcpi_ThermalZoneTemperature` exige admin [RELATO] e traz a mesma origem: rejeitado.

**SMBIOS tipo 17.** Chamar `GetSystemFirmwareTable('RSMB', 0, null, 0)` → tamanho → buffer. O cabeçalho `RawSMBIOSData` tem 8 B: Used20CallingMethod, Major, Minor, DmiRevision e Length (DWORD). Depois vêm as estruturas, cada uma com `Type` (1 B), `Length` (1 B) e `Handle` (2 B), seguidas da área de strings terminada por `00 00`. Strings são índices de 1 em diante (0 = sem string). Offsets do tipo 17 (conferir `Length` antes de ler):

| Offset | Campo | Tipo | Regra |
|---|---|---|---|
| 0x0C | Size | WORD | 0 = slot vazio; 0xFFFF = desconhecido; bit15=1 → KB, senão MB; 0x7FFF → usar 0x1C |
| 0x0E | Form Factor | BYTE | 0x09 DIMM, 0x0D SODIMM |
| 0x10 / 0x11 | Device Locator / Bank Locator | STRING | nome do slot |
| 0x12 | Memory Type | BYTE | 0x1A DDR4, 0x22 DDR5 |
| 0x15 | Speed (máx. do módulo) | WORD (MT/s) | 0xFFFF → DWORD em 0x54 (se Length ≥ 0x5C) |
| 0x17 / 0x18 / 0x1A | Manufacturer / Serial / Part Number | STRING | serial é dado pessoal: **não exportar** |
| 0x1C | Extended Size | DWORD (MB, bits 30:0) | se Length ≥ 0x20 |
| 0x20 | Configured Memory Speed | WORD (MT/s) | 0xFFFF → DWORD em 0x58 (se Length ≥ 0x5C); exige Length ≥ 0x22 |
| 0x26 | Configured Voltage | WORD (mV) | se Length ≥ 0x28 |

**Disco.** `CreateFileW(@"\\.\PhysicalDriveN", 0, FILE_SHARE_READ|FILE_SHARE_WRITE, 0, OPEN_EXISTING, 0, 0)`. Com acesso 0, o IOCTL só passa se o código for `FILE_ANY_ACCESS`, e `IOCTL_STORAGE_QUERY_PROPERTY` é `CTL_CODE(0x2D, 0x500, METHOD_BUFFERED, FILE_ANY_ACCESS)` = `0x2D1400` [HEADER]. A expectativa é funcionar sem admin [PENDENTE S-D1]. A temperatura do NVMe é documentada para Windows 10+ [DOC]. Index 0 "may indicate a composite value", em °C com sinal [DOC]. Para SMART NVMe, a amostra oficial usa `PropertyId = StorageDeviceProtocolSpecificProperty`, `ProtocolDataOffset = sizeof(STORAGE_PROTOCOL_SPECIFIC_DATA)` e `ProtocolDataLength = sizeof(NVME_HEALTH_INFO_LOG)` (512) [DOC]. A temperatura sai em Kelvin nos bytes 1–2 do log. O documento não fala de permissão: testar sem admin e, se der `ERROR_ACCESS_DENIED`, mostrar "SMART exige administrador". Mapear PhysicalDriveN ↔ instância PDH (`"0 C:"`) pelo número antes do espaço. Ler a temperatura a cada 5 s (não 1 s), porque o IOCTL acorda o disco [RELATO].

**Bateria.** `GetSystemPowerStatus`: `BatteryFlag & 128` = sem bateria, `BatteryLifePercent = 255` = desconhecido. Detalhe por IOCTL, seguindo a amostra oficial "Enumerating Battery Devices": `SetupDiGetClassDevsW(&GUID_DEVICE_BATTERY, null, 0, DIGCF_PRESENT|DIGCF_DEVICEINTERFACE)` → `SetupDiEnumDeviceInterfaces` → `SetupDiGetDeviceInterfaceDetailW` → `CreateFileW(path, GENERIC_READ|GENERIC_WRITE, FILE_SHARE_READ|FILE_SHARE_WRITE, …)` → `IOCTL_BATTERY_QUERY_TAG` (entrada: ULONG timeout 0) → `IOCTL_BATTERY_QUERY_STATUS` (entrada `BATTERY_WAIT_STATUS` com a tag, saída `BATTERY_STATUS`). `Rate` vem em mW com sinal (negativo = descarregando). `0x80000000` = desconhecido [HEADER].

**Ventoinhas/tensões da placa.** O WMI da ASUS (o driver Linux `asus_wmi_sensors`) cobre só cerca de 15 placas AMD de 2017–2019. A própria documentação avisa que BIOS "buggy" podem causar "fans stopping, fans getting stuck at max speed" e que o risco cresce com a frequência de polling [RELATO]. Não há especificação pública da ASUS. MSI e Gigabyte não publicam interface WMI de sensores [RELATO]. `Win32_TemperatureProbe`/`Win32_Fan` vêm do SMBIOS e a Microsoft documenta que `CurrentReading` não é preenchido [DOC]. **Decisão: indisponível.** A UI mantém a importação de TXT do HWMonitor/CPU-Z da v1.

## 4. Blocos P/Invoke (compilados em `/tmp/proto`, net10.0-windows)

Tamanhos x64 conferidos: NVML `Temperature` 12, `Memory_v2` 40, `FieldValue` 40; ADL `AdapterInfo` **1572**, `PMLogDataOutput` 2052; IGCL `InitArgs` 36, `FreqState` 56, `EnergyCounter` 24, `TempProperties` 24, `FreqProperties` 32, `PciState` 32 (`_Static_assert` contra os headers). Storage e bateria foram calculados à mão a partir do `winioctl.h`/`poclass.h`.

```csharp
// NVML — nvml.h 13.5.37. Retorno int: 0 OK, 1 UNINITIALIZED, 2 INVALID_ARGUMENT, 3 NOT_SUPPORTED, 4 NO_PERMISSION,
// 6 NOT_FOUND, 7 INSUFFICIENT_SIZE, 9 DRIVER_NOT_LOADED, 12 LIBRARY_NOT_FOUND, 15 GPU_IS_LOST, 25 ARGUMENT_VERSION_MISMATCH
internal static unsafe partial class Nvml {
    const string Lib = "nvml.dll"; // resolver: System32 → %ProgramW6432%\NVIDIA Corporation\NVSMI
    public const int TEMPERATURE_GPU = 0, TEMPERATURE_GPU_MAX = 1, CLOCK_GRAPHICS = 0, CLOCK_SM = 1, CLOCK_MEM = 2, NAME_V2_LEN = 96;
    public const uint FI_DEV_MEMORY_TEMP = 82, FI_DEV_POWER_INSTANT = 186, FI_DEV_GPU_TEMP = 308; // 308 = temp. com fração (double)
    [StructLayout(LayoutKind.Sequential)] public struct Temperature { public uint version; public int sensorType; public int temperature; }
    public const uint Temperature_v1 = 12u | (1u << 24);            // NVML_STRUCT_VERSION = sizeof | ver<<24
    [StructLayout(LayoutKind.Sequential)] public struct Memory_v2 { public uint version; public ulong total, reserved, free, used; }
    public const uint Memory_v2_ver = 40u | (2u << 24);
    [StructLayout(LayoutKind.Sequential)] public struct Utilization { public uint gpu, memory; }
    [StructLayout(LayoutKind.Sequential)] public struct FanSpeedInfo { public uint version, fan, speed; } // v1 = 12 | 1<<24; speed em RPM
    [StructLayout(LayoutKind.Explicit, Size = 8)] public struct Value { [FieldOffset(0)] public double dVal; [FieldOffset(0)] public int siVal; [FieldOffset(0)] public uint uiVal; [FieldOffset(0)] public ulong ullVal; }
    [StructLayout(LayoutKind.Sequential)] public struct FieldValue { public uint fieldId, scopeId; public long timestamp, latencyUsec; public int valueType, nvmlReturn; public Value value; }
    [LibraryImport(Lib)] public static partial int nvmlInit_v2();
    [LibraryImport(Lib)] public static partial int nvmlShutdown();
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetCount_v2(out uint count);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetName(nint device, byte* name, uint length);       // UTF-8, buffer 96
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetTemperatureV(nint device, Temperature* t);       // t->version e t->sensorType na entrada
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetTemperature(nint device, int sensor, out uint c); // DEPRECATED(13.0): fallback
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetFieldValues(nint device, int count, FieldValue* values);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetClockInfo(nint device, int type, out uint mhz);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetPowerUsage(nint device, out uint milliwatts);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetNumFans(nint device, out uint n);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetFanSpeed_v2(nint device, uint fan, out uint percent);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetFanSpeedRPM(nint device, FanSpeedInfo* info);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetUtilizationRates(nint device, out Utilization u);
    [LibraryImport(Lib)] public static partial int nvmlDeviceGetMemoryInfo_v2(nint device, Memory_v2* m);
    [LibraryImport(Lib)] public static partial nint nvmlErrorString(int result);                                 // const char*
}
```

```csharp
// AMD ADLX 2.0.0.125 — amdadlx64.dll. ADLX_RESULT: 0 OK, 1 ALREADY_ENABLED, 2 ALREADY_INITIALIZED, 3 FAIL, 4 INVALID_ARGS,
// 5 BAD_VER, 6 UNKNOWN_INTERFACE, 7 TERMINATED, 8 ADL_INIT_ERROR, 9 NOT_FOUND, 10 INVALID_OBJECT, 11 ORPHAN_OBJECTS, 12 NOT_SUPPORTED, 14 GPU_INACTIVE
internal static unsafe class Adlx {
    public const ulong FULL_VERSION = (2UL << 48) | (0UL << 32) | (0UL << 16) | 125UL;  // ADLX_MAKE_FULL_VER
    // Exports (cdecl): ADLXInitialize(ulong version, IADLXSystem** sys); ADLXTerminate(); ADLXQueryFullVersion(ulong*)
    // IADLXSystem (SEM Acquire/Release): 0 GetHybridGraphicsType 1 GetGPUs 2 QueryInterface … 8 GetPerformanceMonitoringServices 9 TotalSystemRAM
    // IADLXGPUList: 0 Acquire 1 Release 2 QI 3 Size 4 Empty 5 Begin 6 End 7 At(uint, IADLXInterface**)
    // IADLXGPU: 0 Acquire 1 Release 2 QI 3 VendorId 4 ASICFamilyType 5 Type 6 IsExternal 7 Name(const char**) … 11 TotalVRAM … 18 UniqueId
    // IADLXPerformanceMonitoringServices: 0 Acquire 1 Release 2 QI 3 GetSamplingIntervalRange 4 SetSamplingInterval … 18 GetCurrentGPUMetrics(gpu, out) 21 GetSupportedGPUMetrics(gpu, out)
    // IADLXGPUMetricsSupport: 3 IsSupportedGPUUsage 4 …ClockSpeed 6 …Temperature 7 …HotspotTemperature 8 …Power 9 …TotalBoardPower 10 …FanSpeed 11 …VRAM (adlx_bool*)
    // IADLXGPUMetrics: 3 TimeStamp(long ms) 4 GPUUsage(double %) 5 GPUClockSpeed(int MHz) 6 GPUVRAMClockSpeed(int) 7 GPUTemperature(double °C)
    //   8 GPUHotspotTemperature(double) 9 GPUPower(double W) 10 GPUTotalBoardPower(double W) 11 GPUFanSpeed(int RPM) 12 GPUVRAM(int MB) 13 GPUVoltage(int mV) 14 GPUIntakeTemperature(double)
    public static int CallOut(nint obj, int slot, out nint result) { nint r; var f = (delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)obj)[slot]; int rc = f(obj, &r); result = r; return rc; }
    public static int CallOut2(nint obj, int slot, nint arg, out nint result) { nint r; var f = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)(*(nint**)obj)[slot]; int rc = f(obj, arg, &r); result = r; return rc; }
    public static int GetDouble(nint obj, int slot, out double v) { double r; var f = (delegate* unmanaged[Stdcall]<nint, double*, int>)(*(nint**)obj)[slot]; int rc = f(obj, &r); v = r; return rc; }
    public static int GetInt(nint obj, int slot, out int v) { int r; var f = (delegate* unmanaged[Stdcall]<nint, int*, int>)(*(nint**)obj)[slot]; int rc = f(obj, &r); v = r; return rc; }
    public static long Release(nint obj) => ((delegate* unmanaged[Stdcall]<nint, long>)(*(nint**)obj)[1])(obj);
}
// ADL legado (plano B) — atiadlxx.dll. 0 OK, 1 OK_WARNING, -1 ERR, -2 NOT_INIT, -5 INVALID_ADL_IDX, -8 NOT_SUPPORTED, -10 DISABLED_ADAPTER, -23 NO_ADMINISTRATOR_PRIVILEGES
internal static unsafe partial class Adl {
    const string Lib = "atiadlxx.dll"; public const int MAX_PATH = 256, PMLOG_MAX_SENSORS = 256;
    public const int PMLOG_CLK_GFXCLK = 1, PMLOG_CLK_MEMCLK = 2, PMLOG_TEMPERATURE_EDGE = 8, PMLOG_TEMPERATURE_MEM = 9, PMLOG_FAN_RPM = 14,
        PMLOG_FAN_PERCENTAGE = 15, PMLOG_INFO_ACTIVITY_GFX = 19, PMLOG_INFO_ACTIVITY_MEM = 20, PMLOG_ASIC_POWER = 23, PMLOG_TEMPERATURE_HOTSPOT = 27, PMLOG_BOARD_POWER = 73;
    [StructLayout(LayoutKind.Sequential)] public struct AdapterInfo { public int iSize, iAdapterIndex; public fixed byte strUDID[MAX_PATH];
        public int iBusNumber, iDeviceNumber, iFunctionNumber, iVendorID; public fixed byte strAdapterName[MAX_PATH], strDisplayName[MAX_PATH];
        public int iPresent, iExist; public fixed byte strDriverPath[MAX_PATH], strDriverPathExt[MAX_PATH], strPNPString[MAX_PATH]; public int iOSDisplayIndex; } // 1572 B (Windows)
    [StructLayout(LayoutKind.Sequential)] public struct PMLogDataOutput { public int size; public fixed int sensors[PMLOG_MAX_SENSORS * 2]; } // par {supported, value}
    [LibraryImport(Lib)] public static partial int ADL2_Main_Control_Create(delegate* unmanaged[Stdcall]<int, nint> malloc, int enumConnectedOnly, out nint ctx);
    [LibraryImport(Lib)] public static partial int ADL2_Main_Control_Destroy(nint ctx);
    [LibraryImport(Lib)] public static partial int ADL2_Adapter_NumberOfAdapters_Get(nint ctx, out int n);
    [LibraryImport(Lib)] public static partial int ADL2_Adapter_AdapterInfo_Get(nint ctx, AdapterInfo* info, int bytes); // bytes = n*1572
    [LibraryImport(Lib)] public static partial int ADL2_Adapter_Active_Get(nint ctx, int idx, out int active);
    [LibraryImport(Lib)] public static partial int ADL2_Overdrive_Caps(nint ctx, int idx, out int supported, out int enabled, out int version); // OD8 = 8
    [LibraryImport(Lib)] public static partial int ADL2_New_QueryPMLogData_Get(nint ctx, int idx, PMLogDataOutput* o); // DESCONTINUADA (ADL 18.1)
}
```

```csharp
// Intel IGCL — ControlLib.dll (System32). ctl_result_t: 0 SUCCESS, 0x40000001 NOT_INITIALIZED, 0x40000006 INSUFFICIENT_PERMISSIONS,
// 0x40000009 UNSUPPORTED_VERSION, 0x4000000A UNSUPPORTED_FEATURE, 0x40000019 ZE_LOADER, 0x40000026 LOAD
internal static unsafe partial class Igcl {
    const string Lib = "ControlLib.dll"; public const uint IMPL_VERSION = (1u << 16) | 1u, INIT_FLAG_USE_LEVEL_ZERO = 1;
    public const int FREQ_DOMAIN_GPU = 0, FREQ_DOMAIN_MEMORY = 1, TEMP_SENSORS_GLOBAL = 0, TEMP_SENSORS_GPU = 1, TEMP_SENSORS_MEMORY = 2, FAN_UNITS_RPM = 0, FAN_UNITS_PERCENT = 1;
    [StructLayout(LayoutKind.Sequential)] public struct ApplicationId { public uint Data1; public ushort Data2, Data3; public fixed byte Data4[8]; }
    [StructLayout(LayoutKind.Sequential)] public struct InitArgs { public uint Size; public byte Version; public uint AppVersion, flags, SupportedVersion; public ApplicationId ApplicationUID; }
    [StructLayout(LayoutKind.Sequential)] public struct TempProperties { public uint Size; public byte Version; public int type; public double maxTemperature; }
    [StructLayout(LayoutKind.Sequential)] public struct FreqProperties { public uint Size; public byte Version; public int type; public byte canControl; public double min, max; }
    [StructLayout(LayoutKind.Sequential)] public struct FreqState { public uint Size; public byte Version; public double currentVoltage, request, tdp, efficient, actual; public uint throttleReasons; }
    [StructLayout(LayoutKind.Sequential)] public struct EnergyCounter { public uint Size; public byte Version; public ulong energy /*µJ*/, timestamp /*µs*/; }
    [StructLayout(LayoutKind.Sequential)] public struct PciSpeed { public uint Size; public byte Version; public int gen, width; public long maxBandwidth; }
    [StructLayout(LayoutKind.Sequential)] public struct PciState { public uint Size; public byte Version; public PciSpeed speed; }
    [LibraryImport(Lib)] public static partial uint ctlInit(InitArgs* desc, out nint api);
    [LibraryImport(Lib)] public static partial uint ctlClose(nint api);
    [LibraryImport(Lib)] public static partial uint ctlEnumerateDevices(nint api, ref uint count, nint* devices);   // 1ª chamada count=0
    [LibraryImport(Lib)] public static partial uint ctlEnumTemperatureSensors(nint dev, ref uint count, nint* h);
    [LibraryImport(Lib)] public static partial uint ctlTemperatureGetProperties(nint h, TempProperties* p);
    [LibraryImport(Lib)] public static partial uint ctlTemperatureGetState(nint h, out double celsius);
    [LibraryImport(Lib)] public static partial uint ctlEnumFrequencyDomains(nint dev, ref uint count, nint* h);
    [LibraryImport(Lib)] public static partial uint ctlFrequencyGetProperties(nint h, FreqProperties* p);
    [LibraryImport(Lib)] public static partial uint ctlFrequencyGetState(nint h, FreqState* s);
    [LibraryImport(Lib)] public static partial uint ctlEnumPowerDomains(nint dev, ref uint count, nint* h);
    [LibraryImport(Lib)] public static partial uint ctlPowerGetEnergyCounter(nint h, EnergyCounter* e);
    [LibraryImport(Lib)] public static partial uint ctlEnumFans(nint dev, ref uint count, nint* h);
    [LibraryImport(Lib)] public static partial uint ctlFanGetState(nint h, int units, out int speed);               // -1 = não mensurável
    [LibraryImport(Lib)] public static partial uint ctlPciGetState(nint dev, PciState* s);
}
```

```csharp
// PDH — PDH_FMT_DOUBLE 0x200, PDH_FMT_LARGE 0x400, PDH_FMT_NOCAP100 0x8000. Status: 0 VALID, 1 NEW_DATA, 0x800007D2 MORE_DATA,
// 0x800007D5 NO_DATA, 0x800007D6 CALC_NEGATIVE_DENOMINATOR, 0xC0000BB8 NO_OBJECT, 0xC0000BB9 NO_COUNTER, 0xC0000BBA CSTATUS_INVALID_DATA, 0xC0000BC6 INVALID_DATA
internal static unsafe partial class Pdh {
    [StructLayout(LayoutKind.Explicit, Size = 16)] public struct FmtCounterValue { [FieldOffset(0)] public uint CStatus; [FieldOffset(8)] public double doubleValue; [FieldOffset(8)] public long largeValue; }
    [StructLayout(LayoutKind.Sequential)] public struct FmtCounterValueItemW { public char* szName; public FmtCounterValue FmtValue; } // 24 B
    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial uint PdhOpenQueryW(string? src, nint user, out nint q);
    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial uint PdhAddEnglishCounterW(nint q, string path, nint user, out nint c);
    [LibraryImport("pdh.dll")] public static partial uint PdhCollectQueryData(nint q);
    [LibraryImport("pdh.dll")] public static partial uint PdhGetFormattedCounterValue(nint c, uint fmt, out uint type, out FmtCounterValue v);
    [LibraryImport("pdh.dll")] public static partial uint PdhGetFormattedCounterArrayW(nint c, uint fmt, ref uint bytes, out uint count, byte* items);
    [LibraryImport("pdh.dll")] public static partial uint PdhCloseQuery(nint q);
}
// Caminhos: \Processor Information(*)\% Processor Utility | % Processor Time | % Processor Performance | Processor Frequency
// \GPU Engine(*)\Utilization Percentage  \GPU Adapter Memory(*)\Dedicated Usage | Shared Usage  \Memory\Available Bytes | Committed Bytes | Commit Limit
// \PhysicalDisk(*)\% Idle Time | Disk Read Bytes/sec | Disk Write Bytes/sec  \Network Interface(*)\Bytes Received/sec | Bytes Sent/sec
// \Thermal Zone Information(*)\Temperature | High Precision Temperature
```

```csharp
// kernel32 / powrprof / storage / bateria / SMBIOS (layouts de winioctl.h, poclass.h, winnt.h — mingw-w64 1c6b06b)
internal static unsafe partial class Win {
    [StructLayout(LayoutKind.Sequential)] public struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; } // dwLength = 64
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] public static partial bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [StructLayout(LayoutKind.Sequential)] public struct PROCESSOR_POWER_INFORMATION { public uint Number, MaxMhz, CurrentMhz, MhzLimit, MaxIdleState, CurrentIdleState; }
    public const int ProcessorInformation = 11;                                   // POWER_INFORMATION_LEVEL
    [LibraryImport("powrprof.dll")] public static partial int CallNtPowerInformation(int level, void* inBuf, uint inLen, void* outBuf, uint outLen); // NTSTATUS; outLen = n*24
    public const int RelationProcessorCore = 0;
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetLogicalProcessorInformationEx(int rel, byte* buf, ref uint len);
    public const uint RSMB = 0x52534D42;
    [LibraryImport("kernel32.dll", SetLastError = true)] public static partial uint GetSystemFirmwareTable(uint provider, uint id, byte* buf, uint size);

    public const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;                 // CTL_CODE(0x2D,0x500,BUFFERED,ANY_ACCESS)
    public const int StorageDeviceProperty = 0, StorageAdapterProtocolSpecificProperty = 49, StorageDeviceProtocolSpecificProperty = 50,
        StorageAdapterTemperatureProperty = 51, StorageDeviceTemperatureProperty = 52, PropertyStandardQuery = 0;
    public const int ProtocolTypeAta = 2, ProtocolTypeNvme = 3, NVMeDataTypeLogPage = 2, NVME_LOG_PAGE_HEALTH_INFO = 2;
    public const short STORAGE_TEMPERATURE_VALUE_NOT_REPORTED = unchecked((short)0x8000);
    [StructLayout(LayoutKind.Sequential)] public struct STORAGE_PROPERTY_QUERY { public int PropertyId, QueryType; public byte AdditionalParameters; } // 12 B; dados extras começam no offset 8
    [StructLayout(LayoutKind.Sequential)] public struct STORAGE_TEMPERATURE_INFO { public ushort Index; public short Temperature, OverThreshold, UnderThreshold; public byte OverThresholdChangable, UnderThresholdChangable, EventGenerated, Reserved0; public uint Reserved1; } // 16 B
    [StructLayout(LayoutKind.Sequential)] public struct STORAGE_TEMPERATURE_DATA_DESCRIPTOR { public uint Version, Size; public short CriticalTemperature, WarningTemperature; public ushort InfoCount, Reserved0; public ulong Reserved1; } // 24 B + InfoCount × 16
    [StructLayout(LayoutKind.Sequential)] public struct STORAGE_PROTOCOL_SPECIFIC_DATA { public int ProtocolType; public uint DataType, ProtocolDataRequestValue, ProtocolDataRequestSubValue, ProtocolDataOffset, ProtocolDataLength, FixedProtocolReturnData, ProtocolDataRequestSubValue2, ProtocolDataRequestSubValue3, ProtocolDataRequestSubValue4; } // 40 B
    // SMART NVMe: buffer = 8 (query) + 40 (protocol data) + 512; saída = STORAGE_PROTOCOL_DATA_DESCRIPTOR {Version, Size, SPECIFIC_DATA} e log em desc+8+ProtocolDataOffset
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint sa, uint disposition, uint flags, nint template); // PhysicalDrive: access 0, share 3, OPEN_EXISTING 3
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeviceIoControl(SafeFileHandle h, uint code, void* inBuf, uint inLen, void* outBuf, uint outLen, out uint returned, nint overlapped);

    [StructLayout(LayoutKind.Sequential)] public struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
    public const uint IOCTL_BATTERY_QUERY_TAG = 0x00294040, IOCTL_BATTERY_QUERY_INFORMATION = 0x00294044, IOCTL_BATTERY_QUERY_STATUS = 0x0029404C;
    public const uint BATTERY_POWER_ON_LINE = 1, BATTERY_DISCHARGING = 2, BATTERY_CHARGING = 4, BATTERY_UNKNOWN_CAPACITY = 0xFFFFFFFF, BATTERY_UNKNOWN_VOLTAGE = 0xFFFFFFFF;
    public const int BATTERY_UNKNOWN_RATE = unchecked((int)0x80000000);
    [StructLayout(LayoutKind.Sequential)] public struct BATTERY_WAIT_STATUS { public uint BatteryTag, Timeout, PowerState, LowCapacity, HighCapacity; } // 20 B
    [StructLayout(LayoutKind.Sequential)] public struct BATTERY_STATUS { public uint PowerState, Capacity /*mWh*/, Voltage /*mV*/; public int Rate /*mW*/; } // 16 B
    public static readonly Guid GUID_DEVICE_BATTERY = new(0x72631e54, 0x78A4, 0x11d0, 0xbc, 0xf7, 0x00, 0xaa, 0x00, 0xb7, 0xb3, 0x2a);
}
// CPUID: System.Runtime.Intrinsics.X86.X86Base.CpuId(int leaf, int subleaf) → (Eax, Ebx, Ecx, Edx); checar X86Base.IsSupported
```

## 5. Desenho do serviço

```csharp
public enum TipoSensor { Temperatura, Clock, Carga, Potencia, Ventoinha, Memoria, Taxa, Tensao, Energia, Nivel }
public enum Disponibilidade { Ok, NaoSuportado, ExigeAdmin, DriverAusente, Falhou, Aguardando }
public interface ISensor {
    string Id { get; }            // "gpu/nvml/0/temp-hotspot", "cpu/pdh/0,3/freq", "disco/ioctl/PhysicalDrive1/temp"
    string Nome { get; }          // pt-BR, ex.: "GPU 0 — Hotspot"
    TipoSensor Tipo { get; }
    string Unidade { get; }       // "°C", "MHz", "%", "W", "RPM", "B", "B/s", "mV", "mWh"
    double? Valor { get; }        // null = sem leitura neste tick
    double? Minimo { get; }       // desde o início da sessão
    double? Maximo { get; }
    string Origem { get; }        // "NVML 13 / nvmlDeviceGetTemperatureV"
    Disponibilidade Estado { get; }
    string? Motivo { get; }       // "NVML_ERROR_NOT_SUPPORTED (3)"
    HistoricoCircular Historico { get; } // 300 pontos (5 min a 1 s)
}
public interface IProvedorSensores : IDisposable {
    string Nome { get; }                       // "NVIDIA NVML", "PDH", "Armazenamento (IOCTL)"
    TimeSpan Intervalo { get; }                // 1 s; discos e SMBIOS mais lentos
    IReadOnlyList<ISensor> Inicializar();      // descobre sensores, marca disponibilidade
    void Atualizar(DateTime agoraUtc);         // lê tudo; nunca lança para fora
}
```

- **Provedores**: `NvmlProvedor`, `AdlxProvedor` (fallback interno `AdlProvedor`), `IgclProvedor`, `PdhProvedor` (CPU, GPU genérica, memória, disco, rede e zona térmica numa única query), `CpuIdProvedor` (estático), `SmbiosProvedor` (estático), `ArmazenamentoProvedor` (5 s), `BateriaProvedor` (5 s). Cada um fica atrás de `NativeLibrary.TryLoad`. Se a DLL não existir, o provedor devolve sensores com `DriverAusente` e não cai.
- **Loop**: uma thread dedicada (`new Thread { IsBackground = true, Name = "Sensores" }`) com `PeriodicTimer(1 s)`. NVML, ADLX e IGCL ficam sempre na mesma thread (o ADL é sensível a thread [RELATO]). Ao fim de cada tick, publica um *snapshot* imutável (`ImmutableArray<LeituraSensor>`) que a UI consome via `Dispatcher.InvokeAsync` sem lock compartilhado.
- **PDH com 2 coletas**: `Inicializar` faz a 1ª coleta. Os sensores ficam em `Aguardando` até a 2ª. Itens com `CStatus ≠ 0/1` viram `null` naquele tick.
- **Histórico**: `HistoricoCircular` = `double[300]` + `DateTime[300]` + índice. Sem alocação por tick. Mín/máx são incrementais.
- **Tolerância**: `try/catch` por provedor e por sensor. Depois de 5 falhas seguidas, o provedor entra em *backoff* (5 s → 30 s → 120 s) e é reinicializado (para NVML `GPU_IS_LOST`, ADLX `GPU_INACTIVE`). Cada tick mede o tempo de cada provedor. Um provedor que passe de 250 ms vai para intervalo de 5 s e isso aparece na UI. `SEHException`/`AccessViolation` não são capturáveis em .NET: por isso structs conferidas, `Size`/`version` sempre preenchidos e nenhum ponteiro de vtable reaproveitado depois de `Release`.
- **Exportação**: TXT legível (seção por provedor: nome, valor, mín, máx, unidade, origem, estado) e CSV longo `utc;id;nome;unidade;valor` do histórico em `;` e `CultureInfo.InvariantCulture`. **Serial de RAM/disco e UUID de GPU não entram na exportação** (POLITICA-DE-DADOS).
- **Ciclo de vida**: o painel só coleta enquanto a aba está visível. Ao sair dela, `Dispose` chama `nvmlShutdown`, `ADLXTerminate`, `ctlClose` e `PdhCloseQuery`. Isso mantém a regra da v1 de nada residente.

## 6. Riscos

| Risco | Prob. | Impacto | Mitigação |
|---|---|---|---|
| Layout/versão de struct errado → corrupção de memória (não capturável) | média | alto | tamanhos conferidos (§4); teste unitário `sizeof` no Windows; `version` sempre preenchido |
| Slot de vtable ADLX muda entre versões | baixa | alto | a versão é negociada em `ADLXInitialize(FULL_VERSION)` [HEADER], mas a estabilidade de slots entre versões é [PENDENTE]; checar `ADLXQueryFullVersion` ≥ 1.x e desabilitar se `BAD_VER` |
| GeForce "Limited Support" esconde sensores | alta | baixo | estado por sensor; PDH cobre uso/VRAM |
| Hotspot NVML ausente em driver antigo | média | baixo | mostrar "atualize o driver"; nunca NVAPI privada |
| Coleta PDH `GPU Engine` cara | média | médio | medir; query separada a 2 s |
| Usuário toma "zona térmica ACPI" por temperatura de CPU | alta | médio | rótulo explícito, ícone diferente, ocultar se estático |
| IOCTL de temperatura acorda HDD em repouso | média | baixo | 5 s; não consultar HDD com `% Idle Time` = 100 por > 60 s [PENDENTE] |
| SMART NVMe exige admin | média | baixo | degradar com motivo; o app não se eleva sozinho |
| DLL de fabricante falsa no PATH (DLL hijack) | baixa | alto | carregar só por caminho absoluto (`System32` / `NVSMI`), nunca pelo nome solto |
| Licença das DLLs do driver | baixa | baixo | não redistribuímos DLLs; só chamamos as instaladas pelo driver |

## 7. Fontes

- NVML header 13.5.37: https://github.com/NVIDIA/go-nvml/blob/main/gen/nvml/nvml.h (origem declarada: cuda_nvml_dev 13.5.37) [HEADER]
- NVML API Reference (vR580, 04/09/2025): https://docs.nvidia.com/deploy/nvml-api/group__nvmlDeviceQueries.html [DOC]
- ADL SDK 18.1 (headers e `Public-Documents/README.md`, `group__OVERDRIVE8API.html`): https://github.com/GPUOpen-LibrariesAndSDKs/display-library [HEADER/DOC]
- ADLX 2.0.0.125 (`SDK/Include/ADLX.h`, `ISystem.h`, `IPerformanceMonitoring.h`, `ADLXDefines.h`): https://github.com/GPUOpen-LibrariesAndSDKs/ADLX [HEADER]
- Intel IGCL (`include/igcl_api.h`, `Source/cApiWrapper.cpp`): https://github.com/intel/drivers.gpu.control-library [HEADER]
- Working with NVMe drives (atualizado em 30/09/2025): https://learn.microsoft.com/en-us/windows/win32/fileio/working-with-nvme-devices [DOC]
- PdhAddEnglishCounterW: https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhaddenglishcounterw ; PdhGetFormattedCounterArrayW: https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhgetformattedcounterarrayw [DOC]
- GetSystemFirmwareTable: https://learn.microsoft.com/en-us/windows/win32/api/sysinfoapi/nf-sysinfoapi-getsystemfirmwaretable ; CallNtPowerInformation: https://learn.microsoft.com/en-us/windows/win32/api/powerbase/nf-powerbase-callntpowerinformation [DOC]
- Enumerating Battery Devices / IOCTL_BATTERY_QUERY_STATUS: https://learn.microsoft.com/en-us/windows/win32/power/enumerating-battery-devices [DOC]
- Win32_TemperatureProbe (CurrentReading não preenchido): https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-temperatureprobe [DOC]
- Layouts Win32 (`winioctl.h`, `pdh.h`, `pdhmsg.h`, `poclass.h`, `winnt.h`), mingw-w64 1c6b06b: https://github.com/mingw-w64/mingw-w64 [HEADER]
- SMBIOS tipo 17 (offsets), dmidecode 0aa2887: https://git.savannah.gnu.org/cgit/dmidecode.git/tree/dmidecode.c ; especificação DMTF DSP0134: https://www.dmtf.org/standards/smbios [HEADER/DOC]
- ASUS WMI sensors (Linux): https://docs.kernel.org/hwmon/asus_wmi_sensors.html [RELATO]
- Instâncias `GPU Engine` (pid/luid/engtype): https://support.zabbix.com/browse/ZBX-15162 ; https://learn.microsoft.com/en-us/answers/questions/5641645/how-to-get-the-special-process-gpu-usage-with-the [RELATO]
- Pesquisa anterior da v1: `docs/research/C-hardware-windows.md` (PDH, StorageReliabilityCounter, rejeição de LHM/WinRing0)
