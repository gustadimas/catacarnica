# Política de dados

## Fica sempre no seu PC

Tudo é gravado em `%LocalAppData%\CataCarnica`, com escrita segura (arquivo temporário + substituição com `.bak`):

| Arquivo | Conteúdo |
|---|---|
| `configuracoes.json` | Preferências (pasta do ClamAV, consentimento, retenção, limites) |
| `historico\historico.json` | Resumos de varreduras, limpezas, diagnósticos, comparações de jogo e ações (com valor anterior e relido). Retenção configurável (padrão 90 dias) e botão "Apagar histórico local" |
| `reputacao-cache.json` | Cache de respostas de reputação por SHA-256 (24 h com análise, 6 h desconhecido) e contador diário |
| `virustotal.key.dpapi` | Sua chave do VirusTotal, protegida com DPAPI da sua conta Windows. "Remover chave" apaga o arquivo |
| `clamav\db`, `clamav\freshclam.conf` | Base de assinaturas privada do ClamAV |
| `tmp\` | Lista temporária de arquivos para o `clamscan`, apagada ao terminar e ao abrir/fechar o app |

Arquivos escaneados, listagens de disco, histórico de exclusão, relatórios do CPU-Z/HWMonitor, eventos do Windows e hashes dos seus arquivos **nunca** saem do PC, nem vão para o Git ou para o Google.

## O que pode sair, e só quando você pede

| Ação | Destino | O que é enviado |
|---|---|---|
| Consultar reputação (opcional, opt-in, item a item) | `https://www.virustotal.com/api/v3/files/{sha256}` | O SHA-256 do item escolhido, sua chave (`x-apikey`), IP e agente HTTP. Nunca nome, caminho, conteúdo ou dados do PC. Sem upload, reanálise ou download. Redirecionamentos são recusados. |
| Atualizar base (freshclam) | CDN oficial do ClamAV | IP e versão do motor (comportamento do `freshclam`) |
| Links "Safety Scanner", "ESET", guias Microsoft | Navegador | Abertura de página; o app não baixa nem executa nada |

O VirusTotal pode registrar que a sua conta consultou aquele hash. A API pública é para uso pessoal e não comercial (4 consultas/min, 500/dia).

## Exportação

"Exportar resumo" no Diagnóstico gera um Markdown local com os achados (severidade, componente, evidência, fonte, horário). Revise antes de compartilhar: ele pode conter nomes de volumes, dispositivos e executáveis.
