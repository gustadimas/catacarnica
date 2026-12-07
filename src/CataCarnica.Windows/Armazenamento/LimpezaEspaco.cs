using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CataCarnica.Core.Storage;
using CataCarnica.Windows.Interop;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace CataCarnica.Windows.Armazenamento;

/// <summary>Resultado de uma limpeza: o que saiu agora, o que sai no próximo reinício e o que foi para a Lixeira.</summary>
public sealed record ResultadoLimpezaEspaco(long Liberado, long AoReiniciar, int ArquivosAoReiniciar, long ParaLixeira, IReadOnlyList<string> EmUso);

/// <summary>
/// Limpa as sugestões marcadas com acesso total (pedido do Dev, 07/12): privilégios de backup e restauração, os
/// limpadores do próprio Windows (Limpeza de Disco), pausa do Windows Update e, para o que está em uso, apagar no
/// próximo reinício. Nunca toma posse nem muda permissões. Nunca reinicia o PC.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class LimpezaEspaco
{
    private static readonly Recomendacao RecomendacaoLixeira = new(CategoriaLimpeza.CandidatoLimpeza, "Instalador esquecido em Downloads", "Sem mudança há mais de 30 dias");

    private const string ChaveLimpadores = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches";

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string nome, uint acesso, uint compartilhar, nint seguranca, uint disposicao, uint flags, nint modelo);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileInformationByHandle(SafeFileHandle h, int classe, ref uint info, uint tamanho);

    [LibraryImport("kernel32.dll", EntryPoint = "MoveFileExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveFileEx(string origem, string? destino, uint flags);

    [LibraryImport("shell32.dll", EntryPoint = "SHEmptyRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHEmptyRecycleBin(nint janela, string? raiz, uint flags);

    /// <summary>Programas abertos que prendem o cache desta sugestão (ex.: "Chrome").</summary>
    public static IReadOnlyList<string> AbertosQuePrendem(SugestaoLimpeza s)
    {
        var abertos = new List<string>();
        foreach (var p in s.Processos)
        {
            var lista = Process.GetProcessesByName(p);
            if (lista.Length > 0)
            {
                abertos.Add(Amigavel(p));
            }

            foreach (var x in lista)
            {
                x.Dispose();
            }
        }

        return [.. abertos.Distinct(StringComparer.Ordinal)];
    }

    private static string Amigavel(string p) => p.ToLowerInvariant() switch
    {
        "chrome" => "Chrome",
        "msedge" => "Edge",
        "brave" => "Brave",
        "opera" => "Opera",
        "vivaldi" => "Vivaldi",
        "firefox" => "Firefox",
        "steam" or "steamwebhelper" => "Steam",
        "riotclientservices" => "Riot Client",
        "epicgameslauncher" => "Epic",
        "eadesktop" => "EA app",
        _ => p,
    };

    /// <summary>Quanto os limpadores do Windows liberariam (a Limpeza de Disco calcula o mesmo). Nulo = não deu para perguntar.</summary>
    /// <summary>Tamanho e itens da Lixeira de todos os discos (null se o Shell não responder).</summary>
    public static (long Bytes, long Itens)? TamanhoLixeira()
    {
        var info = new Nativo.ShQueryRbInfo { CbSize = Marshal.SizeOf<Nativo.ShQueryRbInfo>() };
        return Nativo.SHQueryRecycleBin(null, ref info) == 0 ? (info.Tamanho, info.Itens) : null;
    }

    public static long? TamanhoLimpadores(IEnumerable<string> nomes, string volume)
    {
        long total = 0;
        var algum = false;
        foreach (var n in nomes)
        {
            if (ComLimpador(n, volume, (l, cb) => l.GetSpaceUsed(out var b, cb) >= 0 ? (long)b : -1) is { } b and >= 0)
            {
                total += b;
                algum = true;
            }
        }

        return algum ? total : null;
    }

    public static async Task<ResultadoLimpezaEspaco> LimparAsync(IReadOnlyList<ContagemSugestao> marcadas, Func<string, string> expandir, IReciclagem lixeira, IProgress<int>? progresso, CancellationToken ct)
    {
        Privilegios.LigarBackupERestauracao();
        long liberado = 0, aoReiniciar = 0, paraLixeira = 0;
        var arquivosAoReiniciar = 0;
        var emUso = new List<string>();
        var feitos = 0;
        foreach (var c in marcadas)
        {
            ct.ThrowIfCancellationRequested();
            var s = c.Sugestao;
            switch (s.Destino)
            {
                case DestinoLimpeza.EsvaziarLixeira:
                    liberado += c.Bytes;
                    _ = SHEmptyRecycleBin(0, null, 0x1 | 0x2 | 0x4); // sem confirmação, sem barra, sem som (a pessoa já confirmou no app)
                    break;
                case DestinoLimpeza.Lixeira:
                {
                    var alvos = c.Caminhos.Where(File.Exists).Select(p => new AlvoExclusao(p, false, new FileInfo(p).Length, null, RecomendacaoLixeira)).ToList();
                    var r = await lixeira.EnviarAsync(alvos, ct).ConfigureAwait(false);
                    paraLixeira += r.Where(x => x.Resultado == ResultadoExclusaoItem.EnviadoParaLixeira).Sum(x => x.Bytes);
                    break;
                }

                default:
                {
                    var pausados = s.PausaWindowsUpdate ? PausarWindowsUpdate() : [];
                    try
                    {
                        if (s.Destino == DestinoLimpeza.LimpadorWindows)
                        {
                            foreach (var n in s.LimpadoresWindows)
                            {
                                ComLimpador(n, "C:\\", (l, cb) => l.Purge(ulong.MaxValue, cb));
                            }
                        }

                        var (agora, depois, nDepois) = ApagarPastas(s, expandir, emUso, ct);
                        liberado += agora;
                        aoReiniciar += depois;
                        arquivosAoReiniciar += nDepois;
                    }
                    finally
                    {
                        Religar(pausados);
                    }

                    break;
                }
            }

            progresso?.Report(++feitos);
        }

        return new ResultadoLimpezaEspaco(liberado, aoReiniciar, arquivosAoReiniciar, paraLixeira, emUso);
    }

    /// <summary>Apaga o conteúdo das pastas da sugestão (as pastas em si ficam). O que estiver em uso sai no próximo reinício.</summary>
    private static (long Agora, long Depois, int ArquivosDepois) ApagarPastas(SugestaoLimpeza s, Func<string, string> expandir, List<string> emUso, CancellationToken ct)
    {
        long agora = 0, depois = 0;
        var nDepois = 0;
        var limite = DateTime.UtcNow.AddDays(-s.IdadeMinimaDias);
        foreach (var padrao in s.Pastas.Select(expandir))
        {
            foreach (var raiz in Expandir(padrao))
            {
                IEnumerable<FileInfo> arquivos;
                if (File.Exists(raiz))
                {
                    arquivos = [new FileInfo(raiz)];
                }
                else if (Directory.Exists(raiz))
                {
                    arquivos = new DirectoryInfo(raiz).EnumerateFiles("*", new EnumerationOptions
                    {
                        RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint,
                    });
                }
                else
                {
                    continue;
                }

                foreach (var f in arquivos)
                {
                    ct.ThrowIfCancellationRequested();
                    if (s.Extensoes.Count > 0 && !s.Extensoes.Any(e => f.Name.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    if (s.IdadeMinimaDias > 0 && f.LastWriteTimeUtc > limite)
                    {
                        continue;
                    }

                    long tam;
                    try
                    {
                        tam = f.Length;
                    }
                    catch (IOException)
                    {
                        continue;
                    }

                    switch (Apagar(f.FullName))
                    {
                        case 0:
                            agora += tam;
                            break;
                        case 1:
                            depois += tam;
                            nDepois++;
                            if (emUso.Count < 50)
                            {
                                emUso.Add(f.FullName);
                            }

                            break;
                    }
                }

                if (Directory.Exists(raiz))
                {
                    ApagarPastasVazias(raiz);
                }
            }
        }

        return (agora, depois, nDepois);
    }

    /// <summary>"*" num trecho do caminho vale para qualquer pasta (perfis de navegador).</summary>
    private static IEnumerable<string> Expandir(string padrao)
    {
        var i = padrao.IndexOf("\\*\\", StringComparison.Ordinal);
        if (i < 0)
        {
            yield return padrao;
            yield break;
        }

        var antes = padrao[..i];
        var depois = padrao[(i + 3)..];
        if (!Directory.Exists(antes))
        {
            yield break;
        }

        foreach (var d in Directory.EnumerateDirectories(antes))
        {
            foreach (var x in Expandir(Path.Combine(d, depois)))
            {
                yield return x;
            }
        }
    }

    /// <summary>0 = apagado agora; 1 = marcado para o próximo reinício; 2 = sumiu antes.</summary>
    public static int Apagar(string caminho)
    {
        try
        {
            var a = File.GetAttributes(caminho);
            if ((a & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(caminho, a & ~FileAttributes.ReadOnly);
            }

            File.Delete(caminho);
            return 0;
        }
        catch (FileNotFoundException)
        {
            return 2;
        }
        catch (DirectoryNotFoundException)
        {
            return 2;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
        }

        // Com o privilégio de restauração: abre só para apagar, ignorando a permissão da pasta (sem mudar nada nela).
        using (var h = CreateFile(@"\\?\" + caminho, 0x0001_0000 /* DELETE */, 0x7, 0, 3, 0x0200_0000 | 0x0020_0000, 0))
        {
            if (!h.IsInvalid)
            {
                uint flags = 0x1 | 0x2 | 0x10; // apagar, semântica POSIX, ignorar somente leitura
                if (SetFileInformationByHandle(h, 21 /* FileDispositionInfoEx */, ref flags, 4))
                {
                    return 0;
                }
            }
        }

        // Em uso agora: o Windows apaga no próximo reinício.
        return MoveFileEx(@"\\?\" + caminho, null, 0x4 /* MOVEFILE_DELAY_UNTIL_REBOOT */) ? 1 : File.Exists(caminho) ? 1 : 2;
    }

    private static void ApagarPastasVazias(string raiz)
    {
        try
        {
            foreach (var d in Directory.EnumerateDirectories(raiz, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                         .OrderByDescending(d => d.Length))
            {
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(d).Any())
                    {
                        Directory.Delete(d);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Para o Windows Update, o BITS e a Otimização de Entrega para limpar o download deles; <see cref="Religar"/> volta como estava.</summary>
    private static List<string> PausarWindowsUpdate()
    {
        var parados = new List<string>();
        foreach (var nome in new[] { "wuauserv", "bits", "dosvc" })
        {
            if (Sc("query " + nome).Contains("RUNNING", StringComparison.Ordinal))
            {
                Sc("stop " + nome);
                for (var i = 0; i < 40 && !Sc("query " + nome).Contains("STOPPED", StringComparison.Ordinal); i++)
                {
                    Thread.Sleep(500);
                }

                parados.Add(nome);
            }
        }

        return parados;
    }

    private static void Religar(List<string> parados)
    {
        foreach (var nome in parados)
        {
            Sc("start " + nome);
        }
    }

    private static string Sc(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            });
            if (p is null)
            {
                return string.Empty;
            }

            var saida = p.StandardOutput.ReadToEnd();
            p.WaitForExit(30_000);
            return saida;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return string.Empty;
        }
    }

    // ───────── Limpadores do Windows (Limpeza de Disco, IEmptyVolumeCache) ─────────

    private static long? ComLimpador(string nome, string volume, Func<IEmptyVolumeCache, Retorno, long> acao)
    {
        long? resultado = null;
        var t = new Thread(() =>
        {
            try
            {
                using var chave = Registry.LocalMachine.OpenSubKey(ChaveLimpadores + "\\" + nome);
                if (chave?.GetValue(null) is not string clsid || !Guid.TryParse(clsid, out var g) || Type.GetTypeFromCLSID(g) is not { } tipo)
                {
                    return;
                }

                var obj = Activator.CreateInstance(tipo);
                try
                {
                    int hr;
                    if (obj is IEmptyVolumeCache2 v2)
                    {
                        hr = v2.InitializeEx(chave.Handle.DangerousGetHandle(), volume, nome, out _, out _, out _, out _);
                    }
                    else if (obj is IEmptyVolumeCache v1)
                    {
                        hr = v1.Initialize(chave.Handle.DangerousGetHandle(), volume, out _, out _, out _);
                    }
                    else
                    {
                        return;
                    }

                    if (hr == 0 && obj is IEmptyVolumeCache l)
                    {
                        resultado = acao(l, new Retorno());
                        l.Deactivate(out _);
                    }
                }
                finally
                {
                    if (obj is not null && Marshal.IsComObject(obj))
                    {
                        Marshal.ReleaseComObject(obj);
                    }
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
            {
            }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        t.Join(TimeSpan.FromMinutes(10));
        return resultado;
    }

    [ComImport]
    [Guid("8FCE5227-04DA-11d1-A004-00805F8ABE06")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEmptyVolumeCache
    {
        [PreserveSig]
        int Initialize(nint chave, [MarshalAs(UnmanagedType.LPWStr)] string volume, out nint nome, out nint descricao, out uint flags);

        [PreserveSig]
        int GetSpaceUsed(out ulong espaco, IEmptyVolumeCacheCallBack retorno);

        [PreserveSig]
        int Purge(ulong liberar, IEmptyVolumeCacheCallBack retorno);

        [PreserveSig]
        int ShowProperties(nint janela);

        [PreserveSig]
        int Deactivate(out uint flags);
    }

    [ComImport]
    [Guid("02B7E3BA-4DB3-11d2-B2D9-00C04F8EEC8C")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEmptyVolumeCache2
    {
        [PreserveSig]
        int Initialize(nint chave, [MarshalAs(UnmanagedType.LPWStr)] string volume, out nint nome, out nint descricao, out uint flags);

        [PreserveSig]
        int GetSpaceUsed(out ulong espaco, IEmptyVolumeCacheCallBack retorno);

        [PreserveSig]
        int Purge(ulong liberar, IEmptyVolumeCacheCallBack retorno);

        [PreserveSig]
        int ShowProperties(nint janela);

        [PreserveSig]
        int Deactivate(out uint flags);

        [PreserveSig]
        int InitializeEx(nint chave, [MarshalAs(UnmanagedType.LPWStr)] string volume, [MarshalAs(UnmanagedType.LPWStr)] string nomeChave,
            out nint nome, out nint descricao, out nint botao, out uint flags);
    }

    [ComImport]
    [Guid("6E793361-73C6-11D0-8469-00AA00442901")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEmptyVolumeCacheCallBack
    {
        [PreserveSig]
        int ScanProgress(ulong usado, uint flags, [MarshalAs(UnmanagedType.LPWStr)] string? status);

        [PreserveSig]
        int PurgeProgress(ulong liberado, ulong falta, uint flags, [MarshalAs(UnmanagedType.LPWStr)] string? status);
    }

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    internal sealed class Retorno : IEmptyVolumeCacheCallBack
    {
        public int ScanProgress(ulong usado, uint flags, string? status) => 0;

        public int PurgeProgress(ulong liberado, ulong falta, uint flags, string? status) => 0;
    }
}
