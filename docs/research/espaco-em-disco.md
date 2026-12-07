# Espaço em disco: o que os melhores fazem e o que o CataCarniça vai usar

Pesquisa de 07/12/2026 (pedido do Dev: "melhore o espaço em disco… mais objetivo… de acordo com fontes, projetos parecidos e repositórios").
Regra do projeto: nenhum código aberto no produto; só ideias e documentação oficial.

## Projetos parecidos

| Projeto | Ideia que vale pegar | Observação |
|---|---|---|
| WizTree | Lê a MFT do NTFS direto: um disco de 256 GB em ~1,4 s. Precisa de administrador (o CataCarniça já roda assim). Sem NTFS, cai para a varredura pasta a pasta. | Proprietário; só a ideia. |
| WinDirStat / SpaceSniffer | Mapa por pastas e por tipo de arquivo (extensão), com cores. | Bom no "detalhado", confuso como primeira tela. |
| TreeSize | Árvore de pastas com tamanho e %, idade dos arquivos. | Mostra dados enquanto varre. |
| Configurações do Windows › Armazenamento | Uma barra por categoria: Apps instalados, Arquivos temporários, Sistema e reservado, Documentos, Imagens, Vídeos, Música, Outros. Recomendações de limpeza: temporários, arquivos grandes ou não usados, apps não usados. | Melhor modelo para a visão "normal": todo mundo entende. |
| Limpeza de Disco (cleanmgr) | Cada categoria é um "manipulador" registrado em `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches`, com a interface COM IEmptyVolumeCache: `GetSpaceUsed` diz quanto libera e `Purge` apaga. Inclui Limpeza do Windows Update, Arquivos de Otimização de Entrega, Cache de Sombreador DirectX, Miniaturas, Relatórios de Erros, Arquivos temporários de instalação, Logs de atualização, Pacotes de driver antigos. | Usar os manipuladores do próprio Windows é o jeito seguro e oficial para as categorias do sistema. |
| BleachBit (CleanerML / winapp2.ini) | Uma "receita" por programa (Chrome, Edge, Firefox, Steam…) com caminhos de cache, separando cache de histórico/senhas. | Só a ideia; as receitas do CataCarniça são escritas aqui, restritas a cache. |
| Czkawka / dupeGuru / fclones | Repetidos em 3 passos: agrupa por tamanho → hash parcial (início/fim do arquivo) → hash completo só de quem sobrou; ignora links físicos; cache dos hashes. | Rápido e seguro (nunca chama de repetido sem o hash completo). |

## O que é seguro apagar (fontes oficiais)

- Microsoft "Free up drive space in Windows" e "Storage settings": temporários, Lixeira, arquivos de otimização de entrega, limpeza do Windows Update, Windows.old (com o aviso de que some a volta para a versão anterior).
- Limpeza de Disco: Cache de Sombreador DirectX, Miniaturas e Arquivos de Otimização de Entrega se recriam sozinhos; custo é só o primeiro carregamento mais lento.
- Cache de navegador: o próprio navegador refaz; fechar o navegador antes evita arquivos presos.

## Decisões técnicas

1. **Varredura rápida:** NTFS + administrador → leitura direta da MFT (formato documentado pela Microsoft; código próprio). Outro sistema de arquivos ou falha → varredura pasta a pasta, em paralelo.
2. **Permissões:** o app já roda como administrador; durante a análise liga o privilégio de backup do Windows (SeBackupPrivilege) para ler pastas protegidas sem mudar permissão nenhuma. Só fica de fora o que está em uso naquele instante.
3. **Categorias do sistema:** pelos manipuladores do Windows (IEmptyVolumeCache), com o tamanho que o próprio Windows calcula.
4. **Caches de programas:** receitas próprias por programa, só cache (nunca senhas, histórico, abas, saves ou configurações de jogo).
5. **Repetidos:** tamanho → hash parcial → hash completo; mínimo de 1 MB; nunca dentro de pastas do Windows, de programas ou de jogos.

## Fontes

- Microsoft — Free up drive space in Windows: https://support.microsoft.com/en-us/windows/free-up-drive-space-in-windows-85529ccb-c365-490d-b548-831022bc9b32
- Microsoft — Storage settings in Windows: https://support.microsoft.com/en-us/help/4027321/
- Microsoft — Manage drive space with Storage Sense: https://support.microsoft.com/ja-JP/Windows/Experience/Storage-FileManagement/manage-drive-space-with-storage-sense
- Microsoft — Creating a Disk Cleanup Handler: https://learn.microsoft.com/en-us/windows/win32/lwef/disk-cleanup
- Microsoft — IEmptyVolumeCache: https://learn.microsoft.com/windows/win32/api/emptyvc/nn-emptyvc-iemptyvolumecache
- Microsoft — IEmptyVolumeCache::GetSpaceUsed: https://msdn.microsoft.com/en-us/library/bb762014(v=vs.85).aspx
- Wikipedia — Disk Cleanup (categorias): https://en.wikipedia.org/wiki/Disk_Cleanup
- WizTree (site oficial): https://diskanalyzer.com/
- ghacks — WizTree, MFT e administrador: https://www.ghacks.net/2017/08/31/wiztree-3-0-released-fastest-large-file-finder-for-windows/
- PCWorld — WizTree, tempos de varredura: https://www.pcworld.com/article/2036835/review-find-out-whats-taking-up-space-on-your-drive-in-seconds-with-wiztree.html
- Czkawka — instruções (tamanho, pré-hash, hash): https://github.com/schmik/czkawka/blob/master/instructions/Instruction.md
- BleachBit — documentação: https://docs.bleachbit.org/
- O&O SystemCleaner — categorias e riscos: https://manuals.oo-software.com/oosystemcleaner/docs/features/categories
- Dell — Free up disk space (lista da Limpeza de Disco): https://www.dell.com/support/kbdoc/en-us/000133190
