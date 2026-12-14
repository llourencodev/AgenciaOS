using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using AgenciaOS.Services.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AgenciaOS.Tests;

/// <summary>Valores digitados e datas do financeiro (sem banco).</summary>
public class TestesFinanceiroUnitarios
{
    [Theory]
    [InlineData("5.000,00", 5000)]
    [InlineData("5000,5", 5000.5)]
    [InlineData("1.234.567,89", 1234567.89)]
    [InlineData("1234.56", 1234.56)]
    [InlineData("1.500", 1500)]
    [InlineData("R$ 2.000,00", 2000)]
    [InlineData("0,005", 0.01)]
    public void Dinheiro_aceita_padrao_brasileiro(string texto, decimal esperado)
    {
        Assert.True(Dinheiro.TryParse(texto, out var v));
        Assert.Equal(esperado, v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData(null)]
    public void Dinheiro_recusa_texto_invalido(string? texto) => Assert.False(Dinheiro.TryParse(texto, out _));

    [Fact]
    public void Somar_meses_ajusta_fim_de_mes_e_mantem_dia_sem_hora()
    {
        var d = DataFinanceira.SomarMeses(new DateTime(2027, 1, 31, 0, 0, 0, DateTimeKind.Utc), 1);
        Assert.Equal(new DateTime(2027, 2, 28), d);
        Assert.Equal(DateTimeKind.Utc, d.Kind);
        Assert.Equal(TimeSpan.Zero, d.TimeOfDay);
    }

    [Fact]
    public void Status_separa_cancelado_pago_vencido_e_aberto()
    {
        var passado = DataFinanceira.Hoje.AddDays(-1);
        Assert.Equal(StatusTitulo.Vencido, new Financeiro { DataVencimento = passado }.Status);
        Assert.Equal(StatusTitulo.EmAberto, new Financeiro { DataVencimento = DataFinanceira.Hoje }.Status); // vence hoje: ainda não venceu
        Assert.Equal(StatusTitulo.Pago, new Financeiro { DataVencimento = passado, Pago = true }.Status);
        Assert.Equal(StatusTitulo.Cancelado, new Financeiro { DataVencimento = passado, Cancelado = true }.Status);
    }

    [Fact]
    public void Permissoes_marcar_todas_e_acesso_completo_e_nenhuma_e_so_visualizar()
    {
        Assert.Null(AcessoFinanceiro.Gravar(PermissoesFinanceiras.Todas.Select(p => p.Codigo)));
        Assert.Equal("Visualizar", AcessoFinanceiro.Gravar([]));
        Assert.Equal("Visualizar,Baixar", AcessoFinanceiro.Gravar(["Baixar", "inventada"]));
    }
}

/// <summary>
/// Etapa 2 do financeiro, de ponta a ponta (HTTP + Postgres): cadastro, parcelamento, baixa sem duplicidade,
/// competência × vencimento × realização, cancelamento/estorno, permissões e isolamento entre agências.
/// </summary>
[Collection("http")]
[Trait("Categoria", "Integracao")]
public class TestesFinanceiro(AppMultiTenant app)
{
    // Datas no passado: a realização (pagamento/recebimento) não pode ser futura
    private static readonly DateTime Dez = new(2025, 12, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Jan = new(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Fev = new(2026, 2, 5, 0, 0, 0, DateTimeKind.Utc);

    private static bool Negado(HttpResponseMessage r) =>
        r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden
        || (r.StatusCode == HttpStatusCode.Redirect && r.Headers.Location?.OriginalString.Contains("AcessoNegado") == true);

    private static string D(DateTime d) => d.ToString("yyyy-MM-dd");

    private async Task<T> NoBanco<T>(Func<ApplicationDbContext, Task<T>> f)
    {
        using var db = app.BancoSistema(out var escopo);
        using (escopo) return await f(db);
    }

    /// <summary>Abre o financeiro (cria os padrões da agência) e devolve a categoria pedida.</summary>
    private async Task<int> CategoriaAsync(Navegador nav, int agencia, string nome)
    {
        Assert.Equal(HttpStatusCode.OK, (await nav.GetAsync("/Financeiro/ContasReceber")).StatusCode);
        return await NoBanco(db => db.CategoriasFinanceiras.Where(c => c.AgenciaId == agencia && c.Nome == nome).Select(c => c.Id).SingleAsync());
    }

    private async Task<int> ContaAsync(Navegador nav, string nome, string saldoInicial = "1.000,00")
    {
        var r = await nav.PostFormAsync("/ContasBancarias/Salvar", "/ContasBancarias/Form", new()
        {
            ["id"] = "0", ["nome"] = nome, ["tipo"] = "Corrente", ["saldoInicial"] = saldoInicial, ["dataSaldoInicial"] = "2026-01-01"
        });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return await NoBanco(db => db.ContasBancarias.Where(c => c.Nome == nome).Select(c => c.Id).SingleAsync());
    }

    private static Dictionary<string, string> Titulo(string tipo, string descricao, string valor, int categoria, DateTime competencia, DateTime vencimento) => new()
    {
        ["Tipo"] = tipo, ["Descricao"] = descricao, ["Valor"] = valor, ["CategoriaFinanceiraId"] = categoria.ToString(),
        ["DataCompetencia"] = D(competencia), ["DataVencimento"] = D(vencimento), ["DataEmissao"] = D(competencia), ["Modo"] = "normal"
    };

    private static async Task<int> CriarAsync(Navegador nav, Dictionary<string, string> campos)
    {
        var tipo = campos["Tipo"];
        var r = await nav.PostFormAsync("/Financeiro/Criar", $"/Financeiro/Novo?tipo={tipo}", campos);
        var corpo = r.StatusCode == HttpStatusCode.OK ? await r.Content.ReadAsStringAsync() : "";
        Assert.True(r.StatusCode == HttpStatusCode.Redirect, $"Criar retornou {r.StatusCode}: {Regex.Match(corpo, "alert-danger[^<]*<i[^>]*></i>([^<]*)").Groups[1].Value}");
        return int.Parse(Regex.Match(r.Headers.Location!.OriginalString, @"/Financeiro/Detalhes/(\d+)").Groups[1].Value);
    }

    private static Task<HttpResponseMessage> BaixarAsync(Navegador nav, int id, DateTime data, int conta) =>
        nav.PostFormAsync("/Financeiro/Baixar", "/Financeiro/ContasReceber", new()
        {
            ["id"] = id.ToString(), ["data"] = D(data), ["contaBancariaId"] = conta.ToString(), ["forma"] = "Pix"
        });

    private static async Task<string> ListaAsync(Navegador nav, string lista, string baseData, DateTime de, DateTime ate, string status = "todos") =>
        WebUtility.HtmlDecode(await (await nav.GetAsync($"/Financeiro/{lista}?Base={baseData}&De={D(de)}&Ate={D(ate)}&Status={status}")).Content.ReadAsStringAsync());

    private static DateTime FimMes(DateTime d) => new DateTime(d.Year, d.Month, 1).AddMonths(1).AddDays(-1);
    private static DateTime InicioMes(DateTime d) => new(d.Year, d.Month, 1);

    // Cenário 1 — Receita: competência dezembro, vencimento janeiro, recebimento fevereiro
    [Fact]
    public async Task Cenario1_receita_competencia_dezembro_vencimento_janeiro_recebimento_fevereiro()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, app.AgenciaAlpha, "Mensalidades");
        var conta = await ContaAsync(admin, "Banco Cenario 1", "1.000,00");

        var campos = Titulo("Entrada", "Gestão de redes - cenário 1", "5.000,00", cat, Dez, Jan);
        campos["ClienteId"] = app.ClienteA.ToString();
        var id = await CriarAsync(admin, campos);

        var t = await NoBanco(db => db.Financeiros.Include(f => f.Historico).SingleAsync(f => f.Id == id));
        Assert.Equal(5000m, t.Valor);
        Assert.Equal(Dez, t.DataCompetencia);
        Assert.Equal(Jan, t.DataVencimento);
        Assert.False(t.Pago);
        Assert.Null(t.DataPagamento);
        Assert.Contains(t.Historico, h => h.Acao == "Criado");

        Assert.Equal(HttpStatusCode.Redirect, (await BaixarAsync(admin, id, Fev, conta)).StatusCode);
        t = await NoBanco(db => db.Financeiros.SingleAsync(f => f.Id == id));
        Assert.True(t.Pago);
        Assert.Equal(Fev, t.DataPagamento);
        Assert.Equal(Dez, t.DataCompetencia); // a baixa não mexe na competência
        Assert.Equal(Jan, t.DataVencimento);  // nem na previsão

        // Cada data aparece só no seu próprio recorte
        Assert.Contains("cenário 1", await ListaAsync(admin, "ContasReceber", "competencia", InicioMes(Dez), FimMes(Dez)));
        Assert.DoesNotContain("cenário 1", await ListaAsync(admin, "ContasReceber", "competencia", InicioMes(Jan), FimMes(Jan)));
        Assert.Contains("cenário 1", await ListaAsync(admin, "ContasReceber", "vencimento", InicioMes(Jan), FimMes(Jan)));
        Assert.DoesNotContain("cenário 1", await ListaAsync(admin, "ContasReceber", "vencimento", InicioMes(Fev), FimMes(Fev)));
        Assert.Contains("cenário 1", await ListaAsync(admin, "ContasReceber", "pagamento", InicioMes(Fev), FimMes(Fev)));
        Assert.DoesNotContain("cenário 1", await ListaAsync(admin, "ContasReceber", "pagamento", InicioMes(Jan), FimMes(Jan)));

        // Saldo da conta = inicial + recebido
        using var escopo = app.Services.CreateScope();
        escopo.ServiceProvider.GetRequiredService<TenantContext>().UsarAgencia(app.AgenciaAlpha);
        var saldos = await escopo.ServiceProvider.GetRequiredService<CaixaService>().SaldosAsync();
        Assert.Equal(6000m, saldos.Single(s => s.Conta.Id == conta).SaldoAtual);
    }

    // Cenário 2 — Despesa: mesma separação, com fornecedor
    [Fact]
    public async Task Cenario2_despesa_competencia_dezembro_vencimento_janeiro_pagamento_fevereiro()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        await CategoriaAsync(admin, app.AgenciaAlpha, "Mensalidades");
        var cat = await NoBanco(db => db.CategoriasFinanceiras.Where(c => c.AgenciaId == app.AgenciaAlpha && c.Nome == "Freelancers").Select(c => c.Id).SingleAsync());
        var conta = await ContaAsync(admin, "Banco Cenario 2", "10.000,00");
        var forn = await admin.PostFormAsync("/Fornecedores/Salvar", "/Fornecedores/Form", new() { ["id"] = "0", ["nome"] = "Estúdio de Vídeo XYZ", ["documento"] = "12.345.678/0001-90" });
        Assert.Equal(HttpStatusCode.Redirect, forn.StatusCode);
        var fornId = await NoBanco(db => db.Fornecedores.Where(f => f.Nome == "Estúdio de Vídeo XYZ").Select(f => f.Id).SingleAsync());

        var campos = Titulo("Saida", "Edição de vídeo - cenário 2", "1.200,00", cat, Dez, Jan);
        campos["FornecedorId"] = fornId.ToString();
        campos["Desconto"] = "200,00";
        campos["Juros"] = "50,00";
        var id = await CriarAsync(admin, campos);
        Assert.Equal(HttpStatusCode.Redirect, (await BaixarAsync(admin, id, Fev, conta)).StatusCode);

        var t = await NoBanco(db => db.Financeiros.SingleAsync(f => f.Id == id));
        Assert.Equal((Dez, Jan, Fev), (t.DataCompetencia, t.DataVencimento, t.DataPagamento!.Value));
        Assert.Equal(1050m, t.ValorTotal); // 1200 − 200 + 50
        Assert.Equal(fornId, t.FornecedorId);

        Assert.Contains("cenário 2", await ListaAsync(admin, "ContasPagar", "competencia", InicioMes(Dez), FimMes(Dez)));
        Assert.Contains("cenário 2", await ListaAsync(admin, "ContasPagar", "vencimento", InicioMes(Jan), FimMes(Jan)));
        Assert.Contains("cenário 2", await ListaAsync(admin, "ContasPagar", "pagamento", InicioMes(Fev), FimMes(Fev)));
        Assert.DoesNotContain("cenário 2", await ListaAsync(admin, "ContasReceber", "competencia", InicioMes(Dez), FimMes(Dez)));

        using var escopo = app.Services.CreateScope();
        escopo.ServiceProvider.GetRequiredService<TenantContext>().UsarAgencia(app.AgenciaAlpha);
        var saldos = await escopo.ServiceProvider.GetRequiredService<CaixaService>().SaldosAsync();
        Assert.Equal(8950m, saldos.Single(s => s.Conta.Id == conta).SaldoAtual); // 10000 − 1050
    }

    [Fact]
    public async Task Parcelamento_divide_sem_perder_centavos_e_mantem_competencia()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, app.AgenciaAlpha, "Desenvolvimento de sites");
        var campos = Titulo("Entrada", "Site institucional parcelado", "1.000,00", cat, Dez, Jan);
        campos["Modo"] = "parcelado";
        campos["NumeroParcelas"] = "3";
        var r = await admin.PostFormAsync("/Financeiro/Criar", "/Financeiro/Novo?tipo=Entrada", campos);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);

        var parcelas = await NoBanco(db => db.Financeiros.Where(f => f.Descricao.StartsWith("Site institucional parcelado")).OrderBy(f => f.ParcelaAtual).ToListAsync());
        Assert.Equal(3, parcelas.Count);
        Assert.Equal(new[] { 333.33m, 333.33m, 333.34m }, parcelas.Select(p => p.Valor));
        Assert.Equal(1000m, parcelas.Sum(p => p.Valor));
        Assert.Equal(new[] { Jan, Jan.AddMonths(1), Jan.AddMonths(2) }, parcelas.Select(p => p.DataVencimento));
        Assert.All(parcelas, p => Assert.Equal(Dez, p.DataCompetencia));
        Assert.Single(parcelas.Select(p => p.GrupoParcelamentoId).Distinct());
        Assert.Equal("2/3", parcelas[1].DescricaoParcela);
    }

    [Fact]
    public async Task Baixa_duplicada_e_bloqueada_e_nao_altera_saldo()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, app.AgenciaAlpha, "Consultoria");
        var conta = await ContaAsync(admin, "Banco Duplicidade", "0");
        var id = await CriarAsync(admin, Titulo("Entrada", "Consultoria única", "700,00", cat, Dez, Jan));

        await BaixarAsync(admin, id, Fev, conta);
        await BaixarAsync(admin, id, Fev, conta); // segunda tentativa (duplo clique, reenvio)

        var baixas = await NoBanco(db => db.HistoricosFinanceiros.CountAsync(h => h.FinanceiroId == id && h.Acao == "Baixa"));
        Assert.Equal(1, baixas);
        using var escopo = app.Services.CreateScope();
        escopo.ServiceProvider.GetRequiredService<TenantContext>().UsarAgencia(app.AgenciaAlpha);
        var saldos = await escopo.ServiceProvider.GetRequiredService<CaixaService>().SaldosAsync();
        Assert.Equal(700m, saldos.Single(s => s.Conta.Id == conta).SaldoAtual);
    }

    [Fact]
    public async Task Baixas_simultaneas_no_mesmo_titulo_so_uma_vale()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, app.AgenciaAlpha, "Consultoria");
        var conta = await ContaAsync(admin, "Banco Concorrencia", "0");
        var id = await CriarAsync(admin, Titulo("Entrada", "Concorrência de baixa", "300,00", cat, Dez, Jan));

        // Dois serviços (duas requisições) carregam o título ao mesmo tempo
        using var e1 = app.Services.CreateScope();
        using var e2 = app.Services.CreateScope();
        e1.ServiceProvider.GetRequiredService<TenantContext>().UsarAgencia(app.AgenciaAlpha);
        e2.ServiceProvider.GetRequiredService<TenantContext>().UsarAgencia(app.AgenciaAlpha);
        var db1 = e1.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var db2 = e2.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var t1 = await db1.Financeiros.SingleAsync(f => f.Id == id);
        var t2 = await db2.Financeiros.SingleAsync(f => f.Id == id);
        Assert.False(t1.Pago || t2.Pago);

        var s1 = e1.ServiceProvider.GetRequiredService<LiquidacaoService>();
        var s2 = e2.ServiceProvider.GetRequiredService<LiquidacaoService>();
        var r1 = await s1.LiquidarAsync(new LiquidacaoService.Pedido(id, Fev, conta), null);
        var r2 = await s2.LiquidarAsync(new LiquidacaoService.Pedido(id, Fev, conta), null); // t2 já estava carregado como não pago

        Assert.True(r1.Ok);
        Assert.False(r2.Ok);
        Assert.Equal(1, await NoBanco(db => db.HistoricosFinanceiros.CountAsync(h => h.FinanceiroId == id && h.Acao == "Baixa")));
    }

    [Fact]
    public async Task Pago_nao_e_excluido_nem_cancelado_e_estorno_fica_no_historico()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, app.AgenciaAlpha, "Consultoria");
        var conta = await ContaAsync(admin, "Banco Estorno", "0");
        var id = await CriarAsync(admin, Titulo("Entrada", "Título para estorno", "400,00", cat, Dez, Jan));
        await BaixarAsync(admin, id, Fev, conta);

        await admin.PostFormAsync($"/Financeiro/Excluir/{id}", "/Financeiro/ContasReceber", new());
        await admin.PostFormAsync($"/Financeiro/Cancelar/{id}", "/Financeiro/ContasReceber", new() { ["motivo"] = "teste" });
        var t = await NoBanco(db => db.Financeiros.SingleAsync(f => f.Id == id));
        Assert.True(t.Pago);
        Assert.False(t.Cancelado);

        // Editar valor de título pago é recusado
        var edicao = await admin.PostFormAsync("/Financeiro/Atualizar", $"/Financeiro/Editar/{id}", new()
        {
            ["Id"] = id.ToString(), ["Descricao"] = "Título para estorno", ["Valor"] = "999,00", ["CategoriaFinanceiraId"] = cat.ToString(),
            ["DataCompetencia"] = D(Dez), ["DataVencimento"] = D(Jan), ["ContaBancariaId"] = conta.ToString(), ["FormaPagamento"] = "Pix"
        });
        Assert.Equal(HttpStatusCode.OK, edicao.StatusCode);
        Assert.Equal(400m, (await NoBanco(db => db.Financeiros.SingleAsync(f => f.Id == id))).Valor);

        // Estorno sem motivo é recusado; com motivo volta a ficar em aberto
        await admin.PostFormAsync($"/Financeiro/EstornarBaixa/{id}", "/Financeiro/ContasReceber", new() { ["motivo"] = "" });
        Assert.True((await NoBanco(db => db.Financeiros.SingleAsync(f => f.Id == id))).Pago);
        await admin.PostFormAsync($"/Financeiro/EstornarBaixa/{id}", "/Financeiro/ContasReceber", new() { ["motivo"] = "Pix devolvido pelo banco" });
        t = await NoBanco(db => db.Financeiros.Include(f => f.Historico).SingleAsync(f => f.Id == id));
        Assert.False(t.Pago);
        Assert.Null(t.DataPagamento);
        Assert.Contains(t.Historico, h => h.Acao == "Estorno da baixa" && h.Detalhes!.Contains("Pix devolvido"));

        // Já teve baixa: continua sem poder ser excluído, mas pode ser cancelado (e sai dos totais)
        await admin.PostFormAsync($"/Financeiro/Excluir/{id}", "/Financeiro/ContasReceber", new());
        Assert.True(await NoBanco(db => db.Financeiros.AnyAsync(f => f.Id == id)));
        await admin.PostFormAsync($"/Financeiro/Cancelar/{id}", "/Financeiro/ContasReceber", new() { ["motivo"] = "Serviço não prestado" });
        t = await NoBanco(db => db.Financeiros.SingleAsync(f => f.Id == id));
        Assert.True(t.Cancelado);
        Assert.Equal("Serviço não prestado", t.MotivoCancelamento);

        Assert.DoesNotContain("Título para estorno", await ListaAsync(admin, "ContasReceber", "competencia", InicioMes(Dez), FimMes(Dez), "ativos"));
        Assert.Contains("Título para estorno", await ListaAsync(admin, "ContasReceber", "competencia", InicioMes(Dez), FimMes(Dez), "cancelado"));
    }

    [Fact]
    public async Task Titulo_nunca_pago_pode_ser_excluido()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, app.AgenciaAlpha, "Consultoria");
        var id = await CriarAsync(admin, Titulo("Entrada", "Lançado por engano", "10,00", cat, Dez, Jan));
        var r = await admin.PostFormAsync($"/Financeiro/Excluir/{id}", "/Financeiro/ContasReceber", new());
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.False(await NoBanco(db => db.Financeiros.AnyAsync(f => f.Id == id)));
        Assert.True(await NoBanco(db => db.RegistrosAuditoria.AnyAsync(a => a.Acao == "financeiro.excluir" && a.EntidadeId == id.ToString())));
    }

    [Fact]
    public async Task Edicao_com_versao_antiga_e_recusada()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, app.AgenciaAlpha, "Consultoria");
        var id = await CriarAsync(admin, Titulo("Entrada", "Versão original", "100,00", cat, Dez, Jan));
        Dictionary<string, string> Edicao(string desc) => new()
        {
            ["Id"] = id.ToString(), ["Versao"] = Guid.NewGuid().ToString(), ["Descricao"] = desc, ["Valor"] = "100,00",
            ["CategoriaFinanceiraId"] = cat.ToString(), ["DataCompetencia"] = D(Dez), ["DataVencimento"] = D(Jan)
        };
        var r = await admin.PostFormAsync("/Financeiro/Atualizar", $"/Financeiro/Editar/{id}", Edicao("Sobrescrita indevida"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("alterado por outra pessoa", WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync()));
        Assert.Equal("Versão original", (await NoBanco(db => db.Financeiros.SingleAsync(f => f.Id == id))).Descricao);
    }

    [Fact]
    public async Task Validacao_no_servidor_recusa_valor_categoria_de_outro_tipo_e_desconto_maior()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var receita = await CategoriaAsync(admin, app.AgenciaAlpha, "Consultoria");
        var antes = await NoBanco(db => db.Financeiros.CountAsync());

        foreach (var (campo, valor) in new[] { ("Valor", "0"), ("Valor", "abc"), ("Desconto", "500,00") })
        {
            var c = Titulo("Entrada", "Inválido " + campo, "100,00", receita, Dez, Jan);
            c[campo] = valor;
            var r = await admin.PostFormAsync("/Financeiro/Criar", "/Financeiro/Novo?tipo=Entrada", c);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        }
        // Categoria de receita numa conta a pagar
        var r2 = await admin.PostFormAsync("/Financeiro/Criar", "/Financeiro/Novo?tipo=Saida", Titulo("Saida", "Categoria errada", "100,00", receita, Dez, Jan));
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        Assert.Contains("categoria de despesa", WebUtility.HtmlDecode(await r2.Content.ReadAsStringAsync()));
        Assert.Equal(antes, await NoBanco(db => db.Financeiros.CountAsync()));
    }

    [Fact]
    public async Task Permissoes_finas_valem_tambem_para_requisicoes_diretas()
    {
        // Usuário de equipe que só pode visualizar
        using (var escopo = app.Services.GetRequiredService<IServiceScopeFactory>().CriarEscopoSistema())
        {
            var um = escopo.ServiceProvider.GetRequiredService<UserManager<Usuario>>();
            if (await um.FindByEmailAsync("leitor-fin@alpha.test") == null)
            {
                var u = new Usuario { UserName = "leitor-fin@alpha.test", Email = "leitor-fin@alpha.test", Nome = "Leitor", AgenciaId = app.AgenciaAlpha,
                    Tipo = TipoUsuario.Equipe, EmailConfirmed = true, PermissoesFinanceiro = PermissoesFinanceiras.Visualizar };
                Assert.True((await um.CreateAsync(u, AppMultiTenant.Senha)).Succeeded);
                await um.AddToRoleAsync(u, "Equipe");
            }
        }
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, app.AgenciaAlpha, "Consultoria");
        var conta = await ContaAsync(admin, "Banco Permissões", "0");
        var id = await CriarAsync(admin, Titulo("Entrada", "Título protegido", "50,00", cat, Dez, Jan));

        var leitor = await app.LoginAsync("leitor-fin@alpha.test");
        Assert.Equal(HttpStatusCode.OK, (await leitor.GetAsync("/Financeiro/ContasReceber")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await leitor.GetAsync($"/Financeiro/Detalhes/{id}")).StatusCode);
        Assert.True(Negado(await leitor.GetAsync("/Financeiro/Novo?tipo=Entrada")));
        Assert.True(Negado(await leitor.GetAsync("/Financeiro/Relatorio")));
        Assert.True(Negado(await leitor.GetAsync("/ContasBancarias/Form")));

        var antes = await NoBanco(db => db.Financeiros.CountAsync());
        Assert.True(Negado(await leitor.PostFormAsync("/Financeiro/Criar", "/Financeiro/ContasReceber", Titulo("Entrada", "Invasão", "1,00", cat, Dez, Jan))));
        Assert.True(Negado(await BaixarAsync(leitor, id, Fev, conta)));
        Assert.True(Negado(await leitor.PostFormAsync($"/Financeiro/Cancelar/{id}", "/Financeiro/ContasReceber", new() { ["motivo"] = "x" })));
        Assert.True(Negado(await leitor.PostFormAsync($"/Financeiro/Excluir/{id}", "/Financeiro/ContasReceber", new())));
        Assert.True(Negado(await leitor.PostFormAsync("/CategoriasFinanceiras/SalvarCentro", "/Financeiro/ContasReceber", new() { ["id"] = "0", ["nome"] = "Hack" })));
        Assert.True(Negado(await leitor.PostFormAsync("/Financeiro/BaixarLote", "/Financeiro/ContasReceber", new() { ["ids"] = id.ToString(), ["contaBancariaId"] = conta.ToString(), ["data"] = D(Fev) })));
        Assert.True(Negado(await leitor.PostFormAsync("/Transferencias/Salvar", "/Financeiro/ContasReceber", new() { ["contaOrigemId"] = conta.ToString(), ["contaDestinoId"] = conta.ToString(), ["valor"] = "1,00", ["data"] = D(Fev) })));
        Assert.True(Negado(await leitor.PostFormAsync("/Recorrencias/Salvar", "/Financeiro/ContasReceber", new() { ["Tipo"] = "Entrada", ["Descricao"] = "Hack", ["Valor"] = "1,00" })));
        Assert.True(Negado(await leitor.GetAsync("/Transferencias/Nova")));
        Assert.True(Negado(await leitor.GetAsync("/Recorrencias/Form")));
        Assert.Equal(HttpStatusCode.OK, (await leitor.GetAsync("/FluxoCaixa")).StatusCode);
        Assert.Equal(antes, await NoBanco(db => db.Financeiros.CountAsync()));
        var t = await NoBanco(db => db.Financeiros.SingleAsync(f => f.Id == id));
        Assert.False(t.Pago || t.Cancelado);

        // O menu do leitor não oferece "nova conta" nem baixa
        var lista = await (await leitor.GetAsync("/Financeiro/ContasReceber")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("/Financeiro/Novo", lista);
        Assert.DoesNotContain("data-bs-target=\"#baixaModal\"", lista);

        // Cliente (portal) nunca entra no financeiro
        var cliente = await app.LoginAsync("clientea@alpha.test");
        foreach (var url in new[] { "/Financeiro", $"/Financeiro/Detalhes/{id}", "/Fornecedores", "/ContasBancarias", "/CategoriasFinanceiras",
                     "/FluxoCaixa", "/Recorrencias", "/Transferencias" })
            Assert.True(Negado(await cliente.GetAsync(url)), url);
    }

    [Fact]
    public async Task Agencia_nao_ve_nem_usa_dados_financeiros_de_outra()
    {
        var alpha = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(alpha, app.AgenciaAlpha, "Consultoria");
        var contaAlpha = await ContaAsync(alpha, "Banco Secreto Alpha", "0");
        var id = await CriarAsync(alpha, Titulo("Entrada", "Receita confidencial Alpha", "900,00", cat, Dez, Jan));

        var beta = await app.LoginAsync("admin@beta.test");
        var catBeta = await CategoriaAsync(beta, app.AgenciaBeta, "Consultoria");
        Assert.NotEqual(cat, catBeta); // cada agência tem suas próprias categorias

        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync($"/Financeiro/Detalhes/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync($"/Financeiro/Editar/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync($"/ContasBancarias/Detalhes/{contaAlpha}")).StatusCode);
        Assert.DoesNotContain("Receita confidencial Alpha", await ListaAsync(beta, "ContasReceber", "competencia", InicioMes(Dez), FimMes(Dez)));
        Assert.DoesNotContain("Banco Secreto Alpha", WebUtility.HtmlDecode(await (await beta.GetAsync("/ContasBancarias")).Content.ReadAsStringAsync()));

        // Baixar título da Alpha, ou usar categoria/conta da Alpha num título da Beta, não passa
        await beta.PostFormAsync("/Financeiro/Baixar", "/Financeiro/ContasReceber", new() { ["id"] = id.ToString(), ["data"] = D(Fev), ["contaBancariaId"] = contaAlpha.ToString() });
        Assert.False((await NoBanco(db => db.Financeiros.SingleAsync(f => f.Id == id))).Pago);

        var invasao = Titulo("Entrada", "Usa cadastro da Alpha", "1,00", cat, Dez, Jan);
        invasao["ContaBancariaId"] = contaAlpha.ToString();
        var r = await beta.PostFormAsync("/Financeiro/Criar", "/Financeiro/Novo?tipo=Entrada", invasao);
        Assert.NotEqual(HttpStatusCode.Redirect, r.StatusCode);
        Assert.False(await NoBanco(db => db.Financeiros.AnyAsync(f => f.Descricao == "Usa cadastro da Alpha")));
    }

    [Fact]
    public async Task Lancamentos_antigos_recebem_categoria_nova_e_competencia_do_vencimento()
    {
        // Lançamento no formato antigo (só enum de categoria), como os que já existem nas agências
        int id;
        using (var db = app.BancoSistema(out var escopo))
        using (escopo)
        {
            var antigo = new Financeiro
            {
                AgenciaId = app.AgenciaBeta, Descricao = "Adobe (lançamento antigo)", Valor = 120m, Tipo = TipoFinanceiro.Saida,
                Categoria = CategoriaFinanceiro.Software, DataVencimento = Jan, DataCompetencia = Jan
            };
            db.Financeiros.Add(antigo);
            await db.SaveChangesAsync();
            id = antigo.Id;
        }

        var beta = await app.LoginAsync("admin@beta.test");
        Assert.Equal(HttpStatusCode.OK, (await beta.GetAsync("/Financeiro")).StatusCode);

        var t = await NoBanco(db => db.Financeiros.Include(f => f.CategoriaFinanceira).SingleAsync(f => f.Id == id));
        Assert.Equal("Ferramentas e softwares", t.CategoriaFinanceira!.Nome);
        Assert.Equal(TipoFinanceiro.Saida, t.CategoriaFinanceira.Tipo);
        Assert.Equal(app.AgenciaBeta, t.CategoriaFinanceira.AgenciaId);

        // Visitar de novo não duplica as categorias padrão
        await beta.GetAsync("/Financeiro");
        var n = await NoBanco(db => db.CategoriasFinanceiras.CountAsync(c => c.AgenciaId == app.AgenciaBeta && c.Nome == "Ferramentas e softwares"));
        Assert.Equal(1, n);
    }

    [Fact]
    public async Task Anexo_e_privado_da_agencia_e_comprovante_de_titulo_pago_nao_e_removido()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, app.AgenciaAlpha, "Consultoria");
        var conta = await ContaAsync(admin, "Banco Anexo", "0");
        var id = await CriarAsync(admin, Titulo("Entrada", "Com comprovante", "80,00", cat, Dez, Jan));

        var token = await admin.TokenAsync($"/Financeiro/Detalhes/{id}");
        var pdf = "%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"u8.ToArray();
        using (var form = new MultipartFormDataContent { { new StringContent(token), "__RequestVerificationToken" } })
        {
            var arq = new ByteArrayContent(pdf);
            arq.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(arq, "arquivo", "nota-fiscal.pdf");
            Assert.Equal(HttpStatusCode.Redirect, (await admin.Http.PostAsync($"/Financeiro/Anexar/{id}", form)).StatusCode);
        }
        var anexo = await NoBanco(db => db.AnexosFinanceiros.SingleAsync(a => a.FinanceiroId == id));
        Assert.StartsWith($"agencies/{app.AgenciaAlpha}/finance/", anexo.ChaveArmazenamento);

        var download = await admin.GetAsync($"/Financeiro/Anexo/{anexo.Id}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(pdf, await download.Content.ReadAsByteArrayAsync());

        var beta = await app.LoginAsync("admin@beta.test");
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync($"/Financeiro/Anexo/{anexo.Id}")).StatusCode);

        await BaixarAsync(admin, id, Fev, conta);
        await admin.PostFormAsync($"/Financeiro/RemoverAnexo/{anexo.Id}", $"/Financeiro/Detalhes/{id}", new());
        Assert.True(await NoBanco(db => db.AnexosFinanceiros.AnyAsync(a => a.Id == anexo.Id)));
    }

    [Fact]
    public async Task Telas_do_financeiro_abrem_sem_erro()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        foreach (var url in new[]
                 {
                     "/Financeiro", "/Financeiro/ContasReceber", "/Financeiro/ContasPagar", "/Financeiro/Relatorio",
                     "/Financeiro/Novo?tipo=Entrada", "/Financeiro/Novo?tipo=Saida", "/Fornecedores", "/Fornecedores/Form",
                     "/ContasBancarias", "/ContasBancarias/Form", "/CategoriasFinanceiras", "/CategoriasFinanceiras?aba=centros",
                     "/Financeiro/ContasReceber?mes=1&ano=2027&vencidas=true", "/Financeiro/ContasPagar?Ordem=valor_desc&Pagina=3", "/Dashboard",
                     "/Financeiro/ContasReceber?Status=parcial", "/Financeiro/ContasReceber?Base=pagamento",
                     "/FluxoCaixa", "/FluxoCaixa?Agrupamento=dia", "/FluxoCaixa?Agrupamento=semana", "/FluxoCaixa/Detalhe?de=2026-01-01&ate=2026-01-31",
                     "/Recorrencias", "/Recorrencias?situacao=todas", "/Recorrencias/Form?tipo=Entrada", "/Recorrencias/Form?tipo=Saida",
                     "/Transferencias", "/Transferencias/Nova",
                     "/Financeiro?mes=2&ano=2026", "/Orcamentos", "/Orcamentos?situacao=todos", "/Orcamentos/Form",
                     "/Comissoes", "/Comissoes?status=todas", "/Comissoes/Regras", "/Comissoes/Regra",
                     "/Dre", "/Dre?Regime=caixa&Ano=2026&MesInicio=1&MesFim=3", "/Rentabilidade", "/Rentabilidade?visao=orcamentos",
                     "/Rentabilidade?de=2025-12&ate=2026-02"
                 })
        {
            var r = await admin.GetAsync(url);
            Assert.True(r.StatusCode == HttpStatusCode.OK, $"{url} retornou {r.StatusCode}");
        }
    }
}
