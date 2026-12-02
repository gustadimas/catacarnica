using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CataCarnica.Core.Scanning.Programas;
using Microsoft.Win32;

namespace CataCarnica.Windows.Seguranca.Programas;

public enum ResultadoFechar
{
    Fechado,
    JaFechou,
    SemPermissao,
    Falhou,
}

/// <summary>Ações da Proteção sobre programas. Só rodam com o clique do Dev (DESIGN.md 02/12).</summary>
public static class AcoesProgramas
{
    /// <summary>Fecha os processos do .exe (confere o caminho de novo: o número do processo pode ter sido reusado).</summary>
    public static ResultadoFechar Fechar(IReadOnlyList<int> pids, string caminho)
    {
        var fechou = 0;
        var negado = false;
        foreach (var pid in pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (!string.Equals(ColetorProgramas.CaminhoDoProcesso(pid), caminho, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                p.Kill();
                p.WaitForExit(5000);
                fechou++;
            }
            catch (ArgumentException)
            {
                // já fechou
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 5)
            {
                negado = true;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
            {
            }
        }

        // Pode haver outros processos do mesmo .exe abertos depois da verificação.
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (pids.Contains(p.Id) || !string.Equals(ColetorProgramas.CaminhoDoProcesso(p.Id), caminho, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    p.Kill();
                    p.WaitForExit(5000);
                    fechou++;
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 5)
                {
                    negado = true;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                }
            }
        }

        return negado ? ResultadoFechar.SemPermissao : fechou > 0 ? ResultadoFechar.Fechado : ResultadoFechar.JaFechou;
    }

    /// <summary>Tira da inicialização guardando o necessário para devolver. Erro em palavras simples, ou nulo.</summary>
    public static (InicializacaoDesligada? Feito, string? Erro) Tirar(ItemInicializacao i, string pastaGuardados)
    {
        var id = Guid.NewGuid();
        try
        {
            switch (i.Tipo)
            {
                case TipoInicializacao.Registro:
                {
                    var p = i.Id.Split('|');
                    var (hive, view) = ColetorProgramas.Hive(p[1]);
                    using var raiz = RegistryKey.OpenBaseKey(hive, view);
                    using var k = raiz.OpenSubKey(p[2], writable: true);
                    if (k?.GetValue(i.ValorNome ?? p[3], null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not { } valor)
                    {
                        return (null, "Já não abre com o Windows.");
                    }

                    var tipo = k.GetValueKind(i.ValorNome ?? p[3]);
                    k.DeleteValue(i.ValorNome ?? p[3], throwOnMissingValue: false);
                    return (new InicializacaoDesligada(id, i, valor.ToString(), tipo.ToString(), null, null, DateTimeOffset.Now), null);
                }

                case TipoInicializacao.PastaInicializar:
                {
                    if (!File.Exists(i.Origem))
                    {
                        return (null, "Já não abre com o Windows.");
                    }

                    Directory.CreateDirectory(pastaGuardados);
                    var destino = Path.Combine(pastaGuardados, $"{id:N}-{Path.GetFileName(i.Origem)}");
                    File.Move(i.Origem, destino);
                    return (new InicializacaoDesligada(id, i, null, null, destino, null, DateTimeOffset.Now), null);
                }

                case TipoInicializacao.Tarefa:
                    LigarTarefa(i.Origem, false);
                    return (new InicializacaoDesligada(id, i, null, null, null, null, DateTimeOffset.Now), null);

                case TipoInicializacao.Servico:
                {
                    using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + i.Origem, writable: true);
                    if (k?.GetValue("Start") is not int antes)
                    {
                        return (null, "Já não abre com o Windows.");
                    }

                    k.SetValue("Start", 4, RegistryValueKind.DWord);
                    return (new InicializacaoDesligada(id, i, null, null, null, antes, DateTimeOffset.Now), null);
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return (null, "O Windows não deixou mudar. Abra o CataCarniça como administrador e tente de novo.");
        }
        catch (Exception ex) when (ex is IOException or COMException)
        {
            return (null, "Não deu para tirar da inicialização: " + ex.Message);
        }

        return (null, "Tipo desconhecido.");
    }

    /// <summary>Devolve à inicialização. Nulo = deu certo.</summary>
    public static string? Devolver(InicializacaoDesligada d)
    {
        var i = d.Item;
        try
        {
            switch (i.Tipo)
            {
                case TipoInicializacao.Registro:
                {
                    var p = i.Id.Split('|');
                    var (hive, view) = ColetorProgramas.Hive(p[1]);
                    using var raiz = RegistryKey.OpenBaseKey(hive, view);
                    using var k = raiz.CreateSubKey(p[2], writable: true);
                    var tipo = Enum.TryParse<RegistryValueKind>(d.TipoValor, out var t) ? t : RegistryValueKind.String;
                    k.SetValue(i.ValorNome ?? p[3], d.Valor ?? string.Empty, tipo);
                    return null;
                }

                case TipoInicializacao.PastaInicializar:
                    if (d.CaminhoGuardado is null || !File.Exists(d.CaminhoGuardado))
                    {
                        return "O atalho guardado não está mais lá.";
                    }

                    if (File.Exists(i.Origem))
                    {
                        return null;
                    }

                    File.Move(d.CaminhoGuardado, i.Origem);
                    return null;

                case TipoInicializacao.Tarefa:
                    LigarTarefa(i.Origem, true);
                    return null;

                case TipoInicializacao.Servico:
                {
                    using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + i.Origem, writable: true);
                    k?.SetValue("Start", d.InicioAnterior ?? 2, RegistryValueKind.DWord);
                    return null;
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return "O Windows não deixou devolver. Abra o CataCarniça como administrador e tente de novo.";
        }
        catch (Exception ex) when (ex is IOException or COMException)
        {
            return "Não deu para devolver: " + ex.Message;
        }

        return null;
    }

    private static void LigarTarefa(string caminho, bool ligar)
    {
        var tipo = Type.GetTypeFromProgID("Schedule.Service") ?? throw new IOException("Agendador de Tarefas indisponível.");
        dynamic servico = Activator.CreateInstance(tipo)!;
        servico.Connect();
        var i = caminho.LastIndexOf('\\');
        dynamic pasta = servico.GetFolder(i <= 0 ? "\\" : caminho[..i]);
        dynamic t = pasta.GetTask(caminho[(i + 1)..]);
        t.Enabled = ligar;
    }

    /// <summary>
    /// Abre o desinstalador do próprio programa (comando registrado pelo programa) e espera terminar.
    /// Devolve se o programa ainda está instalado, ou nulo se o desinstalador não abriu.
    /// </summary>
    public static async Task<bool?> DesinstalarAsync(ProgramaInstalado p, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(p.Desinstalar))
        {
            return null;
        }

        var l = ComandoWin.Ler(p.Desinstalar, Environment.ExpandEnvironmentVariables, File.Exists);
        if (l.Exe is null)
        {
            return null;
        }

        try
        {
            using var proc = Process.Start(new ProcessStartInfo(l.Exe, l.Argumentos) { UseShellExecute = true });
            if (proc is null)
            {
                return null;
            }

            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (Win32Exception)
        {
            return null; // cancelou a pergunta do Windows ou o desinstalador não existe
        }

        // Muitos desinstaladores abrem outro processo e saem: dá um tempo antes de conferir.
        for (var i = 0; i < 20 && ColetorProgramas.AindaInstalado(p); i++)
        {
            await Task.Delay(1500, ct).ConfigureAwait(false);
        }

        return ColetorProgramas.AindaInstalado(p);
    }
}
