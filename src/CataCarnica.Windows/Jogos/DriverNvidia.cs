using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CataCarnica.Core.Otimizacao;

namespace CataCarnica.Windows.Jogos;

/// <summary>
/// Configurações 3D do driver NVIDIA no perfil do jogo (como "Configurações de programa" no Painel de Controle NVIDIA) pelo nvapi64.dll que vem com o driver (DRS, documentado em docs.nvidia.com/nvapi).
/// As funções saem de nvapi_QueryInterface pelos IDs públicos; a versão da estrutura é conferida pelo próprio driver,
/// então um tamanho errado vira erro (NVAPI_INCOMPATIBLE_STRUCT_VERSION), nunca escrita torta.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe partial class DriverNvidiaWindows : IDriverNvidia
{
    private const int Ok = 0;
    private const int ConfiguracaoNaoEncontrada = -160;
    private const int SemPrivilegio = -137;
    private const int PerfilNaoEncontrado = -163;
    private const int ExecutavelNaoEncontrado = -166;
    private const uint TipoDword = 0;

    // IDs de nvapi_QueryInterface.
    private const uint IdInitialize = 0x0150E828;
    private const uint IdCreateSession = 0x0694D52E;
    private const uint IdDestroySession = 0xDAD9CFF8;
    private const uint IdLoadSettings = 0x375DBD6B;
    private const uint IdSaveSettings = 0xFCBC7E14;
    private const uint IdGetCurrentGlobalProfile = 0x617BFF9F;
    private const uint IdGetSetting = 0x73BF8338;
    private const uint IdSetSetting = 0x577DD202;
    private const uint IdFindApplicationByName = 0xEEE566B2;
    private const uint IdFindProfileByName = 0x7E4A9A0B;
    private const uint IdCreateProfile = 0xCC176068;
    private const uint IdCreateApplication = 0x4347A9DE;
    private const string PrefixoPerfil = "CataCarniça · ";

    /// <summary>NVDRS_SETTING_V1: 12320 bytes (0x3020).</summary>
    [StructLayout(LayoutKind.Sequential, Size = 0x3020)]
    private struct Configuracao
    {
        public uint Versao;
        public fixed char Nome[2048];
        public uint Id;
        public uint Tipo;
        public uint Local;
        public uint AtualEhPredefinido;
        public uint PredefinidoValido;
        public uint ValorPredefinido;
        public fixed byte RestoPredefinido[4096];
        public uint ValorAtual;
    }

    /// <summary>NVDRS_APPLICATION_V2: 16392 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Aplicativo
    {
        public uint Versao;
        public uint Predefinido;
        public fixed char Nome[2048];
        public fixed char NomeAmigavel[2048];
        public fixed char Lancador[2048];
        public fixed char ArquivoNaPasta[2048];
    }

    /// <summary>NVDRS_PROFILE_V1: 4116 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Perfil
    {
        public uint Versao;
        public fixed char Nome[2048];
        public uint Gpus;
        public uint Predefinido;
        public uint NumAplicativos;
        public uint NumConfiguracoes;
    }

    private static readonly uint VersaoConfiguracao = (uint)sizeof(Configuracao) | (1u << 16);
    private static readonly uint VersaoAplicativo = (uint)sizeof(Aplicativo) | (2u << 16);
    private static readonly uint VersaoPerfil = (uint)sizeof(Perfil) | (1u << 16);


    private static void Copiar(char* destino, string texto)
    {
        var n = Math.Min(texto.Length, 2047);
        for (var i = 0; i < n; i++)
        {
            destino[i] = texto[i];
        }

        destino[n] = '\0';
    }

    [LibraryImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface")]
    private static partial nint QueryInterface(uint id);

    private readonly Lazy<bool> _iniciado = new(Iniciar);

    public bool Disponivel => _iniciado.Value;

    private static bool Iniciar()
    {
        try
        {
            var f = QueryInterface(IdInitialize);
            return f != 0 && ((delegate* unmanaged[Cdecl]<int>)f)() == Ok;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    private static nint Funcao(uint id) =>
        QueryInterface(id) is var f && f != 0 ? f : throw new InvalidOperationException($"Função 0x{id:X8} ausente no driver NVIDIA.");

    private static void Conferir(int status, string onde)
    {
        if (status == SemPrivilegio)
        {
            throw new UnauthorizedAccessException("O driver NVIDIA pediu administrador (" + onde + ").");
        }

        if (status != Ok)
        {
            throw new InvalidOperationException($"NVAPI {onde}: {status}.");
        }
    }

    /// <summary>Abre sessão, carrega o banco de perfis e roda a ação.</summary>
    private static T ComSessao<T>(Func<nint, T> acao)
    {
        nint sessao = 0;
        var criar = (delegate* unmanaged[Cdecl]<nint*, int>)Funcao(IdCreateSession);
        Conferir(criar(&sessao), "CreateSession");
        try
        {
            Conferir(((delegate* unmanaged[Cdecl]<nint, int>)Funcao(IdLoadSettings))(sessao), "LoadSettings");
            return acao(sessao);
        }
        finally
        {
            _ = ((delegate* unmanaged[Cdecl]<nint, int>)Funcao(IdDestroySession))(sessao);
        }
    }

    private static nint PerfilGlobal(nint sessao)
    {
        nint perfil = 0;
        Conferir(((delegate* unmanaged[Cdecl]<nint, nint*, int>)Funcao(IdGetCurrentGlobalProfile))(sessao, &perfil), "GetCurrentGlobalProfile");
        return perfil;
    }

    /// <summary>Perfil que já contém o executável do jogo (o da NVIDIA ou o nosso); 0 se nenhum.</summary>
    private static nint PerfilDoJogo(nint sessao, string exe)
    {
        var nome = stackalloc char[2048];
        Copiar(nome, exe);
        var app = new Aplicativo { Versao = VersaoAplicativo };
        nint perfil = 0;
        var st = ((delegate* unmanaged[Cdecl]<nint, char*, nint*, Aplicativo*, int>)Funcao(IdFindApplicationByName))(sessao, nome, &perfil, &app);
        if (st == ExecutavelNaoEncontrado)
        {
            return 0;
        }

        Conferir(st, "FindApplicationByName");
        return perfil;
    }

    /// <summary>Cria (ou reaproveita) o perfil "CataCarniça · &lt;exe&gt;" com o executável do jogo.</summary>
    private static nint CriarPerfilDoJogo(nint sessao, string exe)
    {
        var nomePerfil = PrefixoPerfil + Path.GetFileNameWithoutExtension(exe);
        var nome = stackalloc char[2048];
        Copiar(nome, nomePerfil);
        nint perfil = 0;
        var st = ((delegate* unmanaged[Cdecl]<nint, char*, nint*, int>)Funcao(IdFindProfileByName))(sessao, nome, &perfil);
        if (st == PerfilNaoEncontrado)
        {
            var p = new Perfil { Versao = VersaoPerfil, Gpus = 1 };
            Copiar(p.Nome, nomePerfil);
            Conferir(((delegate* unmanaged[Cdecl]<nint, Perfil*, nint*, int>)Funcao(IdCreateProfile))(sessao, &p, &perfil), "CreateProfile");
        }
        else
        {
            Conferir(st, "FindProfileByName");
        }

        var app = new Aplicativo { Versao = VersaoAplicativo };
        Copiar(app.Nome, exe);
        Copiar(app.NomeAmigavel, Path.GetFileNameWithoutExtension(exe));
        Conferir(((delegate* unmanaged[Cdecl]<nint, nint, Aplicativo*, int>)Funcao(IdCreateApplication))(sessao, perfil, &app), "CreateApplication");
        return perfil;
    }

    private static uint? LerDe(nint sessao, nint perfil, uint id)
    {
        var c = new Configuracao { Versao = VersaoConfiguracao };
        var st = ((delegate* unmanaged[Cdecl]<nint, nint, uint, Configuracao*, int>)Funcao(IdGetSetting))(sessao, perfil, id, &c);
        if (st == ConfiguracaoNaoEncontrada)
        {
            return null;
        }

        Conferir(st, "GetSetting");
        return c.Tipo == TipoDword ? c.ValorAtual : null;
    }

    private void Exigir()
    {
        if (!Disponivel)
        {
            throw new InvalidOperationException("Driver NVIDIA indisponível.");
        }
    }

    public uint? Ler(string exe, uint id)
    {
        Exigir();
        return ComSessao(sessao => PerfilDoJogo(sessao, exe) is var p && p != 0 ? LerDe(sessao, p, id) : null);
    }

    public uint? LerGlobal(uint id)
    {
        Exigir();
        return ComSessao(sessao => LerDe(sessao, PerfilGlobal(sessao), id));
    }

    public void Gravar(string exe, uint id, uint valor)
    {
        Exigir();
        ComSessao(sessao =>
        {
            var perfil = PerfilDoJogo(sessao, exe);
            if (perfil == 0)
            {
                perfil = CriarPerfilDoJogo(sessao, exe);
            }

            var c = new Configuracao { Versao = VersaoConfiguracao, Id = id, Tipo = TipoDword, ValorAtual = valor };
            Conferir(((delegate* unmanaged[Cdecl]<nint, nint, Configuracao*, int>)Funcao(IdSetSetting))(sessao, perfil, &c), "SetSetting");
            Conferir(((delegate* unmanaged[Cdecl]<nint, int>)Funcao(IdSaveSettings))(sessao), "SaveSettings");
            return true;
        });
    }
}
