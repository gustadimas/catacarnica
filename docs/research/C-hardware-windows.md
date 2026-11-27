# Frente C — Hardware e Windows (Fase 0)

Projeto: CataCarniça — app desktop pessoal, Windows 11 x64, C# .NET 10 LTS + WPF, local, sob demanda, conta de usuário comum, sem driver próprio.
Data da pesquisa: 26/11/2026. Nenhum código do app foi escrito. Nenhum binário foi baixado ou executado.

Legenda de evidência:
- **[DOC]** confirmado na documentação oficial (URL na seção 6).
- **[RELATO]** relato de usuário, fórum, issue ou artigo, com a versão quando há.
- **[PENDENTE]** inferência ou conhecimento prévio que ainda precisa de teste em máquina real.

---

## 1. Resumo das decisões

1. **WMI/CIM:** usar `System.Management` **10.0.x** (linha 10.0, a última é 10.0.15 de 10/11/2026; MIT; só Windows) [DOC]. Não usar `Microsoft.Management.Infrastructure` 3.0.0: é de 03/11/2023, mira netstandard1.6/net451, puxa runtimes Win e Unix e pertence ao time do PowerShell [DOC]. Ele não traz nada de que a v1 precise.
2. **VRAM:** a fonte principal é DXGI (`CreateDXGIFactory1` → `EnumAdapters1` → `GetDesc1`) por P/Invoke e vtable manual, sem pacote extra. Se falhar, ler `HardwareInformation.qwMemorySize` no registro. Ignorar `Win32_VideoController.AdapterRAM` para valores ≥ 4 GiB, porque é `uint32` [DOC] e fica preso em 4293918720 [RELATO].
3. **Armazenamento:** usar `MSFT_PhysicalDisk` (namespace `root\Microsoft\Windows\Storage`) para mídia, barramento e saúde [DOC]. Tentar `MSFT_StorageReliabilityCounter` sem elevação e, se falhar ou vier vazio, mostrar "indisponível sem administrador". Vários relatos dizem que esse contador exige elevação [RELATO].
4. **Eventos:** usar `System.Diagnostics.EventLog` 10.0.x (`EventLogReader`) com uma `QueryList` estruturada em XPath limitada a 7 dias [DOC]. Ler os logs System e Application, que usuários interativos podem ler por padrão [DOC]. Não ler o log Security.
5. **Desempenho:** usar PDH via P/Invoke com `PdhAddEnglishCounterW`, que não depende do idioma do Windows [DOC]. Não usar `System.Diagnostics.PerformanceCounter`.
6. **Sensores ao vivo (temperatura, tensão, ventoinha):** fora da v1. Não usar LibreHardwareMonitorLib, WinRing0, PawnIO nem a memória compartilhada do HWiNFO. O caminho é **importar relatórios TXT** do CPU-Z e do HWMonitor, gerados pelo próprio usuário.
7. **Versão do Windows:** ler `DisplayVersion`, `CurrentBuild`, `UBR` e `EditionID` do registro. Não usar `ProductName`, que mostra "Windows 10" em Windows 11 [RELATO], nem `ReleaseId`, que está congelado em "2009" [RELATO]. Cruzar com uma tabela de suporte embutida e datada (seção 3.8).

---

## 2. Matriz de capacidades

| capacidade | candidato | Windows e arquitetura | permissão | dados enviados | licença ou termos | custo e quotas | falhas conhecidas | teste a executar | decisão |
|---|---|---|---|---|---|---|---|---|---|
| Inventário de SO, CPU, placa, BIOS e RAM | `System.Management` 10.0.15 (WQL `root\cimv2`) | Win 10/11 x64; net10.0 [DOC] | usuário comum [PENDENTE: confirmar por classe] | nenhum (local) | MIT | grátis | `OSArchitecture` e `Caption` são localizados [DOC]; a unidade de `Win32_PhysicalMemory.Speed` está documentada como "ns" [DOC] | T1: rodar todas as consultas da seção 3.1 sem elevação em pt-BR e en-US | **adotar** |
| Inventário WMI (alternativa) | `Microsoft.Management.Infrastructure` 3.0.0 | netstandard1.6 [DOC] | usuário comum | nenhum | MIT | grátis | pacote de 2023 sem atualização; dependências de runtime Unix [DOC] | nenhum | **rejeitar** |
| VRAM e GPUs | DXGI `IDXGIFactory1::EnumAdapters1` + `GetDesc1` | Win 7+ (DXGI 1.1) [DOC] | usuário comum | nenhum | API do SO | grátis | a ordem muda e a fábrica precisa ser recriada se a lista de adaptadores mudar [DOC]; aparece o adaptador de software (Flags=2) [DOC] | T2: comparar com o Gerenciador de Tarefas em uma GPU dedicada de mais de 4 GB e em um iGPU | **adotar** |
| VRAM (fallback) | registro `HardwareInformation.qwMemorySize` | Win 10/11 | leitura de HKLM (usuário comum) [PENDENTE] | nenhum | n/a | grátis | ausente em alguns drivers; o fallback é `MemorySize` (32 bits) [RELATO] | T3: listar as subchaves `000X` e ver os tipos REG_QWORD e REG_BINARY | **adotar como fallback** |
| VRAM via WMI | `Win32_VideoController.AdapterRAM` | todas | usuário comum | nenhum | n/a | grátis | `uint32`, satura em 4 GiB [DOC + RELATO] | nenhum | **só nome, driver e data** |
| Discos físicos | `MSFT_PhysicalDisk` | Win 8+ [DOC] | usuário comum [PENDENTE] | nenhum | API do SO | grátis | RAID, USB e controladores de terceiros podem mostrar BusType=8/7 e MediaType=0 | T4: uma máquina com NVMe, SATA e um pendrive | **adotar** |
| Temperatura e desgaste de disco | `MSFT_StorageReliabilityCounter` | Win 8+ [DOC] | **provavelmente admin** [RELATO] | nenhum | API do SO | grátis | vazio sem elevação; nem todo SSD SATA expõe os dados; VMs não têm sensor [RELATO] | T5: consultar elevado e não elevado e registrar o HRESULT | **tentar; degradar** |
| Disco → partição → volume | `MSFT_Disk`/`MSFT_Partition`/`MSFT_Volume` + associações | Win 8+ [DOC] | usuário comum [PENDENTE] | nenhum | API do SO | grátis | correspondência entre PhysicalDisk e Disk por `DeviceId`/`Number` [PENDENTE] | T6: ligar todos os volumes, incluindo os sem letra | **adotar** |
| Eventos críticos dos últimos 7 dias | `EventLogReader` (System.Diagnostics.EventLog 11.0.0/10.0.x) | Windows somente [DOC] | System e Application: leitura por usuário interativo [DOC]; Security: admin ou Event Log Readers [DOC] | nenhum | MIT | grátis | XPath é um subconjunto, com mais de 20 expressões exige QueryList [DOC]; o resultado não é snapshot [DOC] | T7: consulta da seção 3.4 sem elevação; medir o tempo | **adotar** |
| CPU, memória e GPU ao vivo (amostra) | PDH `PdhAddEnglishCounterW` (P/Invoke) | Vista+ [DOC] | usuário comum [PENDENTE] | nenhum | API do SO | grátis | contadores de taxa precisam de 2 coletas; `% Processor Utility` passa de 100% [DOC]; Task Manager diverge [RELATO 2026-02] | T8: comparar com o Gerenciador de Tarefas em carga | **adotar** |
| Contadores (alternativa) | `System.Diagnostics.PerformanceCounter` 10.0.x | Windows [DOC] | usuário comum | nenhum | MIT | grátis | depende de System.Configuration.ConfigurationManager [DOC]; comportamento de localização [PENDENTE] | nenhum | **rejeitar** |
| Detalhes de SPD, chipset e clocks | relatório CPU-Z 3.02 `-txt=` (gerado pelo usuário) | x86/x64 [DOC] | o CPU-Z carrega o próprio driver [PENDENTE: UAC] | nenhum (o app só lê o arquivo) | freeware [DOC] | grátis | o formato muda entre versões; seções opcionais (SPD=0 no ini) [DOC] | T9: parser com 3 relatórios reais (Intel, AMD, notebook) | **importar** |
| Sensores (instantâneo) | HWMonitor 1.68, File → Save (TXT) | x86/x64 [DOC] | o HWMonitor usa o próprio driver [PENDENTE] | nenhum | página sem licença explícita [DOC] | grátis | formato exato do TXT [PENDENTE]; CSV de log desde 1.62 [DOC] | T10: gerar TXT e CSV reais e mapear | **importar (TXT; CSV depois)** |
| Sensores ao vivo | LibreHardwareMonitorLib 0.9.6 / 0.9.7-pre785 | net8/9/10 [DOC] | admin para vários sensores [DOC] + PawnIO instalado pelo usuário [RELATO] | nenhum | MPL-2.0 [DOC] | grátis | WinRing0 sinalizado pelo Defender (CVE-2020-14979) [DOC]; regressões com PawnIO [RELATO] | nenhum na v1 | **rejeitar na v1** |
| Sensores ao vivo | HWiNFO Shared Memory | x64 | HWiNFO aberto | nenhum | grátis só para uso não comercial; SHM limitada a 12 h na versão sem Pro [DOC] | Pro é pago | SHM desliga após 12 h e precisa ser religada à mão [DOC + RELATO] | nenhum na v1 | **rejeitar na v1** |
| Versão e suporte do Windows | registro `HKLM\...\Windows NT\CurrentVersion` + tabela datada | Win 10/11 | usuário comum | nenhum | n/a | grátis | `ProductName` = "Windows 10" no Win11; `ReleaseId` = 2009 [RELATO] | T11: 24H2 e 25H2 Home/Pro | **adotar** |

---

## 3. Contratos técnicos

### 3.1 WMI `root\cimv2` (System.Management)

Todas as consultas usam `ManagementObjectSearcher` com `SELECT <props explícitas>` e timeout de 10 s (`EnumerationOptions.Timeout`).

| Classe | Propriedade | Tipo MOF | Tipo C# | Observação |
|---|---|---|---|---|
| Win32_OperatingSystem | Caption | string | string | localizado [DOC] |
| | Version | string | string | "10.0.26100" |
| | BuildNumber | string | string → int | |
| | OSArchitecture | string | string | **localizado** ("64 bits" em pt-BR) [DOC]: não comparar com "64-bit" |
| | TotalVisibleMemorySize / FreePhysicalMemory | uint64 | ulong | **KiB** [DOC] |
| | LastBootUpTime | datetime | DMTF → `ManagementDateTimeConverter.ToDateTime` | |
| Win32_Processor | Name | string | string | vem do SMBIOS [DOC]; aparar espaços |
| | NumberOfCores / NumberOfLogicalProcessors | uint32 | uint | um objeto por soquete: somar [DOC] |
| | MaxClockSpeed / CurrentClockSpeed | uint32 | uint | MHz [DOC] |
| | Architecture | uint16 | ushort | 9 = x64, 12 = ARM64 [DOC] |
| | L2CacheSize / L3CacheSize | uint32 | uint | KiB [DOC] |
| Win32_BaseBoard | Manufacturer, Product, Version | string | string | pode vir "Default string" ou "To be filled by O.E.M." [PENDENTE] |
| Win32_BIOS | Manufacturer, SMBIOSBIOSVersion, ReleaseDate | string, string, datetime | | [PENDENTE: tipos não conferidos nesta sessão] |
| Win32_PhysicalMemory | Capacity | uint64 | ulong | bytes [DOC] |
| | Speed | uint32 | uint | documentado como "ns", mas na prática vem em MT/s [DOC + PENDENTE] |
| | ConfiguredClockSpeed | uint32 | uint | MHz, 0 = desconhecido [DOC] |
| | SMBIOSMemoryType | uint32 | uint | valor SMBIOS bruto [DOC]: 26 = DDR4, 34 = DDR5 (pela especificação SMBIOS, [PENDENTE]) |
| | MemoryType | uint16 | ushort | mapeamento CIM, não SMBIOS [DOC]: não usar para DDR5 |
| | DeviceLocator / BankLabel / Manufacturer / PartNumber / SerialNumber | string | string | `PartNumber` costuma vir com espaços no fim [PENDENTE] |
| | FormFactor | uint16 | ushort | 8 = DIMM, 12 = SODIMM [DOC] |
| Win32_VideoController | Name, DriverVersion, PNPDeviceID | string | string | |
| | DriverDate | datetime | DMTF | |
| | AdapterRAM | uint32 | uint | **≤ 4 GiB, não usar como VRAM** [DOC] |
| Win32_LogicalDisk | DeviceID, FileSystem, VolumeName | string | string | |
| | DriveType | uint32 | uint | 2 = removível, 3 = local, 4 = rede [DOC] |
| | Size / FreeSpace | uint64 | ulong | bytes [DOC] |

### 3.2 DXGI por P/Invoke (sem dependências)

```csharp
// dxgi.dll — CreateDXGIFactory1(REFIID riid, void** ppFactory)
[LibraryImport("dxgi.dll")]
internal static partial int CreateDXGIFactory1(in Guid riid, out nint ppFactory);

static readonly Guid IID_IDXGIFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387"); // [PENDENTE: conferir em dxgi.h]

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal unsafe struct DXGI_ADAPTER_DESC1 {            // ordem conforme a doc [DOC]
    public fixed char Description[128];               // WCHAR[128]
    public uint VendorId, DeviceId, SubSysId, Revision; // UINT
    public nuint DedicatedVideoMemory;                // SIZE_T → nuint (8 bytes em x64)
    public nuint DedicatedSystemMemory;
    public nuint SharedSystemMemory;
    public uint AdapterLuidLow; public int AdapterLuidHigh; // LUID
    public uint Flags;                                // DXGI_ADAPTER_FLAG
}
// DXGI_ADAPTER_FLAG: NONE=0, REMOTE=1 (reservado), SOFTWARE=2 [DOC]
```

Slots da vtable, pela ordem de herança em `dxgi.h` [PENDENTE: validar no teste T2]:
- IUnknown: 0 QueryInterface, 1 AddRef, 2 Release.
- IDXGIObject: 3–6.
- IDXGIFactory: 7 EnumAdapters … 11 CreateSoftwareAdapter.
- IDXGIFactory1: **12 EnumAdapters1**, 13 IsCurrent.
- IDXGIAdapter: 7 EnumOutputs, 8 GetDesc, 9 CheckInterfaceSupport.
- IDXGIAdapter1: **10 GetDesc1**.

Chamada com `delegate* unmanaged[Stdcall]<nint, uint, nint*, int>`. O loop para em `DXGI_ERROR_NOT_FOUND` (0x887A0002) e também para em qualquer HRESULT diferente de `S_OK`, senão pode girar sem fim [DOC]. Chamar `Release` em cada adaptador e na fábrica [DOC].

Regras de interpretação:
- Ignorar `Flags & 2`, que é o Microsoft Basic Render Driver.
- Deduplicar pela `AdapterLuid`.
- iGPU tem `DedicatedVideoMemory` pequena (por exemplo 128 MiB) e `SharedSystemMemory` grande. Mostrar as duas.
- `VendorId`: 0x10DE NVIDIA, 0x1002 AMD, 0x8086 Intel, 0x1414 Microsoft.

**Fallback pelo registro:** `HKLM\SYSTEM\ControlSet001\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0000..00NN`, valor `HardwareInformation.qwMemorySize` (QWORD; se faltar, `HardwareInformation.MemorySize`, 32 bits), mais `DriverDesc` e `MatchingDeviceId` [RELATO]. Preferir `CurrentControlSet` a `ControlSet001` [PENDENTE]. Ignorar a subchave `Properties`, que não pode ser aberta.

### 3.3 Armazenamento `root\Microsoft\Windows\Storage`

`MSFT_PhysicalDisk` [DOC]: `DeviceId` string, `FriendlyName` string, `MediaType` UInt16, `BusType` UInt16, `Size` UInt64, `HealthStatus` UInt16, `OperationalStatus` UInt16[], `SpindleSpeed` UInt32, `FirmwareVersion` string, `PartNumber` string. Não existem `SerialNumber` nem `Model` nessa classe [DOC].

| MediaType | | BusType | | | | HealthStatus | |
|---|---|---|---|---|---|---|---|
| 0 | Não especificado | 0 Unknown | 6 Fibre Channel | 11 SATA | 16 Storage Spaces | 0 | Saudável |
| 3 | HDD | 1 SCSI | 7 USB | 12 SD | 17 NVMe | 1 | Aviso |
| 4 | SSD | 2 ATAPI | 8 RAID | 13 MMC | 18+ reservado | 2 | Não saudável |
| 5 | SCM | 3 ATA | 9 iSCSI | 14 MAX | | 5 | Desconhecido |
| | | 4 1394 | 10 SAS | 15 File Backed Virtual | | | |

`SpindleSpeed`: 0 = sem partes giratórias; 0xFFFFFFFF = gira, mas a velocidade é desconhecida [DOC]. Para `OperationalStatus` a doc não lista valores; usar o array textual `OperationalDetails` [DOC].

`MSFT_StorageReliabilityCounter` [DOC]:

| Propriedade | Tipo | Unidade |
|---|---|---|
| Temperature, TemperatureMax | UInt8 | °C |
| Wear | UInt8 | % (100 = limite estimado) |
| ReadErrorsTotal/Corrected/Uncorrected, WriteErrors* | UInt64 | contagem |
| PowerOnHours | **UInt16** | horas (estoura em 65535) |
| StartStopCycleCount, LoadUnloadCycleCount | UInt32 | contagem |
| Read/Write/FlushLatencyMax | UInt64 | ms (acima de 10 s indica problema) |
| ManufactureDate | String | ano e semana |

Obter pela associação `MSFT_PhysicalDiskToStorageReliabilityCounter` (ou `MSFT_DiskToStorageReliabilityCounter`) [DOC]:
`ASSOCIATORS OF {MSFT_PhysicalDisk.ObjectId="<id>"} WHERE AssocClass=MSFT_PhysicalDiskToStorageReliabilityCounter` [PENDENTE: sintaxe com ObjectId escapado].

Uma propriedade `null` ou 0 em Temperature/Wear significa "não informado", não "zero". O exemplo oficial mostra `Wear :` vazio [DOC].

Vínculo entre disco, partição e volume:
- MSFT: `MSFT_PhysicalDisk.DeviceId` (string) = `MSFT_Disk.Number` (uint32), quando o disco não está em um pool [PENDENTE]. Depois `MSFT_Disk` → `MSFT_DiskToPartition` → `MSFT_Partition` (`DiskNumber`, `PartitionNumber`, `DriveLetter` char16, `AccessPaths` string[], `Size`) → `MSFT_PartitionToVolume` → `MSFT_Volume` (`DriveLetter`, `FileSystem`, `Size`, `SizeRemaining`, `HealthStatus`) [DOC: associações; tipos PENDENTE].
- Alternativa Win32: `Win32_DiskDrive.Index` → `Win32_DiskDriveToDiskPartition` → `Win32_DiskPartition` → `Win32_LogicalDiskToPartition` → `Win32_LogicalDisk` [PENDENTE].

SMART é limitado: RAID (BusType 8), pontes USB (7) e controladores com driver do fabricante (por exemplo Intel RST, ou NVMe com driver próprio) podem não repassar os dados. VMs não têm sensor [RELATO]. O app mostra "o controlador não expõe" e não trata isso como falha.

### 3.4 Event Log (System.Diagnostics.Eventing.Reader)

Pacote: `System.Diagnostics.EventLog` (a linha 10.0.x acompanha o .NET 10; 11.0.0 saiu em 10/11/2026) [DOC]. A nota do pacote que exige administrador se refere ao `EventLog` clássico (criar fontes e escrever), não à leitura [PENDENTE: confirmar em T7].

Permissões padrão (SDDL do log System) incluem `(A;;0x1;;;IU)`, ou seja, leitura para logon interativo [DOC]. O log Security é controlado por `SeSecurityPrivilege` e pelo grupo Event Log Readers [DOC].

A consulta é estruturada porque um XPath composto com mais de 20 expressões exige `QueryList` [DOC]. 604800000 ms = 7 dias.

```xml
<QueryList>
  <Query Id="0" Path="System">
    <Select Path="System">*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=41) and TimeCreated[timediff(@SystemTime) &lt;= 604800000]]]</Select>
    <Select Path="System">*[System[Provider[@Name='EventLog'] and (EventID=6008) and TimeCreated[timediff(@SystemTime) &lt;= 604800000]]]</Select>
    <Select Path="System">*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (EventID=17 or EventID=18 or EventID=19 or EventID=47) and TimeCreated[timediff(@SystemTime) &lt;= 604800000]]]</Select>
    <Select Path="System">*[System[(EventID=7 or EventID=51 or EventID=153) and TimeCreated[timediff(@SystemTime) &lt;= 604800000]]]</Select>
    <Select Path="System">*[System[Provider[@Name='Ntfs' or @Name='Microsoft-Windows-Ntfs'] and (EventID=55 or EventID=98) and TimeCreated[timediff(@SystemTime) &lt;= 604800000]]]</Select>
    <Select Path="System">*[System[Provider[@Name='volmgr'] and (EventID=161) and TimeCreated[timediff(@SystemTime) &lt;= 604800000]]]</Select>
    <Select Path="System">*[System[Provider[@Name='Display'] and (EventID=4101) and TimeCreated[timediff(@SystemTime) &lt;= 604800000]]]</Select>
    <Select Path="System">*[System[(EventID=1001) and Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting' or @Name='BugCheck'] and TimeCreated[timediff(@SystemTime) &lt;= 604800000]]]</Select>
    <Select Path="Application">*[System[Provider[@Name='Application Error' or @Name='Windows Error Reporting'] and (EventID=1000 or EventID=1001) and TimeCreated[timediff(@SystemTime) &lt;= 604800000]]]</Select>
  </Query>
</QueryList>
```

Os IDs 7, 51 e 153 vêm de vários provedores de disco (`disk`, `stornvme`, `storahci`, `iaStorAC`…). Por isso a consulta não filtra pelo provedor, e o provedor é anotado no resultado. Os nomes de provedor e os significados abaixo são [PENDENTE]: vêm de conhecimento prévio e devem ser validados com logs reais em T7.

| Grupo (UI) | Provedor / ID | Significado provável |
|---|---|---|
| Desligamento inesperado | Kernel-Power 41; EventLog 6008 | reinício sem desligamento limpo |
| Tela azul | BugCheck / WER-SystemErrorReporting 1001; volmgr 161 (falha ao gravar o dump) | código de bugcheck em `EventData` |
| Hardware (WHEA) | 17 PCIe corrigido; 18 erro fatal; 19 corrigido (MCE); 47 memória corrigida | CPU, RAM ou PCIe |
| Disco | 7 bloco defeituoso; 51 erro de paginação; 153 E/S repetida | relacionar `\Device\HarddiskN` com `MSFT_Disk.Number` |
| Sistema de arquivos | Ntfs 55 corrupção; 98 volume precisa de verificação | |
| Vídeo | Display 4101 (TDR) | driver de vídeo reiniciado |
| Aplicativos | Application Error 1000; WER 1001 | agrupar por nome do executável e do módulo com falha |

Agrupamento: a chave é (grupo, provedor, ID, primeiro parâmetro relevante de `EventData`). Registrar a contagem, o primeiro e o último `TimeCreated`. Limitar a 500 registros por grupo. Usar `ReverseDirection = true`. Chamar `FormatDescription()` dentro de try/catch, porque o provedor pode não ter mensagens [PENDENTE]. O resultado não é snapshot: eventos podem chegar durante a leitura [DOC].

### 3.5 PDH (P/Invoke em pdh.dll)

```csharp
[LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
internal static partial uint PdhOpenQueryW(string? dataSource, nint userData, out nint hQuery);
[LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
internal static partial uint PdhAddEnglishCounterW(nint hQuery, string fullPath, nint userData, out nint hCounter); // [DOC]
[LibraryImport("pdh.dll")] internal static partial uint PdhCollectQueryData(nint hQuery);
[LibraryImport("pdh.dll")] internal static partial uint PdhGetFormattedCounterValue(nint hCounter, uint fmt, out uint type, out PDH_FMT_COUNTERVALUE value);
[LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
internal static partial uint PdhGetFormattedCounterArrayW(nint hCounter, uint fmt, ref uint bufSize, out uint count, nint buffer);
[LibraryImport("pdh.dll")] internal static partial uint PdhCloseQuery(nint hQuery);
// PDH_FMT_DOUBLE = 0x00000200; PDH_FMT_LARGE = 0x00000400; PDH_FMT_NOCAP100 = 0x00008000
```

| Contador (inglês) | Uso | Nota |
|---|---|---|
| `\Processor Information(_Total)\% Processor Time` | CPU principal (0–100) | o Gerenciador de Tarefas passou a coincidir com ele [RELATO, Q&A de 26/02/2026] |
| `\Processor Information(_Total)\% Processor Utility` | CPU secundária | passa de 100% com turbo [DOC]; o HWMonitor usa este [DOC] |
| `\Memory\Committed Bytes`, `\Memory\Commit Limit`, `\Memory\Available MBytes` | memória | tipos instantâneos |
| `\GPU Engine(*)\Utilization Percentage` | GPU | instâncias como `pid_N_luid_0x…_0x…_phys_0_eng_K_engtype_3D` [RELATO]; somar por LUID e engtype e pegar o máximo entre engines |
| `\GPU Adapter Memory(*)\Dedicated Usage` | VRAM em uso | instância `luid_…_phys_0` [RELATO] |

Contadores de taxa precisam de duas coletas com cerca de 1 s de intervalo [PENDENTE, comportamento geral do PDH]. Uma instância inexistente retorna `ERROR_SUCCESS` ao ser adicionada [DOC].

O wildcard não é expandido em `PdhAddEnglishCounter` [DOC]. Plano A: `PdhGetFormattedCounterArrayW` no próprio handle com wildcard [PENDENTE]. Plano B, o fluxo documentado: `PdhGetCounterInfo` → `PdhExpandWildCardPath` → `PdhAddCounter` para cada caminho [DOC].

### 3.6 Relatórios CPU-Z e HWMonitor (importação tolerante)

**CPU-Z 3.02 (04/11/2026), freeware** [DOC]. `cpuz.exe -txt=C:\caminho\nome` cria `nome.txt` em ghost mode (sem interface); `-html=` gera HTML [DOC]. O `cpuz.ini` pode desligar seções (`SPD=0`, `Display=0`, `SMBus=0`), então as seções são opcionais [DOC]. **O app não executa o CPU-Z**; o usuário gera o arquivo.

Estrutura observada em relatórios públicos de várias versões, de 1.55 a 2.18 [RELATO]:
- 1ª linha: `CPU-Z TXT Report`.
- Cabeçalhos de seção seguidos por uma linha de 73 hífens.
- Pares chave/valor separados por TABs.
- Sub-blocos indentados com TAB.

Seções vistas: `Binaries`, `Processors`, `Processors Information`, `Chipset`, `Memory SPD`, `Monitoring`, `Hardware Monitors`, `DMI`, `Graphics`, `Display Adapters`, `Software`. Nas versões ≥ 2.18 aparece também `Loading Times`.

Trecho **sintético** (valores inventados, apenas o layout):

```text
CPU-Z TXT Report
-------------------------------------------------------------------------

Binaries
-------------------------------------------------------------------------

CPU-Z version			3.02.0.x64

Processors Information
-------------------------------------------------------------------------

Socket 1			ID = 0
	Number of cores		8 (max 8)
	Number of threads	16 (max 16)
	Name			Exemplo CPU 8-Core
	Specification		Exemplo CPU 8-Core Processor

Memory SPD
-------------------------------------------------------------------------

DIMM #				1
	SMBus address		0x51
	Memory type		DDR5
	Module format		UDIMM
	Size			16384 MBytes
	Part number		EXEMPLO-5600-16G

Display Adapters
-------------------------------------------------------------------------

Display adapter 0
	Name			Exemplo GPU
	Memory size		8 GB
```

Regras do parser:
- Detectar o arquivo pela primeira linha não vazia (`CPU-Z TXT Report`).
- Uma seção é uma linha não indentada seguida de uma linha só com `-` (≥ 10).
- Separar chave e valor por `\t+`. Se não houver TAB, usar 2 ou mais espaços.
- A indentação por TAB define o sub-bloco. `DIMM #`, `Socket N` e `Display adapter N` abrem itens.
- Números usam ponto decimal e unidades em texto: `MBytes`, `GB`, `MHz`, `Volts`, `degC`, `RPM`, `W`. Interpretar com `CultureInfo.InvariantCulture`.
- Chaves desconhecidas vão para um dicionário bruto. Nunca falhar por seção ausente.
- Codificação: tentar UTF-8 e, se houver bytes inválidos, Windows-1252 [PENDENTE].

**HWMonitor 1.68 (14/09/2026)** [DOC]. A própria CPUID pede "File → Save" para gerar um relatório completo em texto [DOC]. O CSV de log existe desde a 1.62 [DOC]. O layout exato do TXT salvo é **[PENDENTE]**.

Hipótese de layout, baseada no bloco `Hardware Monitors` do CPU-Z, que tem o mesmo motor de monitoramento, e na UI Value/Min/Max [RELATO]:

```text
Hardware monitor		Exemplo LPCIO
	Voltage 0	1.10 Volts [0x45] (CPU VCORE)
	Temperature 0	41 degC (105 degF) [0x29] (CPU)
	Fan 0		1150 RPM [0x47E] (CPU)
```

O parser deve aceitar:
- 1 valor por sensor, ou 3 valores (Value, Min, Max).
- Unidade e equivalente em °F entre parênteses.
- Código bruto entre colchetes.
- Rótulo entre parênteses no fim.
- Vírgula ou ponto decimal.

Fechar o formato em T10 com arquivos reais.

### 3.7 LibreHardwareMonitorLib (registro para decisão)

- **Versões:** 0.9.6 estável (14/02/2026), 0.9.7-pre785 (11/11/2026). Licença MPL-2.0. Inclui net8.0, net9.0 e net10.0 [DOC].
- **Driver:** o PR #1857 trocou WinRing0 por PawnIO. O PawnIO deve ser instalado **separadamente pelo usuário**; sem ele, o app mostra um aviso e segue com fallbacks [RELATO/PR].
- **Admin:** o README diz que alguns sensores exigem administrador [DOC].
- **WinRing0:** a Microsoft classifica a detecção `VulnerableDriver:WinNT/Winring0` como válida (CVE-2020-14979) [DOC]. A lista de bloqueio de drivers vulneráveis vem ativada por padrão desde o Windows 11 22H2 [DOC].
- **Issue #2524:** ao contrário da premissa da tarefa, ela **não trata de WinRing0**. Relata perda do sensor de CPU numa Gigabyte 870E na versão "v277" (aparentemente FanControl), mesmo após atualizar o PawnIO de 2.1 para 2.2 [RELATO]. É evidência de regressões na era PawnIO, não do alerta do Defender.
- **Decisão:** nenhuma dependência na v1. Reavaliar depois da v1 só como recurso opcional que detecta um PawnIO já instalado, nunca instalando driver.

### 3.8 Versão do Windows e suporte

Ler `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion` (com `RegistryView.Registry64`):
- `DisplayVersion` (REG_SZ, por exemplo "25H2").
- `CurrentBuild` (REG_SZ, "26200").
- `UBR` (REG_DWORD).
- `EditionID` (REG_SZ, "Professional", "Core"…).

Windows 11 é build ≥ 22000. `ProductName` pode dizer "Windows 10" [RELATO]. `ReleaseId` está fixo em "2009" [RELATO]. Para o nome exibido, usar `Win32_OperatingSystem.Caption` (localizado).

Tabela de suporte (Microsoft Learn, página atualizada em 19/11/2026) [DOC]:

| Versão | Build | Fim Home/Pro | Fim Enterprise/Education | Última revisão |
|---|---|---|---|---|
| 26H2 | 26300 | 10/10/2028 | 09/10/2029 | 26300.10075 (19/11/2026) |
| 26H1* | 28000 | 14/03/2028 | 13/03/2029 | 28000.3620 |
| 25H2 | 26200 | 12/10/2027 | 10/10/2028 | 26200.10075 |
| 24H2 | 26100 | **encerrado** | 12/10/2027 | 26100.9974 (10/11/2026) |
| 23H2 | 22631 | encerrado | encerrado | 22631.7714 (OOB) |

\* 26H1 vale só para dispositivos novos de 2026 e não é oferecida como atualização a partir de 24H2 ou 25H2 [DOC].

A tabela é embutida e versionada com a data da fonte. O app mostra "dados de suporte de 19/11/2026" e **não consulta a rede**.

---

## 4. Dados ausentes e permissões parciais

Cada campo coletado é um `Medida<T>` com `Valor`, `Estado` e `Fonte`. `Estado` assume um destes valores:
- `Ok`
- `NaoSuportado`: a classe ou propriedade não existe.
- `SemPermissao`: `ManagementException` com AccessDenied, `UnauthorizedAccessException`, ou HRESULT 0x80041003 / 0x80070005.
- `NaoInformado`: null, 0 sentinela, "To be filled by O.E.M.", "Default string", string vazia.
- `Timeout`.
- `Erro`: mensagem técnica guardada no log local.

Regras:
1. Uma falha em uma classe nunca derruba o inventário. Cada consulta é isolada e tem timeout.
2. VRAM segue a ordem DXGI → registro `qwMemorySize` → registro `MemorySize` → "desconhecida". `AdapterRAM` nunca é usado se for ≥ 0xFFF00000.
3. Para `MSFT_StorageReliabilityCounter` sem elevação, a UI diz "Temperatura e desgaste exigem executar como administrador ou importar um relatório do HWMonitor/CPU-Z". O app não pede elevação sozinho na v1.
4. Para `Temperature == 0` ou `Wear == null`, mostrar "não informado pelo disco".
5. Se o log de eventos estiver inacessível (política de domínio ou CustomSD restrito), mostrar o grupo como "sem acesso" e manter os demais.
6. Se um contador PDH falhar ao ser adicionado (por exemplo, contadores corrompidos), ocultar o painel ao vivo e sugerir `lodctr /R` só como texto. O app não executa esse comando.
7. Num relatório importado, uma seção ausente vira `NaoInformado`. O relatório tem precedência sobre o WMI só nos campos que o WMI não tem: SPD, sensores e tensões.
8. Ao somar `Win32_Processor` com vários soquetes, informar "N soquetes".

---

## 5. Riscos

| Risco | Prob. | Impacto | Mitigação |
|---|---|---|---|
| Slots de vtable DXGI errados causam crash nativo | baixa | alto | T2 em VM e em hardware real; validar `cbSize` e HRESULT; isolar com try/catch (`AccessViolation` não é capturável, por isso testar bem) |
| Elevação exigida para dados de disco | alta [RELATO] | médio | degradar com clareza; importação de relatórios |
| IDs e provedores de eventos diferentes do esperado | média | médio | T7 com máquinas reais; filtrar só por ID quando o provedor variar |
| Formato TXT do CPU-Z/HWMonitor mudar | média | médio | parser tolerante + corpus de testes com relatórios reais anonimizados |
| `% Processor Utility` diverge do Gerenciador de Tarefas | alta [RELATO] | baixo | usar `% Processor Time` como principal |
| Localização (pt-BR) em `OSArchitecture`, `Caption` e contadores | alta [DOC] | baixo | `PdhAddEnglishCounterW`; usar `Architecture` numérico do processador e `Environment.Is64BitOperatingSystem` |
| Usuário instalar WinRing0 ou PawnIO por conta própria por influência do app | baixa | alto | o app não recomenda, não instala e não detecta drivers na v1 |
| Tabela de suporte do Windows desatualizar | certa | baixo | exibir a data da fonte; atualizar a cada release do app |
| Consultas WMI lentas (o provedor Storage pode levar segundos) | média | baixo | executar em paralelo e de forma assíncrona; timeout de 10 s; cache por sessão |
| `PowerOnHours` UInt16 estourar (mais de 7,4 anos) | baixa | baixo | marcar valores ≥ 65535 como "≥ 65535 h" |

---

## 6. Fontes (acessadas em 26/11/2026)

Oficiais [DOC]:
- NuGet System.Management 11.0.0 / 10.0.15 (atualizado em 10/11/2026): https://www.nuget.org/packages/System.Management
- NuGet Microsoft.Management.Infrastructure 3.0.0 (03/11/2023): https://www.nuget.org/packages/Microsoft.Management.Infrastructure
- NuGet System.Diagnostics.EventLog 11.0.0: https://www.nuget.org/packages/System.Diagnostics.EventLog
- NuGet System.Diagnostics.PerformanceCounter 11.0.0: https://www.nuget.org/packages/System.Diagnostics.PerformanceCounter
- NuGet LibreHardwareMonitorLib 0.9.6 / 0.9.7-pre785: https://www.nuget.org/packages/LibreHardwareMonitorLib
- Win32_OperatingSystem: https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-operatingsystem
- Win32_Processor: https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-processor
- Win32_PhysicalMemory: https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-physicalmemory
- Win32_VideoController: https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-videocontroller
- Win32_LogicalDisk: https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-logicaldisk
- DXGI_ADAPTER_DESC1: https://learn.microsoft.com/en-us/windows/win32/api/dxgi/ns-dxgi-dxgi_adapter_desc1
- IDXGIFactory1::EnumAdapters1: https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgifactory1-enumadapters1
- DXGI_ADAPTER_FLAG: https://learn.microsoft.com/en-us/windows/win32/api/dxgi/ne-dxgi-dxgi_adapter_flag
- MSFT_PhysicalDisk: https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-physicaldisk
- MSFT_StorageReliabilityCounter: https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-storagereliabilitycounter
- Storage Management API classes (associações): https://learn.microsoft.com/windows-hardware/drivers/storage/storage-management-api-classes
- Get-StorageReliabilityCounter: https://learn.microsoft.com/en-us/powershell/module/storage/get-storagereliabilitycounter
- Consuming Events (XPath, timediff, QueryList): https://learn.microsoft.com/en-us/windows/win32/wes/consuming-events
- Eventlog key (SDDL padrão, IU leitura): https://learn.microsoft.com/en-ca/Windows/win32/eventlog/eventlog-key
- Event logging security: https://learn.microsoft.com/hu-hu/windows/win32/eventlog/event-logging-security
- PdhAddEnglishCounterW: https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhaddenglishcounterw
- CPU usage exceeds 100% (Utility vs Time): https://learn.microsoft.com/en-us/troubleshoot/windows-client/performance/cpu-usage-exceeds-100
- Windows 11 release information (atualizada em 19/11/2026): https://learn.microsoft.com/en-us/windows/release-health/windows11-release-information
- Defender VulnerableDriver:WinNT/Winring0: https://support.microsoft.com/en-us/windows/security/threat-malware-protection/microsoft-defender-antivirus-alert-vulnerabledriver-winnt-winring0
- Microsoft recommended driver block rules: https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/design/microsoft-recommended-driver-block-rules
- CPU-Z (3.02, parâmetros -txt/-html, ini): https://www.cpuid.com/softwares/cpu-z.html
- HWMonitor (1.68; Save; CSV 1.62; utility counters): https://www.cpuid.com/softwares/hwmonitor.html
- CPUID System Monitoring SDK (exige admin; licença comercial): http://www.cpuid-pro.com/products-system-monitoring-kit.php (lido via snippet de busca; página não aberta)
- HWiNFO licenças (SHM com limite de 12 h no não-Pro): https://hwinfo.com/?p=901 (snippet) e https://www.hwinfo.com/forum/threads/important-changes-to-hwinfo64-coming-soon.7092/
- LibreHardwareMonitor README e releases: https://github.com/LibreHardwareMonitor/LibreHardwareMonitor , https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases

Relatos [RELATO]:
- LHM issue #2524 (perda do sensor de CPU, PawnIO 2.1→2.2): https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/issues/2524
- LHM PR #1857 (WinRing0 → PawnIO; instalação separada): https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/pull/1857
- FanControl #3017 (Defender HackTool:Win32/Winring0): https://github.com/Rem0o/FanControl.Releases/discussions/3017
- Slashdot/The Verge (03/2025, Defender e WinRing0): https://it.slashdot.org/story/25/03/14/1351225/windows-defender-now-flags-winring0-driver-as-security-threat-breaking-multiple-pc-monitoring-tools
- AdapterRAM limitado a 4 GB (NVIDIA forum): https://forums.developer.nvidia.com/t/how-to-query-adapter-ram-for-cards-with-more-than-4-gb-c/69955
- qwMemorySize no registro: https://forum.xojo.com/t/amount-of-vram-on-pc-windows/78299
- Get-StorageReliabilityCounter exige elevação: https://www.ninjaone.com/blog/check-nvme-ssd-disk-drive-temperature/ , https://tutorialreference.pages.dev/batch-scripting/examples/faq/batch-script-how-to-get-temperature-of-hard-drive
- Task Manager × % Processor Utility (Q&A de 26/02/2026): https://learn.microsoft.com/en-us/answers/questions/5789437/i-need-to-implement-the-c-code-to-show-cpu-utiliza
- Instâncias de GPU Engine/Adapter Memory: https://www.zabbix.com/forum/zabbix-help/53205-monitoring-windows-gpu-perf
- DisplayVersion × ReleaseId × ProductName: https://techcommunity.microsoft.com/t5/windows-management/windows-10-21h2-and-windows-11-21h2-both-show-up-as-quot-2009/td-p/2994441 , https://atmarkit.itmedia.co.jp/ait/articles/2303/29/news015.html
- Exemplos de relatório CPU-Z TXT (versões 1.55–2.18): https://forum.tomshw.it/threads/amd-1800-asus-a7v8x-x-utente-semi-esperto.154303/ , https://www.scribd.com/document/982885506/SS , https://forums.tomshardware.com/threads/computer-constantly-crashing-freezing-bsod-especially-when-running-high-end-video-games.2819927
- HWMonitor Value/Min/Max: https://forums.tomsguide.com/threads/hwmonitor-min-max-and-value.356412/post-1609549

Pendentes, a executar na Fase 1 com uma máquina Windows 11 25H2 x64 em pt-BR, conta comum:
- T1 a T11 (matriz da seção 2).
- Os slots de vtable DXGI.
- A sintaxe de `ASSOCIATORS OF` no namespace Storage.
- Os provedores e IDs de eventos.
- O layout real do TXT do HWMonitor.
- A necessidade de UAC do CPU-Z e do HWMonitor.
