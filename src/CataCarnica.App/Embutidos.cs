namespace CataCarnica.App;

/// <summary>
/// Segredo embutido na hora do build pelo CI (segredo do GitHub, nunca no repositório): a chave do VirusTotal (decisão do
/// Dev, 07/12). Fica embaralhada no .exe (não aparece como texto puro); quem tiver o .exe consegue tirá-la. Desde 07/12 o
/// repositório de versões é público e o acesso de leitura não vai mais no .exe. Sem o arquivo gerado (build local), fica vazio.
/// </summary>
internal static partial class Embutidos
{
    private static readonly byte[] Mistura = "CataCarniça·2026"u8.ToArray();

    static partial void Carregar(ref byte[]? virusTotal, ref byte[]? leituraVersoes);

    public static string? VirusTotal => Abrir(0);

    public static string? LeituraVersoes => Abrir(1);

    private static string? Abrir(int qual)
    {
        byte[]? vt = null, gh = null;
        Carregar(ref vt, ref gh);
        var b = qual == 0 ? vt : gh;
        if (b is not { Length: > 0 })
        {
            return null;
        }

        var r = new byte[b.Length];
        for (var i = 0; i < b.Length; i++)
        {
            r[i] = (byte)(b[i] ^ Mistura[i % Mistura.Length] ^ (byte)(i * 31));
        }

        return System.Text.Encoding.UTF8.GetString(r);
    }
}
