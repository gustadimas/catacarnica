# Frente E — Armazenamento e limpeza (Fase 0, pesquisa)

Data da pesquisa: 26/11/2026. Alvo: Windows 11 x64, C# .NET 10 LTS + WPF, conta comum (sem elevação), execução local e sob demanda.
Legenda de evidência: **[DOC]** confirmado na documentação oficial · **[RELATO]** issue, fórum ou Q&A · **[PENDENTE]** não verificado, exige teste ou leitura adicional.
O conteúdo web foi tratado como dado. Nenhum binário foi baixado.

---

## 1. Resumo de decisões

1. **Varredura sem elevação, sem MFT.** Ler a MFT exige administrador: WizTree [DOC FAQ] e WinDirStat 2.5.0 ("direct NTFS MFT scanning", "elevation eligibility detection") [DOC CHANGELOG]. O CataCarniça roda como usuário comum e usa enumeração de diretório. Nunca pede UAC.
2. **O motor de enumeração é próprio, com uma pilha explícita.** Ele usa `GetFileInformationByHandleEx(FileIdExtdDirectoryInfo=19)` com um handle por **diretório**. Cada entrada já traz `EndOfFile` (tamanho lógico), `AllocationSize` (tamanho alocado), `FileAttributes`, `ReparsePointTag` e `FileId` (128 bits) **sem abrir cada arquivo** [DOC]. O fallback é `FileSystemEnumerable<T>` com `FindTransform` e `RecurseSubdirectories=false`, que dá lógico e atributos; o alocado vem de `GetCompressedFileSizeW` sob demanda.
3. **Nunca seguir reparse points.** Toda entrada com `FILE_ATTRIBUTE_REPARSE_POINT (0x400)` é registrada como nó "link" de tamanho 0 e não é empilhada. Os tags `0xA0000003` (junction/mount point) e `0xA000000C` (symlink) são rotulados. O comportamento padrão do .NET ao recursar links é controverso: dotnet/runtime#52666 pede uma opção "DoNotFollowDirectoryLinks" [RELATO]. Por isso a recursão é nossa.
4. **Placeholders de nuvem nunca são abertos para leitura.** Atributos `RECALL_ON_OPEN (0x40000)`, `RECALL_ON_DATA_ACCESS (0x400000)`, `OFFLINE (0x1000)` e `UNPINNED (0x100000)` marcam o item como "na nuvem". Ele entra no ranking pelo `AllocationSize` (alocado local) e vai para a categoria **Gerenciar no app de origem**. A exclusão permanente fica desabilitada para esses itens.
5. **Os tamanhos exibidos** são o lógico (`EndOfFile`) e o alocado (`AllocationSize`). Hard links são deduplicados por `(VolumeSerialNumber64, FileId128)` dentro da varredura, e o primeiro caminho visto "possui" o tamanho. O Sysinternals DU também deduplica por padrão (`-u` conta cada instância) [DOC].
6. **Lixeira via `IFileOperation`** (COM, thread STA dedicada), com `FOFX_RECYCLEONDELETE` e `FOF_WANTNUKEWARNING`, **sem** `FOF_NOCONFIRMATION`. Um sink `IFileOperationProgressSink` audita cada item: `psiNewlyCreated == NULL` indica exclusão permanente [DOC]. `SHFileOperationW` e `Microsoft.VisualBasic.FileIO` ficam fora: excluem permanentemente sem avisar quando o item não cabe na Lixeira [RELATO SO 21406508].
7. **A Lixeira só fica habilitada em volume elegível**: local, fixo, NTFS ou ReFS, com `SHQueryRecycleBinW` OK. Em volume de rede, removível ou sem Lixeira, o botão "Enviar para a Lixeira" fica desabilitado e o app explica o motivo.
8. **A exclusão permanente é uma ação separada**, com uma segunda confirmação digitada. Ela apaga só arquivos (`File.Delete`) e diretórios vazios (`Directory.Delete(path)` não recursivo), em pós-ordem própria e sem seguir links. Somente-leitura, em uso, placeholder e `DeletePending` são pulados e relatados, nunca forçados.
9. **Revalidação imediata antes da ação.** O snapshot `(serial64, fileId128, EndOfFile, LastWriteTimeUtc, atributos)` da prévia precisa bater com uma releitura feita com handle de acesso 0. Qualquer divergência cancela o item.
10. **A classificação é explicável e baseada em evidência.** Cada recomendação cita a regra e o indício encontrado, por exemplo "Unity: `Assets/` e `ProjectSettings/ProjectVersion.txt` presentes". Uma pasta chamada `Library` nunca é marcada só pelo nome.
11. **Integração com o Windows:** botão "Abrir limpeza do Windows" → `ms-settings:storagerecommendations` / `ms-settings:storagesense` [DOC]. "Mostrar no Explorador" usa `SHOpenFolderAndSelectItems`, com fallback para `explorer.exe /select,"<caminho>"`.

---

## 2. Matriz de capacidades

| capacidade | candidato | Windows e arquitetura | permissão | dados enviados | licença ou termos | custo e quotas | falhas conhecidas | teste a executar | decisão |
|---|---|---|---|---|---|---|---|---|---|
| Referência: analisador | WinDirStat 2.8.0 (02/08/2026; beta 2.8.1 em 16/08/2026) | Windows; C++ | Sem admin usa enumeração; admin habilita MFT e privilégios de backup (2.0.1/2.5.0) | Nenhum | GPL v2 (repo) — só referência, não reutilizar código | — | 2.6.1 corrigiu enumeração de reparse; 2.6.2 deixou de baixar ícones de arquivos offline | Comparar totais CataCarniça × WinDirStat no mesmo volume, sem admin | Referência de UX e validação de totais |
| Referência: analisador | WizTree 4.3x (4.33 em 16/09/2026) | Windows/macOS/Linux | MFT rápida só com admin [DOC FAQ]; sem admin: mais lento, não vê pastas de outros usuários nem hard links [RELATO Wilders] | Nenhum | Proprietário, gratuito para uso pessoal [RELATO AlternativeTo]; licença paga para empresa | — | Pasta OneDrive escaneada errado em modo não-admin (corrigido) [RELATO Neowin] | Comparar com resultado não-admin | Só referência; não depender |
| Referência: CLI | Sysinternals DU v1.63 (05/11/2026) | Windows | Usuário comum | Nenhum | Termos Sysinternals | — | Página não define "SizeOnDisk" [DOC] | `du -c -l 1 <fixture>` × nosso CSV | Oráculo de testes (instalado à parte, nunca embarcado) |
| Listar volumes | `DriveInfo.GetDrives()` + `GetVolumeInformationW` + `GetDiskFreeSpaceExW` | Win XP+ | Comum | Nenhum | .NET MIT / Win32 | Barato; `IsReady=false` em leitor vazio | `IOException` com unidade não pronta [DOC] | Pen drive removido durante listagem; unidade de rede desconectada | Adotar; `AvailableFreeSpace` (com cotas) como principal |
| Enumerar rápido com alocado | `GetFileInformationByHandleEx(FileIdExtdDirectoryInfo)` | Doc de classe: Win8+ (página da struct diz "client: None supported" — inconsistência) | Comum; `FILE_LIST_DIRECTORY` no diretório | Nenhum | Win32 | 1 handle/diretório, buffer 64 KiB | Sem `NumberOfLinks`; FAT/exFAT/rede podem não suportar → fallback | Win11 NTFS, ReFS (Dev Drive), exFAT, SMB | Adotar como primário |
| Enumerar (fallback) | `FileSystemEnumerable<T>` + `EnumerationOptions{RecurseSubdirectories=false, IgnoreInaccessible=true, AttributesToSkip=0}` | .NET 10 | Comum | Nenhum | MIT | Sem alocado; sem fileId | Padrão `AttributesToSkip = Hidden\|System` [PENDENTE: confirmar default] | Fixtures ocultas e de sistema aparecem | Adotar como fallback |
| Tamanho alocado (arquivo isolado) | `GetCompressedFileSizeW` | XP+ | Comum | Nenhum | Win32 | 1 abertura por arquivo | Symlink → retorna o do **alvo** [DOC]; efeito em placeholder [PENDENTE] | Placeholder OneDrive não hidrata (medir `RECALL_*` antes/depois) | Só sob demanda (detalhe de item) |
| Identidade e links | `GetFileInformationByHandleEx(FileStandardInfo=1, FileIdInfo=18)` | Win8+ (FileIdInfo) | Acesso 0 + `BACKUP_SEMANTICS\|OPEN_REPARSE_POINT\|OPEN_NO_RECALL` | Nenhum | Win32 | 1 CreateFile + 2 chamadas/arquivo (~dezenas de µs) [PENDENTE: medir] | Antivírus pode interceptar o open [RELATO cfapi Q&A] | Benchmark de 100k arquivos; contador de hidratação | Revalidação e detalhe; não na varredura |
| Lixeira | `IFileOperation` (CLSID `3AD05575-…`) | Vista+; `FOFX_RECYCLEONDELETE` Win8+ | Comum | Nenhum | Shell | STA obrigatório [DOC] | `FOF_WANTNUKEWARNING` ignorado com `FOF_NOCONFIRMATION` em FS virtual (WinFsp) [RELATO DOpus 2022] | Matriz T-R1…T-R8 (§5) | Adotar |
| Lixeira (alternativas) | `SHFileOperationW`, `VisualBasic.FileIO.DeleteFile(SendToRecycleBin)` | — | Comum | Nenhum | — | — | Arquivo grande demais → excluído permanente sem exceção [RELATO SO 21406508]; VB usa SHFileOperation internamente [DOC source.dot.net NativeMethods.vb] | — | **Rejeitar** |
| Exclusão permanente | `File.Delete` / `Directory.Delete(path)` | .NET 10 | Comum | Nenhum | MIT | — | `UnauthorizedAccessException` para somente-leitura e exe em uso; `IOException` em uso [DOC]; arquivo inexistente não lança [DOC] | T-P1…T-P6 | Adotar, restrito |
| Abrir no Explorador | `SHOpenFolderAndSelectItems` / `explorer.exe /select,"p"` | XP+ | Comum | Nenhum | Shell | — | CoInitialize obrigatório [DOC]; vírgula no caminho exige aspas [RELATO MS Q&A 2026-01] | Caminho com vírgula, espaço, >260 | Adotar; API primária |
| Limpeza oficial | `ms-settings:storagesense`, `:storagerecommendations`, `:storagepolicies`, `:savelocations`, `:disksandvolumes` | Win10/11 | Comum | Nenhum | — | — | Sem URI dedicada para "Arquivos temporários" [DOC] | `Process.Start(new ProcessStartInfo(uri){UseShellExecute=true})` | Adotar como atalhos |

---

## 3. Contratos técnicos

### 3.1 Constantes (hex)

| Grupo | Nome | Valor | Fonte |
|---|---|---|---|
| Atributo | `FILE_ATTRIBUTE_READONLY` / `HIDDEN` / `SYSTEM` / `DIRECTORY` | 0x1 / 0x2 / 0x4 / 0x10 | DOC |
| Atributo | `SPARSE_FILE` / `REPARSE_POINT` / `COMPRESSED` / `OFFLINE` | 0x200 / 0x400 / 0x800 / 0x1000 | DOC |
| Atributo | `RECALL_ON_OPEN` (só em classes de enumeração; colide com `EA`) | 0x00040000 | DOC |
| Atributo | `PINNED` / `UNPINNED` / `RECALL_ON_DATA_ACCESS` | 0x00080000 / 0x00100000 / 0x00400000 | DOC |
| Reparse tag | `IO_REPARSE_TAG_MOUNT_POINT` (junction + mount) / `SYMLINK` | 0xA0000003 / 0xA000000C | DOC |
| CreateFile | `FILE_FLAG_BACKUP_SEMANTICS` (obrigatório para diretório) | 0x02000000 | DOC |
| CreateFile | `FILE_FLAG_OPEN_REPARSE_POINT` | 0x00200000 | DOC |
| CreateFile | `FILE_FLAG_OPEN_NO_RECALL` ("should not be transported back to local storage") | 0x00100000 | DOC |
| Acesso | `FILE_READ_ATTRIBUTES` / `FILE_LIST_DIRECTORY` | 0x80 / 0x1 | PENDENTE (página "File Access Rights" não aberta) |
| Share | `FILE_SHARE_READ\|WRITE\|DELETE` | 0x7 | PENDENTE |
| Info class | `FileStandardInfo` / `FileAttributeTagInfo` / `FileIdInfo` / `FileIdExtdDirectoryInfo` / `…RestartInfo` | 1 / 9 / 18 / 19 / 20 | DOC |
| Volume flags | `FILE_FILE_COMPRESSION` / `VOLUME_QUOTAS` / `SUPPORTS_SPARSE_FILES` / `SUPPORTS_REPARSE_POINTS` | 0x10 / 0x20 / 0x40 / 0x80 | DOC |
| Volume flags | `READ_ONLY_VOLUME` / `SUPPORTS_HARD_LINKS` / `SUPPORTS_OPEN_BY_FILE_ID` / `SUPPORTS_BLOCK_REFCOUNTING` | 0x00080000 / 0x00400000 / 0x01000000 / 0x08000000 | DOC |
| FOF | `FOF_SILENT` / `FOF_NOCONFIRMATION` / `FOF_ALLOWUNDO` / `FOF_NOCONFIRMMKDIR` / `FOF_NOERRORUI` / `FOF_NORECURSION` / `FOF_WANTNUKEWARNING` | 0x4 / 0x10 / 0x40 / 0x200 / 0x400 / 0x1000 / 0x4000 | DOC |
| FOFX | `FOFX_RECYCLEONDELETE` (Win8+) / `FOFX_EARLYFAILURE` / `FOFX_ADDUNDORECORD` (Win8+) | 0x00080000 / 0x00100000 / 0x20000000 | DOC |
| TSF | `TSF_DELETE_RECYCLE_IF_POSSIBLE` | 0x80 | DOC |
| SHOpen | `OFASI_EDIT` / `OFASI_OPENDESKTOP` | 0x1 / 0x2 | DOC |

**Flags propostas para a Lixeira:** `FOFX_RECYCLEONDELETE | FOFX_ADDUNDORECORD | FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR | FOF_WANTNUKEWARNING | FOF_NOERRORUI | FOFX_EARLYFAILURE` = **0x20184640**. `SetOperationFlags` **substitui** o padrão (`FOF_ALLOWUNDO|FOF_NOCONFIRMMKDIR`) [DOC]. `FOFX_EARLYFAILURE` só vale junto com `FOF_NOERRORUI` [DOC]. Não usar `FOF_NOCONFIRMATION` [RELATO]. [PENDENTE T-R3: confirmar que `FOF_NOERRORUI` não suprime o aviso de nuke; se suprimir, retirar `NOERRORUI|EARLYFAILURE` → 0x20084240.]

### 3.2 P/Invoke (kernel32, `SetLastError=true`, Unicode)

```csharp
SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
    IntPtr lpSecurityAttributes, uint dwCreationDisposition /*OPEN_EXISTING=3*/,
    uint dwFlagsAndAttributes, IntPtr hTemplateFile);
bool GetFileInformationByHandleEx(SafeFileHandle h, int FileInformationClass, void* buf, uint size);
uint GetCompressedFileSizeW(string lpFileName, out uint lpFileSizeHigh);
   // INVALID_FILE_SIZE=0xFFFFFFFF e GetLastError()!=0 => falha [DOC]
bool GetDiskFreeSpaceW(string root, out uint sectorsPerCluster, out uint bytesPerSector,
    out uint freeClusters, out uint totalClusters);       // cluster = spc*bps
bool GetDiskFreeSpaceExW(string dir, out ulong freeToCaller, out ulong total, out ulong totalFree);
bool GetVolumeInformationW(string root /* "C:\\" com barra final obrigatória [DOC] */,
    char[] volName, uint volNameSize, out uint serial32, out uint maxComp, out uint fsFlags,
    char[] fsName, uint fsNameSize);
```

- **Abrir handle para metadados sem recall:** `CreateFileW(path, 0 /*ou FILE_READ_ATTRIBUTES*/, 0x7, 0, 3, 0x02000000|0x00200000|0x00100000, 0)`. Acesso 0 permite consultar atributos "even if GENERIC_READ access would have been denied" [DOC CreateFileW].
- **Enumerar diretório:** `CreateFileW(dir, FILE_LIST_DIRECTORY, 0x7, 0, 3, 0x02000000|0x00200000, 0)`. Depois, chamar em loop `GetFileInformationByHandleEx(h, 20 /*Restart*/ na 1ª vez, 19 depois, buf64KiB)` até `ERROR_NO_MORE_FILES (18)`.
- **Caminhos longos:** prefixo `\\?\` / `\\?\UNC\` em todas as chamadas Win32 [DOC GetCompressedFileSizeW].

### 3.3 Layouts (StructLayout Sequential; LARGE_INTEGER = long)

```
FILE_STANDARD_INFO  { long AllocationSize; long EndOfFile; uint NumberOfLinks;
                      byte DeletePending; byte Directory; }            // 22 bytes + padding → 24
FILE_ID_128         { fixed byte Identifier[16]; }                     // winnt.h [PENDENTE ver página]
FILE_ID_INFO        { ulong VolumeSerialNumber; FILE_ID_128 FileId; }  // 24 bytes
FILE_ID_EXTD_DIR_INFO { uint NextEntryOffset; uint FileIndex; long CreationTime; long LastAccessTime;
                      long LastWriteTime; long ChangeTime; long EndOfFile; long AllocationSize;
                      uint FileAttributes; uint FileNameLength /*bytes*/; uint EaSize;
                      uint ReparsePointTag; FILE_ID_128 FileId; char FileName[]; }  // offset nome = 88
```

**Atenção:** `GetVolumeInformationW` devolve um serial de **32 bits** e `FILE_ID_INFO` um de **64 bits**. A chave de identidade usa **somente** o de 64 bits, obtido com `FileIdInfo` no handle da raiz da varredura. Os dois nunca se misturam.

### 3.4 COM — IFileOperation (shell32, Vista+)

| Item | GUID | Fonte |
|---|---|---|
| CLSID_FileOperation | `3AD05575-8857-4850-9277-11B85BDB8E09` | Wine IDL [RELATO/secundária]; enunciado da tarefa |
| IID_IFileOperation | `947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8` | Wine IDL [secundária] — [PENDENTE conferir no shobjidl_core.h do SDK] |
| IID_IFileOperationProgressSink | `04B0F1A7-9490-44BC-96E1-4296A31252E2` | source.dot.net (CsWin32, WinForms) [DOC-código MS] |
| IID_IShellItem | `43826D1E-E718-42EE-BC55-A1E261C37BFE` | source.dot.net / referencesource [DOC-código MS] |

Ordem da vtable de `IFileOperation`, depois de IUnknown (Wine IDL; [PENDENTE] conferir no SDK): Advise, Unadvise, SetOperationFlags, SetProgressMessage, SetProgressDialog, SetProperties, SetOwnerWindow, ApplyPropertiesToItem, ApplyPropertiesToItems, RenameItem, RenameItems, MoveItem, MoveItems, CopyItem, CopyItems, DeleteItem, DeleteItems, NewItem, PerformOperations, GetAnyOperationsAborted.

Ordem de `IFileOperationProgressSink` (índices 3–18, confirmada em source.dot.net): StartOperations, FinishOperations(hr), PreRenameItem, PostRenameItem, PreMoveItem, PostMoveItem, PreCopyItem, PostCopyItem, **PreDeleteItem(uint dwFlags, IShellItem psi)**, **PostDeleteItem(uint dwFlags, IShellItem psi, int hrDelete, IShellItem psiNewlyCreated)**, PreNewItem, PostNewItem, UpdateProgress(uint, uint), ResetTimer, PauseTimer, ResumeTimer.

```csharp
[DllImport("shell32", CharSet=CharSet.Unicode, PreserveSig=true)]
static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, in Guid riid, out IntPtr ppv);
[DllImport("shell32")] static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr[] apidl, uint dwFlags);
[DllImport("shell32", CharSet=CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr pbc, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);
[DllImport("shell32", CharSet=CharSet.Unicode)] static extern int SHQueryRecycleBinW(string root, ref SHQUERYRBINFO info); // {uint cbSize; long i64Size; long i64NumItems} [PENDENTE pack]
```

Sequência: (1) thread dedicada com `SetApartmentState(STA)` — a interface "can only be applied in a single-threaded apartment" [DOC]; (2) `CoCreateInstance(CLSID_FileOperation)`; (3) `SetOwnerWindow(hwnd da janela WPF)`; (4) `SetOperationFlags(0x20184640)`; (5) `Advise(sink)`; (6) `DeleteItem(psi, null)` para cada item revalidado; (7) `PerformOperations()`; (8) `GetAnyOperationsAborted(out bool)`; (9) `Unadvise`; (10) liberar com `Marshal.ReleaseComObject` na própria STA. Preferir `[GeneratedComInterface]`/`ComWrappers` (.NET 8+) a `[ComImport]` para compatibilidade com trimming [PENDENTE: decidir na Frente de arquitetura].

**Semântica do sink:**
- `hrDelete` é o resultado real da exclusão, não o de `DeleteItem` [DOC].
- `psiNewlyCreated != null` significa que o item foi para a Lixeira; `null` significa que foi apagado definitivamente [DOC].
- Retornar falha em `PostDeleteItem` cancela as operações seguintes [DOC].
- **Guarda proposta:** em `PreDeleteItem`, se `(dwFlags & 0x80) == 0`, retornar `HRESULT_FROM_WIN32(ERROR_CANCELLED)=0x800704C7` para bloquear a exclusão não-reciclável. [PENDENTE T-R4: a documentação diz apenas que "some values can be set or changed during the delete operation"; ainda não se sabe se o Shell limpa o bit 0x80 antes do Pre quando não pode reciclar.]

### 3.5 URIs e comandos

`ms-settings:storagesense` (Armazenamento) · `ms-settings:storagepolicies` (Sensor de Armazenamento) · `ms-settings:storagerecommendations` (Recomendações de limpeza) · `ms-settings:savelocations` · `ms-settings:disksandvolumes` — todas [DOC, página atualizada em 02/11/2026]. Não há URI própria para "Arquivos temporários" [DOC].
Fallback do Explorador: `ProcessStartInfo("explorer.exe") { ArgumentList = { "/select," + caminho } }`. **Não** usar `ArgumentList`, porque ele cita o argumento inteiro. Montar `Arguments = "/select,\"" + caminho + "\""`, com `/select,` fora das aspas e sem espaço depois da vírgula [RELATO wonkodv, MS Q&A]. O código de saída do explorer não é confiável [RELATO].

---

## 4. Política de exclusão

### 4.1 Pré-condições (todas obrigatórias)
1. O item vem de uma varredura concluída nesta sessão e o usuário o selecionou explicitamente. Nada é selecionado por padrão, nem mesmo um "Candidato".
2. A categoria não é **Protegido**. Itens **Gerenciar no app de origem** abrem o app/Configurações em vez de excluir.
3. O caminho não fica sob raízes protegidas: `%WINDIR%`, `%ProgramFiles%`, `%ProgramFiles(x86)%`, `%ProgramData%`, `\$Recycle.Bin`, `\System Volume Information`, `\Recovery`, raiz de volume, `%USERPROFILE%` (a raiz em si), pastas conhecidas inteiras (Documentos, Imagens…), `Saved Games`, `Documents\My Games`.
4. Nenhum ancestral do item, entre a raiz da varredura e ele, é um reparse point (proteção contra troca por junction; ver o contexto do RedirectionGuard no blog MSRC 2025).
5. Ação Lixeira: o volume é elegível (§1.7) e o item não é placeholder de nuvem.
6. Lote ≤ 500 itens e ≤ tamanho estimado da Lixeira [PENDENTE: ler a cota por volume].

### 4.2 Revalidação (logo antes de `DeleteItem` ou `File.Delete`)
- Abrir com acesso 0 e `BACKUP_SEMANTICS|OPEN_REPARSE_POINT|OPEN_NO_RECALL`, depois ler `FileIdInfo`, `FileStandardInfo` e `FileAttributeTagInfo`/`FileBasicInfo`.
- Comparar com a prévia: `serial64`, `fileId128`, `EndOfFile` (arquivos), `LastWriteTimeUtc`, presença de `REPARSE_POINT` e de `RECALL_*`.
- Diretórios: comparar só a identidade e os atributos. O total recursivo não é revalidado, mas a UI avisa "o conteúdo pode ter mudado desde a análise" se `LastWriteTime` do diretório mudou.
- `DeletePending == TRUE`: pular, com o motivo "já em exclusão".
- Divergência: o item é cancelado e marcado "mudou desde a análise — reanalise". O lote continua com os outros itens; só `EARLYFAILURE` interrompe o lote no IFileOperation.
- Fechar o handle antes de agir. Fica um risco residual de TOCTOU (§6, risco 2).

### 4.3 Enviar para a Lixeira (ação padrão)
Usa IFileOperation (§3.4). O resultado de cada item vai para um log local (JSON): caminho, identidade, `hrDelete` e `reciclado = psiNewlyCreated != null`. Se algum item foi apagado definitivamente, a UI mostra um alerta vermelho e o registro fica no log. Depois de dois casos assim, a ação Lixeira é desabilitada no volume até a próxima varredura.

### 4.4 Exclusão permanente (ação separada)
- Exige uma segunda confirmação digitada, com o total em bytes e o número de itens.
- Percorre a árvore em pós-ordem, com uma pilha própria e sem seguir links. Nos arquivos usa `File.Delete`. Nos links, apaga o próprio link (`Directory.Delete(link)` remove a junction, não o alvo [DOC Directory.Delete]). Nos diretórios vazios usa `Directory.Delete(path)` (não recursivo).
- Mapeamento de erros: `UnauthorizedAccessException` → "somente-leitura, sem permissão ou executável em uso"; `IOException` → "em uso" (sharing violation `0x80070020`) ou diretório não vazio. Nada é tentado de novo automaticamente.
- **Desabilitado na v1:** limpar o atributo somente-leitura, tomar posse, mudar ACL, matar processos, agendar exclusão no reboot, apagar placeholders de nuvem (apagaria na nuvem), elevar privilégio e excluir em volume de rede.

### 4.5 Regras de classificação (explicáveis)

| Regra | Evidência exigida | Categoria | Texto mostrado |
|---|---|---|---|
| Temp do usuário | Caminho = `Path.GetTempPath()` (= `%LocalAppData%\Temp`) e item com `LastWriteTime` > N dias (padrão 7) | Candidato à limpeza | "Arquivo temporário sem modificação há X dias" |
| Temp recente ou em uso | Idem, mas ≤ N dias ou aberto | Revisar antes | — |
| Caches de navegador | `…\Google\Chrome\User Data\*\Cache`, `…\Microsoft\Edge\…\Cache`, `…\Mozilla\Firefox\Profiles\*\cache2` | Gerenciar no app de origem | "Limpe pelo navegador" |
| `Windows.old` | Raiz do volume do sistema | Gerenciar no app de origem → `ms-settings:storagesense` ("Instalações anteriores do Windows"); apagado automaticamente em 10 dias [DOC support] | — |
| `$Recycle.Bin`, `System Volume Information`, `pagefile.sys`, `hiberfil.sys`, `swapfile.sys`, `%WINDIR%`, `Program Files*`, `ProgramData` | Caminho e atributos System | Protegido | "Gerenciado pelo Windows" |
| Saves de jogos | `%USERPROFILE%\Saved Games`, `Documents\My Games` | Protegido | — |
| Launchers | `…\steamapps`, `…\Epic Games`, `…\EpicGamesLauncher`, GOG, Xbox (`WindowsApps`, `XboxGames`) | Gerenciar no app de origem | "Desinstale pelo launcher" |
| Unity `Library/` | Pasta-irmã `Assets/` **e** `ProjectSettings/ProjectVersion.txt` (e, idealmente, `Packages/manifest.json`) | Revisar antes. Pode ser Candidato se o editor não estiver aberto (`Temp/UnityLockfile` ausente [PENDENTE]) | "Cache regenerável; reabrir o projeto reimporta tudo (pode levar muito tempo)" [DOC Unity 6000.0] |
| Unity `Temp/`, `Logs/`, `obj/` | Mesma evidência | Candidato (Temp só com o editor fechado) | — |
| `node_modules` | `package.json` irmão (`package-lock.json`/`pnpm-lock.yaml` reforçam) | Revisar antes | "Restaurável com npm/pnpm install" |
| .NET `bin/` e `obj/` | `*.csproj`/`*.fsproj`/`*.vbproj` irmão | Candidato | "Recriado no build" |
| Pasta chamada `Library` sem a evidência acima | — | **Sem recomendação** | — |
| Placeholder de nuvem | `RECALL_*`/`OFFLINE`/`UNPINNED` | Gerenciar no app de origem | "Libere espaço pelo OneDrive" |

Os caminhos de navegador e launcher são heurísticas [PENDENTE: confirmar cada um em máquina real].

---

## 5. Plano de testes (fixtures descartáveis)

Raiz: `%TEMP%\CataCarnica-fx-<guid>\`, criada pelo script `tests/fixtures/make-fixtures.ps1` sem admin e apagada no `finally`. Todas as asserções comparam com `du.exe -c` (Sysinternals, opcional) e com `fsutil file layout` quando disponível.

| ID | Fixture | Como criar (sem admin) | Asserção |
|---|---|---|---|
| T-E1 | 10k arquivos pequenos e 1 de 1 GiB | `FileStream.SetLength` + escrita | Total lógico exato; alocado ≥ lógico e múltiplo do cluster (`GetDiskFreeSpaceW`) |
| T-E2 | Arquivo esparso de 1 GiB com 4 KiB de dados | `fsutil sparse setflag` + `setrange` [PENDENTE: exige admin?]; alternativa `FSCTL_SET_SPARSE` via DeviceIoControl | Alocado ≈ 64 KiB; lógico = 1 GiB; igual a `GetCompressedFileSizeW` |
| T-E3 | Arquivo comprimido NTFS | `compact /c arquivo` | Alocado < lógico; atributo 0x800 |
| T-E4 | 3 hard links do mesmo arquivo | `mklink /H` ou `File.CreateHardLink` (.NET?) [PENDENTE] | Tamanho contado 1×; `NumberOfLinks=3`; mesmo FileId |
| T-E5 | Junction apontando para pasta grande fora da raiz | `mklink /J` | Não entra; nó "link" com tamanho 0 e alvo via `LinkTarget` |
| T-E6 | Symlink de diretório | `Directory.CreateSymbolicLink` (exige Modo Desenvolvedor) | Mesmo que T-E5; pular se não houver privilégio |
| T-E7 | Ciclo: junction para o próprio ancestral | `mklink /J a\loop a` | A varredura termina |
| T-E8 | Caminho > 260 e nome com vírgula/espaço | `\\?\` | Enumerado, exibido, selecionado no Explorador |
| T-E9 | Pasta sem permissão | `icacls dir /deny %USERNAME%:(RX)` | Contada como "inacessível", sem exceção |
| T-E10 | Arquivo com ADS de 10 MiB | `Set-Content -Stream` | Registrar se `AllocationSize` inclui o ADS [PENDENTE] |
| T-C1 | Placeholder OneDrive "somente online" | Manual (conta de teste) | Atributos `0x400000`/`0x40000` detectados; **nenhuma** hidratação após varredura e revalidação (atributos e espaço livre iguais) |
| T-R1 | Arquivo local → Lixeira | IFileOperation | `psiNewlyCreated != null`; item em `shell:RecycleBinFolder` |
| T-R2 | Arquivo maior que a cota da Lixeira (cota de 1 MB num VHD de teste, configurada manualmente) | Manual | O Shell avisa (nuke warning) **ou** a guarda em `PreDeleteItem` bloqueia; nunca uma exclusão silenciosa |
| T-R3 | Igual a T-R2 com e sem `FOF_NOERRORUI` | — | Decide a máscara final de flags |
| T-R4 | Registrar `dwFlags` em `PreDeleteItem` com Lixeira desativada no volume ("Não mover arquivos para a Lixeira") | Manual | O bit 0x80 diferencia? Valida a guarda |
| T-R5 | Pen drive FAT32/exFAT e unidade SMB | Manual | Botão Lixeira desabilitado; `SHQueryRecycleBinW` documentado |
| T-R6 | Arquivo em uso (`FileShare.None`) | Processo auxiliar | `hrDelete` ≠ S_OK; outros itens seguem/param conforme `EARLYFAILURE` |
| T-R7 | Chamada fora de STA | Thread MTA | Erro tratado (não crash) |
| T-R8 | Item alterado entre prévia e ação | Reescrever após a prévia | Revalidação cancela |
| T-P1…P6 | Permanente: somente-leitura, em uso, exe rodando, diretório não vazio, junction (alvo intacto), `DeletePending` (handle com `FILE_FLAG_DELETE_ON_CLOSE` aberto) | — | Exceções mapeadas; alvo da junction intacto |
| T-V1 | Volumes: C:, Dev Drive ReFS, pen drive, rede, leitor vazio | — | `IsReady`, tipo, FS, `AvailableFreeSpace ≤ TotalFreeSpace` |
| T-X1 | Abrir no Explorador | — | Item selecionado em caminho com vírgula e > 260 |
| T-B1 | Benchmark C:\ como usuário comum | — | Tempo × WinDirStat/WizTree não-admin; memória do HashSet de FileId |

---

## 6. Riscos

1. **Exclusão permanente silenciosa ao reciclar** (arquivo grande, volume sem Lixeira, FS virtual) [RELATO DOpus, SO]. Mitigação: elegibilidade do volume, sem `FOF_NOCONFIRMATION`, guarda em `PreDeleteItem`, auditoria em `PostDeleteItem` e testes T-R2…T-R5.
2. **TOCTOU / troca por junction** entre a revalidação e o `PerformOperations`. O IFileOperation resolve o caminho de novo. Mitigação: revalidar a cadeia de ancestrais, intervalo curto e conta comum (o dano fica limitado ao que o usuário já pode apagar). Contexto: blog MSRC de junho/2025 sobre RedirectionGuard.
3. **Hidratação acidental de placeholder** por nossa abertura ou por antivírus no `CreateFile` [RELATO Cygwin 2024, cfapi Q&A]. Mitigação: enumerar só pelo handle do diretório, `OPEN_NO_RECALL` e teste T-C1.
4. **Contagem errada:** hard links (só com FileId), ADS, metadados NTFS fora de arquivos (a FAQ do WizTree nota que índices e segurança ocupam espaço) [DOC]. A UI deve mostrar "Não contabilizado = usado no volume − soma da varredura".
5. **Memória** do HashSet de FileId em volumes com milhões de arquivos (~16 B por chave mais overhead). Medir em T-B1. Alternativa: deduplicar só quando `NumberOfLinks > 1`, consultado sob demanda.
6. **Inconsistências da documentação:** a struct `FILE_ID_EXTD_DIR_INFO` diz "client: None supported" e a página da enum diz Win8+. O IID de IFileOperation vem de fonte secundária. Validar no SDK e em Win11 real.
7. **STA/COM em WPF:** a operação bloqueia a thread STA dedicada. Os diálogos do Shell precisam de owner HWND para não ficarem atrás da janela.
8. **Licenças:** WinDirStat é GPL — não copiar código. WizTree é proprietário — não embarcar. DU segue os termos Sysinternals — usar só como oráculo local de testes.

---

## 7. Fontes (acesso em 26/11/2026)

- Sysinternals DU v1.63 (publicada em 05/11/2026): https://learn.microsoft.com/en-us/sysinternals/downloads/du
- WinDirStat releases (2.8.0, 02/08/2026): https://github.com/windirstat/windirstat/releases · CHANGELOG v2.8.0: https://github.com/windirstat/windirstat/blob/release/v2.8.0/CHANGELOG.md
- WizTree FAQ: https://diskanalyzer.com/faq · Download/changelog (4.33, 16/09/2026): https://diskanalyzer.com/download · [RELATO] https://www.wilderssecurity.com/threads/wiztree-finds-the-files-and-folders-using-the-most-space-on-your-hard-drive.396428 · [RELATO] https://www.neowin.net/software/wiztree-428/ · https://alternativeto.net/software/wiztree/about
- FileAttributes (.NET 10): https://learn.microsoft.com/en-us/dotnet/api/system.io.fileattributes?view=net-10.0
- File Attribute Constants: https://learn.microsoft.com/en-us/windows/win32/fileio/file-attribute-constants
- EnumerationOptions (.NET 10): https://learn.microsoft.com/en-us/dotnet/api/system.io.enumerationoptions?view=net-10.0 · [RELATO] https://github.com/dotnet/runtime/issues/52666
- FileSystemInfo.LinkTarget: https://learn.microsoft.com/en-us/dotnet/api/system.io.filesysteminfo.linktarget?view=net-10.0
- CreateFileW: https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilew
- GetCompressedFileSizeW: https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getcompressedfilesizew
- Obtaining the Size of a Sparse File: https://learn.microsoft.com/en-us/windows/win32/fileio/obtaining-the-size-of-a-sparse-file (via busca; trecho: GetCompressedFileSize = alocado, GetFileSize = total)
- FILE_STANDARD_INFO: https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_standard_info
- FILE_ID_INFO: https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_id_info
- FILE_ID_EXTD_DIR_INFO: https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_id_extd_dir_info
- FILE_INFO_BY_HANDLE_CLASS: https://learn.microsoft.com/en-us/windows/win32/api/minwinbase/ne-minwinbase-file_info_by_handle_class
- GetVolumeInformationW: https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getvolumeinformationw
- DriveInfo.AvailableFreeSpace: https://learn.microsoft.com/en-us/dotnet/api/system.io.driveinfo.availablefreespace?view=net-10.0
- IFileOperation: https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-ifileoperation
- IFileOperation::SetOperationFlags: https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-setoperationflags
- IFileOperationProgressSink::PostDeleteItem: https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperationprogresssink-postdeleteitem
- TRANSFER_SOURCE_FLAGS: https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/ne-shobjidl_core-_transfer_source_flags
- IFileOperationProgressSink (vtable/IID, CsWin32): https://source.dot.net/System.Windows.Forms.Primitives/_generated/134/Windows.Win32.IFileOperationProgressSink.g.cs.html
- IShellItem IID: https://source.dot.net/System.Windows.Forms.Primitives/Windows.Win32.IShellItem.g.cs.html · https://referencesource.microsoft.com/GuidAssembly/R/43826d1e-e718-42ee-bc55-a1e261c37bfe.html
- IFileOperation IID e CLSID (secundária, Wine): https://list.winehq.org/pipermail/wine-devel/2020-March/163295.html
- SHFileOperationW: https://learn.microsoft.com/windows/win32/api/shellapi/nf-shellapi-shfileoperationw
- VB NativeMethods (usa SHFileOperation): https://source.dot.net/Microsoft.VisualBasic.Core/Microsoft/VisualBasic/Helpers/NativeMethods.vb.html
- [RELATO] Arquivo grande excluído permanentemente: https://kiwix.lema.org/stackoverflow.com_en_all_2023-11/questions/21406508/send-file-to-recylebin-big-file-get-permanent-delete
- [RELATO] FOF_WANTNUKEWARNING ignorado (Directory Opus, abr/2022): https://resource.dopus.com/t/deleting-files-on-a-drive-without-recycle-bin/41027
- File.Delete: https://learn.microsoft.com/en-us/dotnet/api/system.io.file.delete?view=net-10.0 · Directory.Delete: https://learn.microsoft.com/en-us/dotnet/api/system.io.directory.delete?view=net-10.0
- SHOpenFolderAndSelectItems: https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shopenfolderandselectitems
- [RELATO] explorer /select com vírgula (MS Q&A, 15/01/2026): https://learn.microsoft.com/ja-jp/answers/questions/5709692/explorer-select · https://wonkodv.github.io/open-files-on-windows-from-wsl · https://geoffchappell.com/studies/windows/shell/explorer/cmdline.htm
- Launch Settings URIs (atualizada em 02/11/2026): https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-settings-app
- Free up drive space: https://support.microsoft.com/en-us/windows/experience/storage-filemanagement/free-up-drive-space-in-windows · Storage Sense: https://support.microsoft.com/en-us/windows/experience/storage-filemanagement/manage-drive-space-with-storage-sense · Windows.old: https://support.microsoft.com/en-us/windows/deployment/install-upgrade/delete-your-previous-version-of-windows
- Placeholders (minifilter guidance): https://learn.microsoft.com/en-us/windows-hardware/drivers/ifs/placeholders_guidance · Cloud sync engine: https://learn.microsoft.com/windows/win32/cfapi/build-a-cloud-file-sync-engine · [RELATO] https://sourceware.org/pipermail/cygwin/2024-March/255623.html · [RELATO] https://learn.microsoft.com/en-nz/answers/questions/527853/
- Unity — Default project directories (6000.0): https://docs.unity3d.com/6000.0/Documentation/Manual/default-directories.html · Importing assets (2022.3): https://docs.unity3d.com/2022.3/Documentation//Manual/ImportingAssets.html
- MSRC RedirectionGuard (jun/2025): https://www.microsoft.com/en-us/msrc/blog/2025/06/redirectionguard-mitigating-unsafe-junction-traversal-in-windows
