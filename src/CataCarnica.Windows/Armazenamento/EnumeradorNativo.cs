using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CataCarnica.Core.Storage;
using CataCarnica.Windows.Interop;
using Microsoft.Win32.SafeHandles;

namespace CataCarnica.Windows.Armazenamento;

/// <summary>
/// Enumeração por handle de diretório com GetFileInformationByHandleEx(FileIdExtdDirectoryInfo): tamanho lógico,
/// alocado, atributos, tag de reparse e FileId de 128 bits sem abrir cada arquivo (docs/research/E §1.2).
/// Volumes que não suportam a classe (FAT/exFAT/rede) caem para a enumeração gerenciada.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class EnumeradorNativo : IEnumeradorDisco
{
    private const int TamanhoBuffer = 64 * 1024;
    private readonly EnumeradorGerenciado _reserva = new();

    public bool ForneceAlocadoEIdentidade => true;

    public IEnumerable<EntradaDisco> ListarFilhos(string pasta)
    {
        using var h = Nativo.CreateFile(Nativo.Longo(pasta), Nativo.FileListDirectory, Nativo.FileShareAll, 0, Nativo.OpenExisting,
            Nativo.FlagBackupSemantics | Nativo.FlagOpenReparsePoint, 0);
        if (h.IsInvalid)
        {
            throw Nativo.ErroWin32(Marshal.GetLastPInvokeError(), pasta);
        }

        var serial = LerIdInfo(h)?.Serial;
        var lista = new List<EntradaDisco>();
        var buffer = new byte[TamanhoBuffer];
        var classe = Nativo.FileIdExtdDirectoryRestartInfo;
        while (true)
        {
            bool ok;
            unsafe
            {
                fixed (byte* p = buffer)
                {
                    ok = Nativo.GetFileInformationByHandleEx(h, classe, p, TamanhoBuffer);
                }
            }

            if (!ok)
            {
                var erro = Marshal.GetLastPInvokeError();
                if (erro == Nativo.ErrorNoMoreFiles)
                {
                    break;
                }

                if ((erro is Nativo.ErrorInvalidParameter or Nativo.ErrorNotSupported or Nativo.ErrorInvalidFunction) && lista.Count == 0)
                {
                    return _reserva.ListarFilhos(pasta).ToList();
                }

                throw Nativo.ErroWin32(erro, pasta);
            }

            classe = Nativo.FileIdExtdDirectoryInfo;
            var deslocamento = 0;
            while (true)
            {
                var span = buffer.AsSpan(deslocamento);
                var proxima = BinaryPrimitives.ReadUInt32LittleEndian(span);
                var escrita = BinaryPrimitives.ReadInt64LittleEndian(span[24..]);
                var fim = BinaryPrimitives.ReadInt64LittleEndian(span[40..]);
                var alocado = BinaryPrimitives.ReadInt64LittleEndian(span[48..]);
                var atributos = BinaryPrimitives.ReadUInt32LittleEndian(span[56..]);
                var tamNome = (int)BinaryPrimitives.ReadUInt32LittleEndian(span[60..]);
                var tag = BinaryPrimitives.ReadUInt32LittleEndian(span[68..]);
                var id = Convert.ToHexString(span.Slice(72, 16));
                var nome = MemoryMarshal.Cast<byte, char>(span.Slice(88, tamNome)).ToString();
                if (nome is not ("." or ".."))
                {
                    var ehPasta = (atributos & AtributosArquivo.Directory) != 0;
                    lista.Add(new EntradaDisco(
                        Path.Combine(pasta, nome),
                        ehPasta,
                        ehPasta ? 0 : fim,
                        ehPasta ? 0 : alocado,
                        atributos,
                        (atributos & AtributosArquivo.ReparsePoint) != 0 ? tag : 0,
                        escrita > 0 ? DateTime.FromFileTimeUtc(escrita) : DateTime.MinValue,
                        serial,
                        id));
                }

                if (proxima == 0)
                {
                    break;
                }

                deslocamento += (int)proxima;
            }
        }

        return lista;
    }

    public IdentidadeArquivo? LerIdentidade(string caminho)
    {
        using var h = Nativo.CreateFile(Nativo.Longo(caminho), 0, Nativo.FileShareAll, 0, Nativo.OpenExisting,
            Nativo.FlagBackupSemantics | Nativo.FlagOpenReparsePoint | Nativo.FlagOpenNoRecall, 0);
        if (h.IsInvalid)
        {
            return null;
        }

        var id = LerIdInfo(h);
        Span<byte> basico = stackalloc byte[40];
        Span<byte> padrao = stackalloc byte[24];
        bool okB, okS;
        unsafe
        {
            fixed (byte* pb = basico)
            fixed (byte* ps = padrao)
            {
                okB = Nativo.GetFileInformationByHandleEx(h, Nativo.FileBasicInfo, pb, 40);
                okS = Nativo.GetFileInformationByHandleEx(h, Nativo.FileStandardInfo, ps, 24);
            }
        }

        if (!okB)
        {
            return null;
        }

        var escrita = BinaryPrimitives.ReadInt64LittleEndian(basico[16..]);
        var atributos = BinaryPrimitives.ReadUInt32LittleEndian(basico[32..]);
        var ehPasta = (atributos & AtributosArquivo.Directory) != 0;
        var tamanho = okS && !ehPasta ? BinaryPrimitives.ReadInt64LittleEndian(padrao[8..]) : 0;
        return new IdentidadeArquivo(id?.Serial, id?.Id, tamanho, escrita > 0 ? DateTime.FromFileTimeUtc(escrita) : DateTime.MinValue, atributos);
    }

    private static (ulong Serial, string Id)? LerIdInfo(SafeFileHandle h)
    {
        Span<byte> info = stackalloc byte[24];
        bool ok;
        unsafe
        {
            fixed (byte* p = info)
            {
                ok = Nativo.GetFileInformationByHandleEx(h, Nativo.FileIdInfo, p, 24);
            }
        }

        return ok ? (BinaryPrimitives.ReadUInt64LittleEndian(info), Convert.ToHexString(info.Slice(8, 16))) : null;
    }
}
