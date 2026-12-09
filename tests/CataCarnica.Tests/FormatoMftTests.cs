using System.Buffers.Binary;
using System.Text;
using CataCarnica.Core.Storage;

namespace CataCarnica.Tests;

public sealed class FormatoMftTests
{
    private const int Setor = 512;
    private const int TamRegistro = 1024;

    /// <summary>Monta um registro FILE com USA, $STANDARD_INFORMATION, $FILE_NAME e $DATA não residente.</summary>
    private static byte[] Registro(bool emUso, bool pasta, ulong pai, string nome, long alocado, long escrita, long acesso,
        byte espacoNome = 1, ulong baseRef = 0, string? segundoNome = null, byte segundoEspaco = 2)
    {
        var r = new byte[TamRegistro];
        Encoding.ASCII.GetBytes("FILE").CopyTo(r, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), 0x30); // USA
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(6), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(0x14), 0x38); // primeiro atributo
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(0x16), (ushort)((emUso ? 1 : 0) | (pasta ? 2 : 0)));
        BinaryPrimitives.WriteUInt64LittleEndian(r.AsSpan(0x20), baseRef);
        var off = 0x38;

        // 0x10 $STANDARD_INFORMATION (residente)
        Atributo(r, ref off, 0x10, 48, v =>
        {
            BinaryPrimitives.WriteInt64LittleEndian(v[8..], escrita);
            BinaryPrimitives.WriteInt64LittleEndian(v[24..], acesso);
        });
        void Nome(string n, byte esp) => Atributo(r, ref off, 0x30, 0x42 + (n.Length * 2), v =>
        {
            BinaryPrimitives.WriteUInt64LittleEndian(v, pai | (3UL << 48)); // número de sequência no alto, ignorado
            v[0x40] = (byte)n.Length;
            v[0x41] = esp;
            Encoding.Unicode.GetBytes(n).CopyTo(v[0x42..]);
        });
        if (segundoNome is not null && segundoEspaco == 2)
        {
            Nome(segundoNome, segundoEspaco); // nome DOS antes do nome longo
        }

        Nome(nome, espacoNome);

        // 0x80 $DATA não residente, sem nome
        var d = off;
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(d), 0x80);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(d + 4), 0x48);
        r[d + 8] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(d + 0x20), 0x40);
        BinaryPrimitives.WriteInt64LittleEndian(r.AsSpan(d + 0x28), alocado);
        off += 0x48;
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(off), 0xFFFF_FFFF);

        // Correções de sequência: guarda os 2 últimos bytes de cada setor no USA e põe o USN no lugar.
        const ushort Usn = 0x0007;
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(0x30), Usn);
        for (var i = 1; i <= 2; i++)
        {
            var fim = (i * Setor) - 2;
            r[0x30 + (i * 2)] = r[fim];
            r[0x30 + (i * 2) + 1] = r[fim + 1];
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(fim), Usn);
        }

        return r;
    }

    private delegate void Escrever(Span<byte> valor);

    private static void Atributo(byte[] r, ref int off, uint tipo, int tamValor, Escrever escrever)
    {
        var tam = (0x18 + tamValor + 7) & ~7;
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(off), tipo);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(off + 4), (uint)tam);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(off + 0x10), (uint)tamValor);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(off + 0x14), 0x18);
        escrever(r.AsSpan(off + 0x18, tamValor));
        off += tam;
    }

    [Fact]
    public void Corrigir_restaura_os_bytes_e_recusa_registro_rasgado()
    {
        var r = Registro(true, false, 5, "a.txt", 4096, 1, 1);
        var copia = (byte[])r.Clone();
        Assert.True(FormatoMft.Corrigir(r, Setor));
        Assert.Equal(0, r[510] | r[511]); // eram zeros antes da correção
        copia[1022] ^= 0xFF; // setor que não foi gravado inteiro
        Assert.False(FormatoMft.Corrigir(copia, Setor));
        var lixo = new byte[TamRegistro];
        Assert.False(FormatoMft.Corrigir(lixo, Setor));
    }

    [Fact]
    public void Trechos_decodifica_deslocamento_negativo_e_esparso()
    {
        // 0x31: 1 byte de tamanho, 3 de deslocamento; depois 0x11 com deslocamento negativo (-0x10); 0x01 esparso; 0x00 fim.
        byte[] run = [0x31, 0x40, 0x00, 0x00, 0x0C, 0x11, 0x20, 0xF0, 0x01, 0x05, 0x00];
        var t = FormatoMft.Trechos(run);
        Assert.Equal([(0x0C0000L, 0x40L), (0x0C0000L - 0x10, 0x20L)], t);
    }

    [Fact]
    public void Trechos_para_em_lista_cortada_ou_invalida()
    {
        Assert.Empty(FormatoMft.Trechos([0x31, 0x40]));
        Assert.Empty(FormatoMft.Trechos([0x9F, 1, 2, 3]));
    }

    [Fact]
    public void Monta_os_caminhos_e_ignora_apagados_e_pastas()
    {
        var regs = new RegistroMft?[40];
        void L(uint i, byte[] r) => FormatoMft.Ler(r, i, Setor, regs);
        L(5, Registro(true, true, 5, ".", 0, 0, 0));
        L(30, Registro(true, true, 5, "Users", 0, 0, 0));
        L(31, Registro(true, true, 30, "Dev", 0, 0, 0));
        L(32, Registro(true, false, 31, "Arquivo com nome longo.mp4", 900_000, 133_000_000_000_000_000, 134_000_000_000_000_000, segundoNome: "ARQUIV~1.MP4"));
        L(33, Registro(false, false, 31, "apagado.bin", 5, 1, 1)); // fora de uso
        L(34, Registro(true, false, 5, "pagefile.sys", 8_000_000, 1, 1));
        L(35, Registro(true, false, 39, "orfao.txt", 1, 1, 1)); // pai que não existe

        var a = FormatoMft.Arquivos(regs, "C:");
        Assert.Equal(2, a.Count);
        var longo = a.Single(x => x.Id == 32);
        Assert.Equal(@"C:\Users\Dev", longo.Pasta);
        Assert.Equal("Arquivo com nome longo.mp4", longo.Nome);
        Assert.Equal(900_000, longo.Tamanho);
        Assert.Equal(DateTime.FromFileTimeUtc(133_000_000_000_000_000), longo.EscritaUtc);
        Assert.Equal(DateTime.FromFileTimeUtc(134_000_000_000_000_000), longo.AcessoUtc);
        Assert.Equal(@"C:", a.Single(x => x.Id == 34).Pasta);
    }

    [Fact]
    public void Registro_de_extensao_completa_o_registro_base()
    {
        var regs = new RegistroMft?[40];
        FormatoMft.Ler(Registro(true, true, 5, ".", 0, 0, 0), 5, Setor, regs);
        FormatoMft.Ler(Registro(true, false, 5, "grande.vhdx", 0, 1, 1), 20, Setor, regs);
        // Extensão (registro 21) aponta para o 20 e traz o $DATA.
        FormatoMft.Ler(Registro(true, false, 5, "grande.vhdx", 64L << 30, 1, 1, baseRef: 20 | (1UL << 48)), 21, Setor, regs);
        var a = Assert.Single(FormatoMft.Arquivos(regs, "D:"));
        Assert.Equal(20u, (uint)a.Id);
        Assert.Equal(64L << 30, a.Tamanho);
    }

    [Fact]
    public void Ciclo_de_pais_nao_trava()
    {
        var regs = new RegistroMft?[10];
        FormatoMft.Ler(Registro(true, true, 7, "a", 0, 0, 0), 6, Setor, regs);
        FormatoMft.Ler(Registro(true, true, 6, "b", 0, 0, 0), 7, Setor, regs);
        FormatoMft.Ler(Registro(true, false, 7, "c.txt", 1, 1, 1), 8, Setor, regs);
        Assert.Empty(FormatoMft.Arquivos(regs, "C:"));
    }

    [Theory]
    [InlineData((ushort)0x0001)] // comprimido
    [InlineData((ushort)0x8000)] // esparso
    public void Arquivo_comprimido_ou_esparso_conta_o_que_ocupa_de_fato(ushort bandeira)
    {
        // Cabeçalho de $DATA não residente com o campo de 0x40 (runs começam em 0x48).
        var a = new byte[0x50];
        BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x0C), bandeira);
        BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x20), 0x48);
        BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x28), 10L << 30);
        BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x40), 3L << 30);
        Assert.Equal(3L << 30, FormatoMft.TamanhoNoDisco(a));

        // Sem a bandeira, vale o alocado.
        BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x0C), 0);
        Assert.Equal(10L << 30, FormatoMft.TamanhoNoDisco(a));

        // Cabeçalho curto (runs em 0x40): não existe o campo, fica o alocado.
        BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x0C), bandeira);
        BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x20), 0x40);
        Assert.Equal(10L << 30, FormatoMft.TamanhoNoDisco(a));
    }
}
