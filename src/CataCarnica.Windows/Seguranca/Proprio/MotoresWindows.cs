using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using CataCarnica.Core.Scanning.Proprio;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace CataCarnica.Windows.Seguranca.Proprio;

[StructLayout(LayoutKind.Sequential)]
internal struct WINTRUST_FILE_INFO
{
    public uint cbStruct;
    public IntPtr pcwszFilePath;
    public IntPtr hFile;
    public IntPtr pgKnownSubject;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WINTRUST_CATALOG_INFO
{
    public uint cbStruct;
    public uint dwCatalogVersion;
    public IntPtr pcwszCatalogFilePath;
    public IntPtr pcwszMemberTag;
    public IntPtr pcwszMemberFilePath;
    public IntPtr hMemberFile;
    public IntPtr pbCalculatedFileHash;
    public uint cbCalculatedFileHash;
    public IntPtr pcCatalogContext;
    public IntPtr hCatAdmin;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WINTRUST_DATA // 88 bytes em x64
{
    public uint cbStruct;
    public IntPtr pPolicyCallbackData;
    public IntPtr pSIPClientData;
    public uint dwUIChoice;
    public uint fdwRevocationChecks;
    public uint dwUnionChoice;
    public IntPtr pInfo;
    public uint dwStateAction;
    public IntPtr hWVTStateData;
    public IntPtr pwszURLReference;
    public uint dwProvFlags;
    public uint dwUIContext;
    public IntPtr pSignatureSettings;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct CATALOG_INFO
{
    public uint cbStruct;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
    public string wszCatalogFile;
}

internal static class WinTrust
{
    public static readonly Guid AcaoVerificar = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
    public static readonly Guid AcaoDriver = new("F750E6C3-38EE-11d1-85E5-00C04FC295EE"); // DRIVER_ACTION_VERIFY
    public const uint WTD_UI_NONE = 2;
    public const uint WTD_REVOKE_NONE = 0;
    public const uint WTD_CHOICE_FILE = 1;
    public const uint WTD_CHOICE_CATALOG = 2;
    public const uint WTD_STATEACTION_VERIFY = 1;
    public const uint WTD_STATEACTION_CLOSE = 2;
    public const uint WTD_REVOCATION_CHECK_NONE = 0x10;
    public const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x1000;

    public const int TRUST_E_NOSIGNATURE = unchecked((int)0x800B0100);
    public const int TRUST_E_SUBJECT_FORM_UNKNOWN = unchecked((int)0x800B0003);
    public const int TRUST_E_PROVIDER_UNKNOWN = unchecked((int)0x800B0001);
    public const int TRUST_E_BAD_DIGEST = unchecked((int)0x80096010);
    public const int CERT_E_UNTRUSTEDROOT = unchecked((int)0x800B0109);
    public const int CERT_E_CHAINING = unchecked((int)0x800B010A);
    public const int CERT_E_EXPIRED = unchecked((int)0x800B0101);
    public const int CERT_E_REVOKED = unchecked((int)0x800B010C);
    public const int TRUST_E_EXPLICIT_DISTRUST = unchecked((int)0x800B0111);
    public const int CRYPT_E_SECURITY_SETTINGS = unchecked((int)0x80092026);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    public static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CryptCATAdminAcquireContext2(out IntPtr phCatAdmin, ref Guid pgSubsystem, string pwszHashAlgorithm, IntPtr pStrongHashPolicy, uint dwFlags);

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern unsafe bool CryptCATAdminCalcHashFromFileHandle2(IntPtr hCatAdmin, SafeFileHandle hFile, ref uint pcbHash, byte* pbHash, uint dwFlags);

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true)]
    public static extern unsafe IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr hCatAdmin, byte* pbHash, uint cbHash, uint dwFlags, ref IntPtr phPrevCatInfo);

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CryptCATCatalogInfoFromContext(IntPtr hCatInfo, ref CATALOG_INFO psCatInfo, uint dwFlags);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CryptCATAdminReleaseCatalogContext(IntPtr hCatAdmin, IntPtr hCatInfo, uint dwFlags);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CryptCATAdminReleaseContext(IntPtr hCatAdmin, uint dwFlags);
}

/// <summary>
/// Authenticode e catálogo do Windows via WinVerifyTrust, sem consulta de revogação online
/// (nenhum tráfego de rede durante a varredura; docs/research/v2/V §5).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class VerificadorAuthenticode : IVerificadorAssinatura
{
    private static readonly string[] PastasSistema =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
    ];

    public ResultadoAssinatura Verificar(string caminho)
    {
        ArgumentNullException.ThrowIfNull(caminho);
        int hr;
        try
        {
            hr = VerificarArquivo(caminho);
        }
        catch (DllNotFoundException)
        {
            return new(EstadoAssinatura.Falha, null, "wintrust.dll indisponível.");
        }

        switch (hr)
        {
            case 0:
                var signatario = Signatario(caminho);
                return new(EstadoAssinatura.Valida, signatario, $"Assinatura válida{(signatario is null ? string.Empty : " de " + signatario)} (revogação não verificada).");
            case WinTrust.TRUST_E_NOSIGNATURE or WinTrust.TRUST_E_SUBJECT_FORM_UNKNOWN or WinTrust.TRUST_E_PROVIDER_UNKNOWN:
                if (EmPastaDoSistema(caminho) && NoCatalogo(caminho))
                {
                    return new(EstadoAssinatura.CatalogoWindows, "Microsoft Windows", "Arquivo do Windows registrado no catálogo assinado.");
                }

                return new(EstadoAssinatura.SemAssinatura, null, "Sem assinatura digital.");
            case WinTrust.TRUST_E_BAD_DIGEST:
                return new(EstadoAssinatura.Invalida, null, "Assinatura inválida: o arquivo foi alterado depois de assinado.");
            case WinTrust.CERT_E_UNTRUSTEDROOT or WinTrust.CERT_E_CHAINING or WinTrust.CERT_E_EXPIRED or WinTrust.CERT_E_REVOKED
                or WinTrust.TRUST_E_EXPLICIT_DISTRUST or WinTrust.CRYPT_E_SECURITY_SETTINGS:
                return new(EstadoAssinatura.NaoConfiavel, Signatario(caminho), $"Assinatura presente, mas não confiável neste Windows (0x{hr:X8}).");
            default:
                return new(EstadoAssinatura.Falha, null, $"Não foi possível verificar a assinatura (0x{hr:X8}).");
        }
    }

    private static bool EmPastaDoSistema(string caminho)
    {
        var p = Path.GetFullPath(caminho);
        return PastasSistema.Any(r => r.Length > 0 && p.StartsWith(r.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Impressões SHA-1 e SHA-256 e número de série do certificado que assinou (para a lista de certificados usados por vírus).</summary>
    public static IReadOnlyList<string> Impressoes(string caminho)
    {
        try
        {
#pragma warning disable SYSLIB0057 // único jeito na BCL de ler o certificado embutido num PE
            using var c = new X509Certificate2(X509Certificate.CreateFromSignedFile(caminho));
#pragma warning restore SYSLIB0057
            return [c.Thumbprint, c.GetCertHashString(HashAlgorithmName.SHA256), c.SerialNumber];
        }
        catch (CryptographicException)
        {
            return [];
        }
    }

    private static string? Signatario(string caminho)
    {
        try
        {
#pragma warning disable SYSLIB0057 // único jeito na BCL de ler o certificado embutido num PE
            using var c = new X509Certificate2(X509Certificate.CreateFromSignedFile(caminho));
#pragma warning restore SYSLIB0057
            return c.GetNameInfo(X509NameType.SimpleName, false);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static unsafe int VerificarArquivo(string caminho)
    {
        fixed (char* p = caminho)
        {
            var fi = new WINTRUST_FILE_INFO { cbStruct = (uint)sizeof(WINTRUST_FILE_INFO), pcwszFilePath = (IntPtr)p };
            var wd = new WINTRUST_DATA
            {
                cbStruct = (uint)sizeof(WINTRUST_DATA),
                dwUIChoice = WinTrust.WTD_UI_NONE,
                fdwRevocationChecks = WinTrust.WTD_REVOKE_NONE,
                dwUnionChoice = WinTrust.WTD_CHOICE_FILE,
                pInfo = (IntPtr)(&fi),
                dwStateAction = WinTrust.WTD_STATEACTION_VERIFY,
                dwProvFlags = WinTrust.WTD_REVOCATION_CHECK_NONE | WinTrust.WTD_CACHE_ONLY_URL_RETRIEVAL,
            };
            var g = WinTrust.AcaoVerificar;
            var hr = WinTrust.WinVerifyTrust(new IntPtr(-1), ref g, ref wd);
            wd.dwStateAction = WinTrust.WTD_STATEACTION_CLOSE;
            WinTrust.WinVerifyTrust(new IntPtr(-1), ref g, ref wd);
            return hr;
        }
    }

    private static unsafe bool NoCatalogo(string caminho)
    {
        foreach (var alg in new[] { "SHA256", "SHA1" })
        {
            var g = WinTrust.AcaoDriver;
            if (!WinTrust.CryptCATAdminAcquireContext2(out var admin, ref g, alg, IntPtr.Zero, 0))
            {
                continue;
            }

            try
            {
                using var fh = File.OpenHandle(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                uint cb = 0;
                WinTrust.CryptCATAdminCalcHashFromFileHandle2(admin, fh, ref cb, null, 0);
                if (cb is 0 or > 64)
                {
                    continue;
                }

                var hash = new byte[cb];
                fixed (byte* ph = hash)
                {
                    if (!WinTrust.CryptCATAdminCalcHashFromFileHandle2(admin, fh, ref cb, ph, 0))
                    {
                        continue;
                    }

                    var anterior = IntPtr.Zero;
                    var cat = WinTrust.CryptCATAdminEnumCatalogFromHash(admin, ph, cb, 0, ref anterior);
                    if (cat == IntPtr.Zero)
                    {
                        continue;
                    }

                    try
                    {
                        var info = new CATALOG_INFO { cbStruct = (uint)Marshal.SizeOf<CATALOG_INFO>() };
                        if (!WinTrust.CryptCATCatalogInfoFromContext(cat, ref info, 0))
                        {
                            continue;
                        }

                        var tag = Convert.ToHexString(hash);
                        fixed (char* pCat = info.wszCatalogFile)
                        fixed (char* pTag = tag)
                        fixed (char* pArq = caminho)
                        {
                            var ci = new WINTRUST_CATALOG_INFO
                            {
                                cbStruct = (uint)sizeof(WINTRUST_CATALOG_INFO),
                                pcwszCatalogFilePath = (IntPtr)pCat,
                                pcwszMemberTag = (IntPtr)pTag,
                                pcwszMemberFilePath = (IntPtr)pArq,
                                hCatAdmin = admin,
                            };
                            var wd = new WINTRUST_DATA
                            {
                                cbStruct = (uint)sizeof(WINTRUST_DATA),
                                dwUIChoice = WinTrust.WTD_UI_NONE,
                                fdwRevocationChecks = WinTrust.WTD_REVOKE_NONE,
                                dwUnionChoice = WinTrust.WTD_CHOICE_CATALOG,
                                pInfo = (IntPtr)(&ci),
                                dwStateAction = WinTrust.WTD_STATEACTION_VERIFY,
                                dwProvFlags = WinTrust.WTD_REVOCATION_CHECK_NONE | WinTrust.WTD_CACHE_ONLY_URL_RETRIEVAL,
                            };
                            var ga = WinTrust.AcaoVerificar;
                            var hr = WinTrust.WinVerifyTrust(new IntPtr(-1), ref ga, ref wd);
                            wd.dwStateAction = WinTrust.WTD_STATEACTION_CLOSE;
                            WinTrust.WinVerifyTrust(new IntPtr(-1), ref ga, ref wd);
                            if (hr == 0)
                            {
                                return true;
                            }
                        }
                    }
                    finally
                    {
                        WinTrust.CryptCATAdminReleaseCatalogContext(admin, cat, 0);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
            finally
            {
                WinTrust.CryptCATAdminReleaseContext(admin, 0);
            }
        }

        return false;
    }
}

internal static class Amsi
{
    [DllImport("amsi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    public static extern int AmsiInitialize(string appName, out IntPtr amsiContext);

    [DllImport("amsi.dll", ExactSpelling = true)]
    public static extern void AmsiUninitialize(IntPtr amsiContext);

    [DllImport("amsi.dll", ExactSpelling = true)]
    public static extern int AmsiOpenSession(IntPtr amsiContext, out IntPtr session);

    [DllImport("amsi.dll", ExactSpelling = true)]
    public static extern void AmsiCloseSession(IntPtr amsiContext, IntPtr session);

    [DllImport("amsi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    public static extern unsafe int AmsiScanBuffer(IntPtr amsiContext, byte* buffer, uint length, string contentName, IntPtr session, out int result);
}

/// <summary>
/// Cliente AMSI próprio. Só é criado se houver provedor registrado (HKLM\SOFTWARE\Microsoft\AMSI\Providers);
/// sem provedor, "não detectado" seria indistinguível de "ninguém olhou", então o motor fica indisponível.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ScannerAmsi : IScannerAmsi, IDisposable
{
    public const int Detectado = 32768; // AmsiResultIsMalware é macro em amsi.h
    private readonly Lock _trava = new();
    private IntPtr _ctx;

    private ScannerAmsi(IntPtr ctx) => _ctx = ctx;

    public static ScannerAmsi? Criar(out string motivo)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\AMSI\Providers");
            if (k is null || k.SubKeyCount == 0)
            {
                motivo = "Nenhum provedor AMSI registrado neste Windows (antivírus desligado ou sem suporte).";
                return null;
            }

            var hr = Amsi.AmsiInitialize("CataCarnica", out var ctx);
            if (hr != 0 || ctx == IntPtr.Zero)
            {
                motivo = $"AmsiInitialize falhou (0x{hr:X8}).";
                return null;
            }

            motivo = $"{k.SubKeyCount} provedor(es) AMSI registrado(s).";
            return new ScannerAmsi(ctx);
        }
        catch (DllNotFoundException)
        {
            motivo = "amsi.dll indisponível.";
            return null;
        }
    }

    public unsafe ResultadoAmsi Escanear(ReadOnlySpan<byte> conteudo, string nome)
    {
        lock (_trava)
        {
            if (_ctx == IntPtr.Zero)
            {
                return new(VereditoAmsi.Falha, 0, "AMSI encerrado.");
            }

            var hr = Amsi.AmsiOpenSession(_ctx, out var sessao);
            if (hr != 0)
            {
                return new(VereditoAmsi.Falha, hr, $"AmsiOpenSession falhou (0x{hr:X8}).");
            }

            try
            {
                int r;
                fixed (byte* p = conteudo)
                {
                    hr = Amsi.AmsiScanBuffer(_ctx, p, (uint)conteudo.Length, nome, sessao, out r);
                }

                if (hr != 0)
                {
                    return new(VereditoAmsi.Falha, hr, $"AmsiScanBuffer falhou (0x{hr:X8}); o motor AMSI não opinou.");
                }

                return r >= Detectado
                    ? new(VereditoAmsi.Detectado, r, $"O provedor AMSI classificou como malicioso (código {r}).")
                    : r is >= 0x4000 and <= 0x4FFF
                        ? new(VereditoAmsi.BloqueadoAdmin, r, "Conteúdo bloqueado por política do administrador.")
                        : new(VereditoAmsi.NaoDetectado, r, string.Empty);
            }
            finally
            {
                Amsi.AmsiCloseSession(_ctx, sessao);
            }
        }
    }

    public void Dispose()
    {
        lock (_trava)
        {
            if (_ctx != IntPtr.Zero)
            {
                Amsi.AmsiUninitialize(_ctx);
                _ctx = IntPtr.Zero;
            }
        }
    }
}

/// <summary>Chave da quarentena protegida com DPAPI do usuário atual.</summary>
[SupportedOSPlatform("windows")]
public sealed class ProtetorDpapi : IProtetorChave
{
    private static readonly byte[] Entropia = Encoding.UTF8.GetBytes("CataCarnica.Quarentena.v1");

    public byte[] Proteger(byte[] claro) => ProtectedData.Protect(claro, Entropia, DataProtectionScope.CurrentUser);

    public byte[] Desproteger(byte[] protegido) => ProtectedData.Unprotect(protegido, Entropia, DataProtectionScope.CurrentUser);
}
