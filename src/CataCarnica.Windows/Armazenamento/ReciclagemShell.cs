using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CataCarnica.Core.Storage;
using CataCarnica.Windows.Interop;

namespace CataCarnica.Windows.Armazenamento;

/// <summary>
/// Envio à Lixeira por IFileOperation em thread STA dedicada, com auditoria por item em PostDeleteItem:
/// psiNewlyCreated != null indica que foi para a Lixeira; null indica exclusão definitiva (registrada como inesperada).
/// Guarda em PreDeleteItem cancela o item quando o Shell não sinaliza reciclagem possível (teste T-R4 pendente).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ReciclagemShell : IReciclagem
{
    private readonly Func<nint> _janelaDona;

    public ReciclagemShell(Func<nint>? janelaDona = null)
    {
        _janelaDona = janelaDona ?? (() => 0);
    }

    public (bool Elegivel, string Motivo) VolumeElegivel(string raizVolume)
    {
        try
        {
            var d = new DriveInfo(raizVolume);
            if (d.DriveType != DriveType.Fixed)
            {
                return (false, $"unidade do tipo {d.DriveType}; a Lixeira do Windows pode não existir nela");
            }

            if (!d.IsReady)
            {
                return (false, "unidade não está pronta");
            }

            if (d.DriveFormat is not ("NTFS" or "ReFS"))
            {
                return (false, $"sistema de arquivos {d.DriveFormat} não validado para a Lixeira");
            }

            var info = new Nativo.ShQueryRbInfo { CbSize = Marshal.SizeOf<Nativo.ShQueryRbInfo>() };
            var hr = Nativo.SHQueryRecycleBin(d.RootDirectory.FullName, ref info);
            return hr == 0 ? (true, "Lixeira disponível") : (false, $"consulta à Lixeira falhou (0x{hr:X8})");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (false, ex.Message);
        }
    }

    public Task<IReadOnlyList<RegistroExclusao>> EnviarAsync(IReadOnlyList<AlvoExclusao> alvos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(alvos);
        var tcs = new TaskCompletionSource<IReadOnlyList<RegistroExclusao>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dona = _janelaDona();
        var thread = new Thread(() =>
        {
            try
            {
                tcs.SetResult(Executar(alvos, dona, ct));
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException or UnauthorizedAccessException)
            {
                tcs.SetResult(alvos.Select(a => new RegistroExclusao(a.Caminho, ResultadoExclusaoItem.Falha, 0, "Falha do Shell: " + ex.Message)).ToList());
            }
        })
        {
            IsBackground = true,
            Name = "CataCarnica.Lixeira",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private static List<RegistroExclusao> Executar(IReadOnlyList<AlvoExclusao> alvos, nint dona, CancellationToken ct)
    {
        var tipo = Type.GetTypeFromCLSID(ShellConst.ClsidFileOperation, throwOnError: true)!;
        var op = (IFileOperation)Activator.CreateInstance(tipo)!;
        var sink = new Auditor(ct);
        var registros = new List<RegistroExclusao>();
        uint cookie = 0;
        try
        {
            if (dona != 0)
            {
                op.SetOwnerWindow(dona);
            }

            op.SetOperationFlags(ShellConst.FlagsLixeira);
            cookie = op.Advise(sink);
            var enfileirados = new Dictionary<string, AlvoExclusao>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in alvos)
            {
                var iid = ShellConst.IidShellItem;
                var hr = Nativo.SHCreateItemFromParsingName(a.Caminho, 0, ref iid, out var item);
                if (hr != 0 || item is null)
                {
                    registros.Add(new(a.Caminho, ResultadoExclusaoItem.Falha, 0, $"Item não encontrado pelo Shell (0x{hr:X8})."));
                    continue;
                }

                op.DeleteItem(item, null);
                enfileirados[a.Caminho.TrimEnd('\\')] = a;
                Marshal.ReleaseComObject(item);
            }

            if (enfileirados.Count > 0 && !ct.IsCancellationRequested)
            {
                try
                {
                    op.PerformOperations();
                }
                catch (COMException ex) when (ex.HResult == ShellConst.HrCancelado || ex.HResult == unchecked((int)0x80270000))
                {
                    // Usuário recusou o aviso nativo ou operação interrompida: os itens não processados ficam preservados.
                }
            }

            foreach (var (caminho, alvo) in enfileirados)
            {
                if (sink.Resultados.TryGetValue(caminho, out var r))
                {
                    var bytes = r.Resultado is ResultadoExclusaoItem.EnviadoParaLixeira or ResultadoExclusaoItem.ExcluidoPermanentementeInesperado ? alvo.TamanhoEstimado : 0;
                    registros.Add(new(alvo.Caminho, r.Resultado, bytes, r.Detalhe));
                }
                else
                {
                    var existe = File.Exists(alvo.Caminho) || Directory.Exists(alvo.Caminho);
                    registros.Add(existe
                        ? new(alvo.Caminho, ct.IsCancellationRequested ? ResultadoExclusaoItem.Cancelado : ResultadoExclusaoItem.Ignorado, 0,
                            "Não processado (cancelado, recusado no aviso do Windows ou interrompido); o item foi preservado.")
                        : new(alvo.Caminho, ResultadoExclusaoItem.Falha, 0, "O item sumiu sem confirmação do Shell; verifique a Lixeira."));
                }
            }
        }
        finally
        {
            if (cookie != 0)
            {
                op.Unadvise(cookie);
            }

            Marshal.ReleaseComObject(op);
        }

        return registros;
    }

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class Auditor(CancellationToken ct) : IFileOperationProgressSink
    {
        public Dictionary<string, (ResultadoExclusaoItem Resultado, string? Detalhe)> Resultados { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int PreDeleteItem(uint dwFlags, IShellItem psiItem)
        {
            if (ct.IsCancellationRequested)
            {
                return ShellConst.HrCancelado;
            }

            if ((dwFlags & ShellConst.TsfDeleteRecycleIfPossible) == 0)
            {
                // Proteção: sem o sinal de reciclagem, o item poderia ser excluído definitivamente.
                if (Caminho(psiItem) is { } c)
                {
                    Resultados[c] = (ResultadoExclusaoItem.Ignorado, "Preservado: o Windows não indicou que o item pode ir para a Lixeira.");
                }

                return ShellConst.HrCancelado;
            }

            return 0;
        }

        public int PostDeleteItem(uint dwFlags, IShellItem psiItem, int hrDelete, IShellItem? psiNewlyCreated)
        {
            if (Caminho(psiItem) is not { } c)
            {
                return 0;
            }

            Resultados[c] = hrDelete != 0
                ? (ResultadoExclusaoItem.Falha, $"O Windows não excluiu o item (0x{hrDelete:X8}).")
                : psiNewlyCreated is not null
                    ? (ResultadoExclusaoItem.EnviadoParaLixeira, "Restaure pela Lixeira se precisar.")
                    : (ResultadoExclusaoItem.ExcluidoPermanentementeInesperado, "ATENÇÃO: o Windows excluiu sem passar pela Lixeira.");
            return 0;
        }

        private static string? Caminho(IShellItem item)
        {
            if (item.GetDisplayName(ShellConst.SigdnFileSysPath, out var p) != 0 || p == 0)
            {
                return null;
            }

            try
            {
                return Marshal.PtrToStringUni(p)?.TrimEnd('\\');
            }
            finally
            {
                Nativo.CoTaskMemFree(p);
            }
        }

        public int StartOperations() => 0;
        public int FinishOperations(int hrResult) => 0;
        public int PreRenameItem(uint dwFlags, IShellItem psiItem, string? pszNewName) => 0;
        public int PostRenameItem(uint dwFlags, IShellItem psiItem, string? pszNewName, int hrRename, IShellItem? psiNewlyCreated) => 0;
        public int PreMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string? pszNewName) => 0;
        public int PostMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string? pszNewName, int hrMove, IShellItem? psiNewlyCreated) => 0;
        public int PreCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string? pszNewName) => 0;
        public int PostCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string? pszNewName, int hrCopy, IShellItem? psiNewlyCreated) => 0;
        public int PreNewItem(uint dwFlags, IShellItem psiDestinationFolder, string? pszNewName) => 0;
        public int PostNewItem(uint dwFlags, IShellItem psiDestinationFolder, string? pszNewName, string? pszTemplateName, uint dwFileAttributes, int hrNew, IShellItem? psiNewItem) => 0;
        public int UpdateProgress(uint iWorkTotal, uint iWorkSoFar) => ct.IsCancellationRequested ? ShellConst.HrCancelado : 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }
}
