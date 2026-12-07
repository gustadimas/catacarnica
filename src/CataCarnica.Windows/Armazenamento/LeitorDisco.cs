using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using CataCarnica.Core.Storage;
using Microsoft.Win32.SafeHandles;

namespace CataCarnica.Windows.Armazenamento;

/// <summary>
/// Liga os privilégios de backup e restauração do Windows (o app roda como administrador): ler e apagar em pastas
/// protegidas sem mudar a permissão de nada (pedido do Dev, 07/12: "todo o acesso", sem mensagem de permissão).
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class Privilegios
{
    private const uint TokenAdjust = 0x20;
    private const uint TokenQuery = 0x8;

    [StructLayout(LayoutKind.Sequential)]
    private struct UmPrivilegio
    {
        public uint Quantos;
        public long Luid;
        public uint Atributos;
    }

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint processo, uint acesso, out nint token);

    [LibraryImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LookupPrivilegeValue(string? sistema, string nome, out long luid);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AdjustTokenPrivileges(nint token, [MarshalAs(UnmanagedType.Bool)] bool desligarTodos, ref UmPrivilegio novo, uint tamanho, nint anterior, nint tamanhoAnterior);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint h);

    /// <summary>Liga SeBackupPrivilege e SeRestorePrivilege no próprio processo. Devolve se os dois ligaram.</summary>
    public static bool LigarBackupERestauracao() => Ligar("SeBackupPrivilege") & Ligar("SeRestorePrivilege");

    private static bool Ligar(string nome)
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjust | TokenQuery, out var token))
        {
            return false;
        }

        try
        {
            if (!LookupPrivilegeValue(null, nome, out var luid))
            {
                return false;
            }

            var p = new UmPrivilegio { Quantos = 1, Luid = luid, Atributos = 0x2 };
            return AdjustTokenPrivileges(token, false, ref p, 0, 0, 0) && Marshal.GetLastPInvokeError() == 0;
        }
        finally
        {
            CloseHandle(token);
        }
    }
}

/// <summary>
/// Lê todos os arquivos de um disco NTFS direto da tabela de arquivos (MFT), como o WizTree: segundos em vez de minutos.
/// Formato documentado do NTFS; código próprio. Só lê. Em qualquer falha, quem chama usa <see cref="LeitorPastas"/>.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class LeitorMft
{
    private const uint FsctlGetNtfsVolumeData = 0x00090064;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string nome, uint acesso, uint compartilhar, nint seguranca, uint disposicao, uint flags, nint modelo);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool DeviceIoControl(SafeFileHandle h, uint codigo, nint entrada, uint tamEntrada, byte* saida, uint tamSaida, out uint devolvidos, nint sobreposto);

    /// <summary>Todos os arquivos (não as pastas) do disco, com o espaço que cada um ocupa.</summary>
    public static unsafe IReadOnlyList<ArquivoLido> Ler(string raiz, IProgress<long>? progresso, CancellationToken ct)
    {
        var letra = raiz.TrimEnd('\\');
        using var vol = CreateFile(@"\\.\" + letra, 0x8000_0000, 0x7, 0, 3, 0x0200_0000, 0);
        if (vol.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        var dados = new byte[128];
        fixed (byte* p = dados)
        {
            if (!DeviceIoControl(vol, FsctlGetNtfsVolumeData, 0, 0, p, (uint)dados.Length, out _, 0))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }

        var bytesSetor = BinaryPrimitives.ReadUInt32LittleEndian(dados.AsSpan(40));
        var bytesCluster = BinaryPrimitives.ReadUInt32LittleEndian(dados.AsSpan(44));
        var bytesRegistro = (int)BinaryPrimitives.ReadUInt32LittleEndian(dados.AsSpan(48));
        var tamanhoMft = BinaryPrimitives.ReadInt64LittleEndian(dados.AsSpan(56));
        var inicioMft = BinaryPrimitives.ReadInt64LittleEndian(dados.AsSpan(64));

        // Registro 0 ($MFT) diz onde está o resto da MFT.
        var r0 = new byte[bytesRegistro];
        RandomAccess.Read(vol, r0, inicioMft * bytesCluster);
        if (!FormatoMft.Corrigir(r0, (int)bytesSetor))
        {
            throw new InvalidDataException("A MFT não pôde ser lida.");
        }

        var trechos = FormatoMft.TrechosDoMft(r0);
        var total = (int)(tamanhoMft / bytesRegistro);
        var registros = new RegistroMft?[total];
        var buffer = new byte[Math.Max(bytesRegistro, 4 << 20) / bytesRegistro * bytesRegistro];
        long indice = 0;
        foreach (var (lcn, clusters) in trechos)
        {
            var bytesTrecho = clusters * bytesCluster;
            for (long feito = 0; feito < bytesTrecho && indice < total; feito += buffer.Length)
            {
                ct.ThrowIfCancellationRequested();
                var ler = (int)Math.Min(buffer.Length, bytesTrecho - feito);
                var lidos = RandomAccess.Read(vol, buffer.AsSpan(0, ler), lcn * bytesCluster + feito);
                for (var o = 0; o + bytesRegistro <= lidos && indice < total; o += bytesRegistro, indice++)
                {
                    FormatoMft.Ler(buffer.AsSpan(o, bytesRegistro), (uint)indice, (int)bytesSetor, registros);
                }

                progresso?.Report(indice);
            }
        }

        return FormatoMft.Arquivos(registros, letra);
    }
}

/// <summary>Leitura pasta a pasta (disco que não é NTFS, ou se a MFT falhar). Mais lenta, mesmo resultado.</summary>
[SupportedOSPlatform("windows")]
public static class LeitorPastas
{
    public static IReadOnlyList<ArquivoLido> Ler(string raiz, IProgress<long>? progresso, CancellationToken ct)
    {
        var opcoes = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint, // não segue atalhos de pasta (contaria duas vezes)
            ReturnSpecialDirectories = false,
        };
        var e = new System.IO.Enumeration.FileSystemEnumerable<ArquivoLido>(
            raiz,
            (ref System.IO.Enumeration.FileSystemEntry f) => new ArquivoLido(
                f.Directory.ToString().TrimEnd('\\'), f.FileName.ToString(), f.Length, f.LastWriteTimeUtc.UtcDateTime, f.LastAccessTimeUtc.UtcDateTime, 0),
            opcoes)
        {
            ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry f) => !f.IsDirectory,
        };
        var saida = new List<ArquivoLido>();
        foreach (var a in e)
        {
            saida.Add(a);
            if ((saida.Count & 0x3FFF) == 0)
            {
                ct.ThrowIfCancellationRequested();
                progresso?.Report(saida.Count);
            }
        }

        progresso?.Report(saida.Count);
        return saida;
    }
}
