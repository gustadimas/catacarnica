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

## Ferramentas externas usadas pelo app (instaladas separadamente pelo usuário, não redistribuídas)

| Ferramenta | Licença / termos | Relação |
|---|---|---|
| ClamAV (`clamscan`, `freshclam`, `sigtool`) | GPL-2.0 | Executado como processo externo, se instalado. Não é empacotado. |
| Microsoft Defender (`MpCmdRun.exe`) | Componente do Windows | Segunda opinião opcional |
| PresentMon | MIT (Intel) | O app só importa CSVs gerados por ele |
| CPU-Z / HWMonitor (CPUID) | Freeware, termos da CPUID | O app só importa relatórios de texto |
| VirusTotal API v3 (pública) | Termos do VirusTotal/Google: uso pessoal, não comercial | Consulta opcional por hash com chave do usuário |

## Ferramentas de desenvolvimento (skills de agente, não fazem parte do produto)

| Skill | Origem | Commit | Licença |
|---|---|---|---|
| verification-before-completion | github.com/obra/superpowers | `22f0b463` | MIT |
| run-tests | github.com/dotnet/skills | `a273ceb8` | MIT |

Antes de qualquer distribuição pública, revisar estes termos e os das APIs.
