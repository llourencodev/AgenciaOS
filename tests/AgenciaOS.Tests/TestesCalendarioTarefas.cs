using AgenciaOS.Models;
using Xunit;

namespace AgenciaOS.Tests;

/// <summary>Tarefas com prazo aparecem no calendário, com a mesma visibilidade da tela de Tarefas.</summary>
[Collection("http")]
[Trait("Categoria", "Integracao")]
public class TestesCalendarioTarefas(AppMultiTenant app)
{
    [Fact]
    public async Task Tarefa_com_prazo_aparece_no_calendario_so_para_quem_pode_ver()
    {
        var hoje = DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);
        var sufixo = Guid.NewGuid().ToString("N")[..6];
        using (var db = app.BancoSistema(out var escopo))
        using (escopo)
        {
            db.Tarefas.AddRange(
                new Tarefa { AgenciaId = app.AgenciaAlpha, ClienteId = app.ClienteA, Titulo = $"Cal Padaria {sufixo}", Prazo = hoje },
                new Tarefa { AgenciaId = app.AgenciaAlpha, ClienteId = app.ClienteA2, Titulo = $"Cal Oficina {sufixo}", Prazo = hoje },
                new Tarefa { AgenciaId = app.AgenciaAlpha, ClienteId = app.ClienteA, Titulo = $"Cal Sem prazo {sufixo}" },
                new Tarefa { AgenciaId = app.AgenciaBeta, ClienteId = app.ClienteBeta, Titulo = $"Cal Beta {sufixo}", Prazo = hoje });
            await db.SaveChangesAsync();
        }
        var url = $"/Calendario?mes={hoje.Month}&ano={hoje.Year}";

        var admin = await (await (await app.LoginAsync("admin@alpha.test")).GetAsync(url)).Content.ReadAsStringAsync();
        Assert.Contains($"Cal Padaria {sufixo}", admin);
        Assert.Contains($"Cal Oficina {sufixo}", admin);
        Assert.DoesNotContain($"Cal Sem prazo {sufixo}", admin);
        Assert.DoesNotContain($"Cal Beta {sufixo}", admin);

        var filtrado = await (await (await app.LoginAsync("admin@alpha.test")).GetAsync(url + $"&clienteId={app.ClienteA}")).Content.ReadAsStringAsync();
        Assert.Contains($"Cal Padaria {sufixo}", filtrado);
        Assert.DoesNotContain($"Cal Oficina {sufixo}", filtrado);

        var cliente = await (await (await app.LoginAsync("clientea@alpha.test")).GetAsync(url)).Content.ReadAsStringAsync();
        Assert.Contains($"Cal Padaria {sufixo}", cliente);
        Assert.DoesNotContain($"Cal Oficina {sufixo}", cliente);
    }
}
