# Avisos de terceiros

## Dependências empacotadas no executável

| Componente | Versão | Licença | Uso |
|---|---|---|---|
| .NET Runtime e Windows Desktop (WPF) | 10.0.x (LTS) | MIT | Runtime self-contained |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | MVVM (source generators) |
| System.Management | 10.0.15 | MIT | Consultas WMI |
| System.Diagnostics.EventLog | 10.0.15 | MIT | Leitura do log de eventos |
| System.Security.Cryptography.ProtectedData | 10.0.15 | MIT | DPAPI para a chave da API |

## Dependências de teste e build (não empacotadas)

| Componente | Versão | Licença |
|---|---|---|
| xunit.v3 | 4.0.3 | Apache-2.0 |
| actions/checkout | v7.0.1 (`3d3c42e5…`) | MIT |
| actions/setup-dotnet | v6.1.0 (`0f4a354d…`) | MIT |
| actions/upload-artifact | v7.0.2 (`cf430e03…`) | MIT |

## Código de detecção, sensores e captura (v2)

Todo o código de sensores, captura de FPS (ETW) e do motor de varredura próprio (Aho-Corasick, parser PE, leitor de atalhos, descompressor MS-OVBA, regras `cc-regras/1`, base `.ccb`, quarentena) foi escrito para o CataCarniça. Nenhum código de ClamAV, YARA, PresentMon, LibreHardwareMonitor, CPU-Z, HWMonitor, WinUtil, Optimizer, AtlasOS, NVIDIA Profile Inspector, CapFrameX ou antivírus comercial foi copiado ou descompilado; de projetos abertos só foram estudadas ideias (ver o doc de auditoria). Fatos públicos (GUIDs e IDs de eventos ETW, layouts de estruturas do Windows SDK, formatos MS-SHLLINK/MS-OVBA) vêm da documentação citada em `docs/research/v2`.

| API ou dado | Origem | Relação |
|---|---|---|
| NVML (`nvml.dll`), ADLX (`amdadlx64.dll`), IGCL (`ControlLib.dll`) | Instaladas pelos drivers NVIDIA/AMD/Intel | Chamadas por P/Invoke próprio se existirem; não redistribuídas |
| NVAPI (`nvapi64.dll`, configurações DRS) | Instalada pelo driver NVIDIA; IDs e estruturas da documentação pública docs.nvidia.com/nvapi | P/Invoke próprio; não redistribuída |
| SystemRestore (WMI), `EnumDisplaySettings`/`ChangeDisplaySettingsEx`, registro | Windows | APIs do sistema |
| WinVerifyTrust, AMSI, ETW, PDH, DPAPI | Windows | APIs do sistema |
| Listas do abuse.ch (MalwareBazaar: SHA-256 e certificados; ThreatFox: servidores e SHA-256) | Termos de uso da abuse.ch (uso não comercial com Auth-Key) | Baixadas com a chave do usuário (uma vez por dia, só com a chave salva); não redistribuídas |

## Ferramentas externas usadas pelo app (instaladas separadamente pelo usuário, não redistribuídas)

| Ferramenta | Licença / termos | Relação |
|---|---|---|
| Microsoft Defender (`MpCmdRun.exe`) | Componente do Windows | Segunda opinião opcional |
| CPU-Z / HWMonitor (CPUID) | Freeware, termos da CPUID | O app só importa relatórios de texto |
| VirusTotal API v3 (pública) | Termos do VirusTotal/Google: uso pessoal, não comercial | Consulta opcional por hash com chave do usuário |

## Ferramentas de desenvolvimento (skills de agente, não fazem parte do produto)

| Skill | Origem | Commit | Licença |
|---|---|---|---|
| verification-before-completion | github.com/obra/superpowers | `22f0b463` | MIT |
| run-tests | github.com/dotnet/skills | `a273ceb8` | MIT |

Antes de qualquer distribuição pública, revisar estes termos e os das APIs.
