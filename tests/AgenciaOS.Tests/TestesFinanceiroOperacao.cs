using System.Net;
using System.Text.RegularExpressions;
using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using AgenciaOS.Services.Tenancy;
using AgenciaOS.ViewModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AgenciaOS.Tests;

/// <summary>
/// Etapa 3 do financeiro (HTTP + Postgres): pagamentos parciais (cenário 3), juros/desconto, idempotência,
/// estorno por pagamento, baixa em lote, transferências, recorrências e fluxo de caixa.
/// </summary>
[Collection("http")]
[Trait("Categoria", "Integracao")]
public class TestesFinanceiroOperacao(AppMultiTenant app)
{
    private static readonly DateTime Dez = new(2025, 12, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Jan = new(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Jan15 = new(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Fev = new(2026, 2, 5, 0, 0, 0, DateTimeKind.Utc);

    private static string D(DateTime d) => d.ToString("yyyy-MM-dd");

    private async Task<T> NoBanco<T>(Func<ApplicationDbContext, Task<T>> f)
    {
        using var db = app.BancoSistema(out var escopo);
        using (escopo) return await f(db);
    }

    /// <summary>Serviço no escopo da agência Alpha (como numa requisição).</summary>
    private T Servico<T>(out IServiceScope escopo) where T : notnull
    {
        escopo = app.Services.CreateScope();
        escopo.ServiceProvider.GetRequiredService<TenantContext>().UsarAgencia(app.AgenciaAlpha);
        return escopo.ServiceProvider.GetRequiredService<T>();
    }

    private async Task<int> CategoriaAsync(Navegador nav, string nome, TipoFinanceiro tipo = TipoFinanceiro.Entrada)
    {
        Assert.Equal(HttpStatusCode.OK, (await nav.GetAsync("/Financeiro/ContasReceber")).StatusCode);
        return await NoBanco(db => db.CategoriasFinanceiras.Where(c => c.AgenciaId == app.AgenciaAlpha && c.Nome == nome && c.Tipo == tipo).Select(c => c.Id).SingleAsync());
    }

    private async Task<int> ContaAsync(Navegador nav, string nome, string saldoInicial = "0", string data = "2025-01-01")
    {
        var r = await nav.PostFormAsync("/ContasBancarias/Salvar", "/ContasBancarias/Form", new()
        {
            ["id"] = "0", ["nome"] = nome, ["tipo"] = "Corrente", ["saldoInicial"] = saldoInicial, ["dataSaldoInicial"] = data
        });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return await NoBanco(db => db.ContasBancarias.Where(c => c.Nome == nome).Select(c => c.Id).SingleAsync());
    }

    private static async Task<int> CriarAsync(Navegador nav, string tipo, string descricao, string valor, int categoria, DateTime competencia, DateTime vencimento,
        int? conta = null)
    {
        var campos = new Dictionary<string, string>
        {
            ["Tipo"] = tipo, ["Descricao"] = descricao, ["Valor"] = valor, ["CategoriaFinanceiraId"] = categoria.ToString(),
            ["DataCompetencia"] = D(competencia), ["DataVencimento"] = D(vencimento), ["Modo"] = "normal"
        };
        if (conta != null) campos["ContaBancariaId"] = conta.ToString()!;
        var r = await nav.PostFormAsync("/Financeiro/Criar", $"/Financeiro/Novo?tipo={tipo}", campos);
        Assert.True(r.StatusCode == HttpStatusCode.Redirect, $"Criar retornou {r.StatusCode}");
        return int.Parse(Regex.Match(r.Headers.Location!.OriginalString, @"/Financeiro/Detalhes/(\d+)").Groups[1].Value);
    }

    private static Task<HttpResponseMessage> PagarAsync(Navegador nav, int id, DateTime data, int conta, string? valor = null,
        string? juros = null, string? desconto = null, string? chave = null)
    {
        var campos = new Dictionary<string, string> { ["id"] = id.ToString(), ["data"] = D(data), ["contaBancariaId"] = conta.ToString(), ["forma"] = "Pix" };
        if (valor != null) campos["valor"] = valor;
        if (juros != null) campos["juros"] = juros;
        if (desconto != null) campos["desconto"] = desconto;
        if (chave != null) campos["chave"] = chave;
        return nav.PostFormAsync("/Financeiro/Baixar", $"/Financeiro/Detalhes/{id}", campos);
    }

    private async Task<decimal> SaldoAsync(int conta)
    {
        var caixa = Servico<CaixaService>(out var e);
        using (e) return (await caixa.SaldosAsync()).Single(s => s.Conta.Id == conta).SaldoAtual;
    }

    private Task<Financeiro> TituloAsync(int id) => NoBanco(db => db.Financeiros.Include(f => f.Liquidacoes).Include(f => f.Historico).SingleAsync(f => f.Id == id));

    // Cenário 3 — R$ 5.000 recebidos em duas parcelas (2.000 + 3.000), sem duplicar receita
    [Fact]
    public async Task Cenario3_recebimento_parcial_2000_mais_3000_sem_duplicar_receita()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, "Mensalidades");
        var conta = await ContaAsync(admin, "Banco Cenario 3", "1.000,00");
        var id = await CriarAsync(admin, "Entrada", "Projeto cenário 3", "5.000,00", cat, Dez, Jan);

        Assert.Equal(HttpStatusCode.Redirect, (await PagarAsync(admin, id, Jan15, conta, "2.000,00")).StatusCode);
        var t = await TituloAsync(id);
        Assert.False(t.Pago);
        Assert.Null(t.DataPagamento);
        Assert.Equal(2000m, t.ValorPago);
        Assert.Equal(3000m, t.SaldoAberto);
        Assert.Equal(StatusTitulo.Vencido, t.Status); // venceu em 10/01 e ainda falta receber

        // Receber mais que o saldo é recusado
        await PagarAsync(admin, id, Fev, conta, "3.000,01");
        Assert.Equal(2000m, (await TituloAsync(id)).ValorPago);

        Assert.Equal(HttpStatusCode.Redirect, (await PagarAsync(admin, id, Fev, conta, "3.000,00")).StatusCode);
        t = await TituloAsync(id);
        Assert.True(t.Pago);
        Assert.Equal(Fev, t.DataPagamento); // quitado na data do último recebimento
        Assert.Equal(5000m, t.ValorPago);
        Assert.Equal(2, t.Liquidacoes.Count);
        Assert.Equal(5000m, t.Liquidacoes.Sum(l => l.ValorMovimentado));
        Assert.Equal(2, t.Historico.Count(h => h.Acao == "Baixa"));
        Assert.Equal((Dez, Jan), (t.DataCompetencia, t.DataVencimento)); // competência e previsão intactas

        // Mais um recebimento depois de quitado é recusado
        await PagarAsync(admin, id, Fev, conta, "1,00");
        Assert.Equal(2, (await TituloAsync(id)).Liquidacoes.Count);

        // Realizado: 2.000 em janeiro + 3.000 em fevereiro = 5.000, nunca 10.000
        using (var db = app.BancoSistema(out var e))
        using (e)
        {
            var doTitulo = db.LiquidacoesFinanceiras.Where(l => l.FinanceiroId == id && !l.Estornada);
            Assert.Equal(2000m, await doTitulo.Where(l => l.Data >= new DateTime(2026, 1, 1) && l.Data < new DateTime(2026, 2, 1)).SumAsync(l => l.ValorPrincipal + l.Juros - l.Desconto));
            Assert.Equal(3000m, await doTitulo.Where(l => l.Data >= new DateTime(2026, 2, 1) && l.Data < new DateTime(2026, 3, 1)).SumAsync(l => l.ValorPrincipal + l.Juros - l.Desconto));
            Assert.Equal(5000m, await doTitulo.SumAsync(l => l.ValorPrincipal + l.Juros - l.Desconto));
            Assert.Equal(5000m, await db.MovimentacoesBancarias.Where(m => m.ContaBancariaId == conta).SumAsync(m => m.Tipo == TipoFinanceiro.Entrada ? m.Valor : -m.Valor));
        }
        Assert.Equal(6000m, await SaldoAsync(conta)); // 1.000 inicial + 5.000

        // O título aparece no recorte de recebimento de janeiro e de fevereiro (um pagamento em cada), e uma vez só na competência
        string Lista(string html) => WebUtility.HtmlDecode(html);
        var jan = Lista(await (await admin.GetAsync("/Financeiro/ContasReceber?Base=pagamento&De=2026-01-01&Ate=2026-01-31&Status=todos")).Content.ReadAsStringAsync());
        var fev = Lista(await (await admin.GetAsync("/Financeiro/ContasReceber?Base=pagamento&De=2026-02-01&Ate=2026-02-28&Status=todos")).Content.ReadAsStringAsync());
        var mar = Lista(await (await admin.GetAsync("/Financeiro/ContasReceber?Base=pagamento&De=2026-03-01&Ate=2026-03-31&Status=todos")).Content.ReadAsStringAsync());
        Assert.Contains("Projeto cenário 3", jan);
        Assert.Contains("Projeto cenário 3", fev);
        Assert.DoesNotContain("Projeto cenário 3", mar);
        var comp = Lista(await (await admin.GetAsync("/Financeiro/ContasReceber?Base=competencia&De=2025-12-01&Ate=2025-12-31&Status=todos")).Content.ReadAsStringAsync());
        Assert.Single(Regex.Matches(comp, "Projeto cenário 3"));
    }

    [Fact]
    public async Task Pagamento_parcial_com_juros_e_desconto_abate_o_saldo_certo()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, "Freelancers", TipoFinanceiro.Saida);
        var conta = await ContaAsync(admin, "Banco Juros", "5.000,00");
        var id = await CriarAsync(admin, "Saida", "Fornecedor com juros", "1.000,00", cat, Dez, Jan);

        // Pagou 600 com 20 de multa: abate 580
        await PagarAsync(admin, id, Jan15, conta, "600,00", juros: "20,00");
        var t = await TituloAsync(id);
        Assert.Equal(580m, t.ValorPago);
        Assert.Equal(420m, t.SaldoAberto);
        Assert.Equal(StatusTitulo.Vencido, t.Status);

        // Pagou 400 com 20 de desconto: abate 420 e quita
        await PagarAsync(admin, id, Fev, conta, "400,00", desconto: "20,00");
        t = await TituloAsync(id);
        Assert.True(t.Pago);
        Assert.Equal(1000m, t.ValorPago);
        Assert.Equal(1000m, t.Liquidacoes.Sum(l => l.ValorMovimentado)); // 600 + 400 saíram da conta
        Assert.Equal(4000m, await SaldoAsync(conta));
        // Título pago tem valor travado
        Assert.Equal(1000m, (await TituloAsync(id)).Valor);
    }

    [Fact]
    public async Task Mesmo_envio_repetido_nao_liquida_duas_vezes()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, "Consultoria");
        var conta = await ContaAsync(admin, "Banco Idempotencia");
        var id = await CriarAsync(admin, "Entrada", "Consultoria idempotente", "500,00", cat, Dez, Jan);

        // Duplo clique / reenvio do mesmo formulário (mesma chave)
        var chave = Guid.NewGuid().ToString("N");
        await PagarAsync(admin, id, Fev, conta, "100,00", chave: chave);
        await PagarAsync(admin, id, Fev, conta, "100,00", chave: chave);
        Assert.Equal(100m, (await TituloAsync(id)).ValorPago);

        // Duas requisições simultâneas com a mesma chave
        var chave2 = Guid.NewGuid().ToString("N");
        var s1 = Servico<LiquidacaoService>(out var e1);
        var s2 = Servico<LiquidacaoService>(out var e2);
        using (e1) using (e2)
        {
            var p = new LiquidacaoService.Pedido(id, Fev, conta, ValorPago: 50m, Chave: chave2);
            var rs = await Task.WhenAll(s1.LiquidarAsync(p, null), s2.LiquidarAsync(p, null));
            Assert.All(rs, r => Assert.True(r.Ok || r.Erro!.Contains("ao mesmo tempo")));
        }
        var t = await TituloAsync(id);
        Assert.Equal(150m, t.ValorPago);
        Assert.Equal(2, t.Liquidacoes.Count);
        Assert.Equal(150m, await SaldoAsync(conta));
    }

    [Fact]
    public async Task Estorno_de_um_pagamento_devolve_o_saldo_e_corrige_a_conta()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, "Consultoria");
        var conta = await ContaAsync(admin, "Banco Estorno Parcial", "100,00");
        var id = await CriarAsync(admin, "Entrada", "Estorno parcial", "500,00", cat, Dez, Jan);
        await PagarAsync(admin, id, Jan15, conta, "200,00");
        await PagarAsync(admin, id, Fev, conta, "300,00");
        var t = await TituloAsync(id);
        Assert.True(t.Pago);
        Assert.Equal(600m, await SaldoAsync(conta));

        // Estorna o primeiro (200): volta a faltar 200 e o título deixa de estar pago
        var primeiro = t.Liquidacoes.OrderBy(l => l.Data).First();
        await admin.PostFormAsync("/Financeiro/EstornarLiquidacao", $"/Financeiro/Detalhes/{id}", new() { ["id"] = primeiro.Id.ToString(), ["motivo"] = "" });
        Assert.False((await NoBanco(db => db.LiquidacoesFinanceiras.SingleAsync(l => l.Id == primeiro.Id))).Estornada); // sem motivo, recusado
        var r = await admin.PostFormAsync("/Financeiro/EstornarLiquidacao", $"/Financeiro/Detalhes/{id}", new() { ["id"] = primeiro.Id.ToString(), ["motivo"] = "Pix devolvido" });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        t = await TituloAsync(id);
        Assert.False(t.Pago);
        Assert.Null(t.DataPagamento);
        Assert.Equal(300m, t.ValorPago);
        Assert.Equal(200m, t.SaldoAberto);
        Assert.True(t.Liquidacoes.Single(l => l.Id == primeiro.Id).Estornada);
        Assert.Equal(400m, await SaldoAsync(conta)); // movimentação inversa, nada apagado
        Assert.Equal(3, await NoBanco(db => db.MovimentacoesBancarias.CountAsync(m => m.ContaBancariaId == conta)));
        Assert.Contains(t.Historico, h => h.Acao == "Estorno da baixa" && h.Detalhes!.Contains("Pix devolvido"));

        // Estornar de novo o mesmo pagamento é recusado
        await admin.PostFormAsync("/Financeiro/EstornarLiquidacao", $"/Financeiro/Detalhes/{id}", new() { ["id"] = primeiro.Id.ToString(), ["motivo"] = "de novo" });
        Assert.Equal(400m, await SaldoAsync(conta));

        // Com pagamento parcial valendo, não pode ser cancelado nem excluído
        await admin.PostFormAsync($"/Financeiro/Cancelar/{id}", "/Financeiro/ContasReceber", new() { ["motivo"] = "x" });
        await admin.PostFormAsync($"/Financeiro/Excluir/{id}", "/Financeiro/ContasReceber", new());
        t = await TituloAsync(id);
        Assert.False(t.Cancelado);

        // Recebe de novo o que falta: quita outra vez
        await PagarAsync(admin, id, Fev, conta);
        t = await TituloAsync(id);
        Assert.True(t.Pago);
        Assert.Equal(600m, await SaldoAsync(conta));
    }

    [Fact]
    public async Task Data_futura_ou_antes_do_saldo_inicial_e_recusada()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, "Consultoria");
        var conta = await ContaAsync(admin, "Banco Recente", "0", "2026-01-20");
        var id = await CriarAsync(admin, "Entrada", "Datas inválidas", "100,00", cat, Dez, Jan);

        await PagarAsync(admin, id, DataFinanceira.Hoje.AddDays(1), conta);
        await PagarAsync(admin, id, Jan15, conta); // conta começa em 20/01
        Assert.Equal(0m, (await TituloAsync(id)).ValorPago);
        await PagarAsync(admin, id, Fev, conta);
        Assert.True((await TituloAsync(id)).Pago);
    }

    [Fact]
    public async Task Baixa_em_lote_e_tudo_ou_nada()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, "Ferramentas e softwares", TipoFinanceiro.Saida);
        var conta = await ContaAsync(admin, "Banco Lote", "1.000,00");
        var a = await CriarAsync(admin, "Saida", "Lote A", "100,00", cat, Dez, Jan);
        var b = await CriarAsync(admin, "Saida", "Lote B", "200,00", cat, Dez, Jan);
        var c = await CriarAsync(admin, "Saida", "Lote C", "300,00", cat, Dez, Jan);
        await admin.PostFormAsync($"/Financeiro/Cancelar/{c}", "/Financeiro/ContasPagar", new() { ["motivo"] = "duplicado" });

        async Task<HttpResponseMessage> Lote(params int[] ids)
        {
            var campos = new List<KeyValuePair<string, string>>
            {
                new("data", D(Fev)), new("contaBancariaId", conta.ToString()), new("chave", Guid.NewGuid().ToString("N")),
                new("__RequestVerificationToken", await admin.TokenAsync("/Financeiro/ContasPagar"))
            };
            campos.AddRange(ids.Select(i => new KeyValuePair<string, string>("ids", i.ToString())));
            return await admin.Http.PostAsync("/Financeiro/BaixarLote", new FormUrlEncodedContent(campos));
        }

        // Um cancelado no meio: nenhum é liquidado
        await Lote(a, b, c);
        Assert.False((await TituloAsync(a)).Pago);
        Assert.False((await TituloAsync(b)).Pago);
        Assert.Equal(1000m, await SaldoAsync(conta));

        Assert.Equal(HttpStatusCode.Redirect, (await Lote(a, b)).StatusCode);
        Assert.True((await TituloAsync(a)).Pago);
        Assert.True((await TituloAsync(b)).Pago);
        Assert.Equal(700m, await SaldoAsync(conta));

        // Receita e despesa juntas no mesmo lote: recusado
        var catR = await CategoriaAsync(admin, "Consultoria");
        var r = await CriarAsync(admin, "Entrada", "Lote receita", "50,00", catR, Dez, Jan);
        var d = await CriarAsync(admin, "Saida", "Lote despesa", "50,00", cat, Dez, Jan);
        await Lote(r, d);
        Assert.False((await TituloAsync(r)).Pago || (await TituloAsync(d)).Pago);
    }

    [Fact]
    public async Task Transferencia_muda_saldos_sem_virar_receita_e_pode_ser_estornada()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var origem = await ContaAsync(admin, "Transf Origem", "1.000,00");
        var destino = await ContaAsync(admin, "Transf Destino", "0");
        decimal receitaAntes;
        using (var db = app.BancoSistema(out var e)) using (e)
            receitaAntes = await db.LiquidacoesFinanceiras.SumAsync(l => l.ValorPrincipal);

        var chave = Guid.NewGuid().ToString("N");
        Dictionary<string, string> Campos(int o, int dst, string valor, string k) => new()
        {
            ["contaOrigemId"] = o.ToString(), ["contaDestinoId"] = dst.ToString(), ["data"] = D(Fev), ["valor"] = valor, ["descricao"] = "Reserva", ["chave"] = k
        };
        Assert.Equal(HttpStatusCode.Redirect, (await admin.PostFormAsync("/Transferencias/Salvar", "/Transferencias/Nova", Campos(origem, destino, "300,00", chave))).StatusCode);
        await admin.PostFormAsync("/Transferencias/Salvar", "/Transferencias/Nova", Campos(origem, destino, "300,00", chave)); // reenvio
        Assert.Equal(HttpStatusCode.OK, (await admin.PostFormAsync("/Transferencias/Salvar", "/Transferencias/Nova", Campos(origem, origem, "10,00", Guid.NewGuid().ToString("N")))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostFormAsync("/Transferencias/Salvar", "/Transferencias/Nova", Campos(origem, destino, "0", Guid.NewGuid().ToString("N")))).StatusCode);

        Assert.Equal(700m, await SaldoAsync(origem));
        Assert.Equal(300m, await SaldoAsync(destino));
        Assert.Equal(1, await NoBanco(db => db.TransferenciasBancarias.CountAsync(t => t.ContaOrigemId == origem)));
        using (var db = app.BancoSistema(out var e)) using (e)
            Assert.Equal(receitaAntes, await db.LiquidacoesFinanceiras.SumAsync(l => l.ValorPrincipal)); // não é receita nem despesa

        // Fluxo: no consolidado a transferência não aparece; filtrando a conta de destino, aparece como entrada
        var caixa = Servico<CaixaService>(out var ec);
        using (ec)
        {
            var filtro = new FiltroFluxo { De = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), Ate = new DateTime(2026, 2, 28, 0, 0, 0, DateTimeKind.Utc) };
            var doDestino = await caixa.FluxoAsync(new FiltroFluxo { De = filtro.De, Ate = filtro.Ate, ContaBancariaId = destino }, default);
            Assert.Equal(300m, doDestino.TotalEntradasRealizadas);
            var detalhe = await caixa.DetalheAsync(filtro.De.Value, filtro.Ate.Value, null);
            Assert.DoesNotContain(detalhe.Movimentacoes, m => m.ContaBancariaId == destino);
        }

        var id = await NoBanco(db => db.TransferenciasBancarias.Where(t => t.ContaOrigemId == origem).Select(t => t.Id).SingleAsync());
        await admin.PostFormAsync("/Transferencias/Estornar", "/Transferencias", new() { ["id"] = id.ToString(), ["motivo"] = "Conta errada" });
        await admin.PostFormAsync("/Transferencias/Estornar", "/Transferencias", new() { ["id"] = id.ToString(), ["motivo"] = "de novo" });
        Assert.Equal(1000m, await SaldoAsync(origem));
        Assert.Equal(0m, await SaldoAsync(destino));
        Assert.Equal(4, await NoBanco(db => db.MovimentacoesBancarias.CountAsync(m => m.TransferenciaId == id))); // 2 + 2 de estorno
        Assert.True((await NoBanco(db => db.TransferenciasBancarias.SingleAsync(t => t.Id == id))).Estornada);
    }

    [Fact]
    public async Task Recorrencia_gera_um_titulo_por_competencia_sem_duplicar()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, "Mensalidades");
        var hoje = DataFinanceira.Hoje;
        var mesAtual = DataFinanceira.InicioMes(hoje.Year, hoje.Month);
        var inicio = mesAtual.AddMonths(-2);

        var r = await admin.PostFormAsync("/Recorrencias/Salvar", "/Recorrencias/Form", new()
        {
            ["Id"] = "0", ["Tipo"] = "Entrada", ["Descricao"] = "Mensalidade recorrente teste", ["Valor"] = "1.500,00", ["IntervaloMeses"] = "1",
            ["InicioCompetencia"] = inicio.ToString("yyyy-MM"), ["DiaVencimento"] = "31", ["MesesAposCompetencia"] = "1",
            ["CategoriaFinanceiraId"] = cat.ToString(), ["ClienteId"] = app.ClienteA.ToString()
        });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var recId = await NoBanco(db => db.RecorrenciasFinanceiras.Where(x => x.Descricao == "Mensalidade recorrente teste").Select(x => x.Id).SingleAsync());

        Task<List<Financeiro>> Titulos() => NoBanco(db => db.Financeiros.Where(f => f.RecorrenciaId == recId).OrderBy(f => f.DataCompetencia).ToListAsync());
        var titulos = await Titulos();
        // Do início (mês −2) até o horizonte (mês +2): 5 competências
        Assert.Equal(Enumerable.Range(0, 5).Select(i => inicio.AddMonths(i)), titulos.Select(t => t.DataCompetencia));
        Assert.All(titulos, t =>
        {
            Assert.Equal(1500m, t.Valor);
            var mesVenc = t.DataCompetencia.AddMonths(1);
            Assert.Equal(new DateTime(mesVenc.Year, mesVenc.Month, DateTime.DaysInMonth(mesVenc.Year, mesVenc.Month)), t.DataVencimento); // dia 31 → último dia
            Assert.Equal(app.ClienteA, t.ClienteId);
        });

        // Gerar de novo, inclusive em paralelo, não duplica
        var g1 = Servico<RecorrenciaService>(out var e1);
        var g2 = Servico<RecorrenciaService>(out var e2);
        using (e1) using (e2)
        {
            await Task.WhenAll(g1.GerarAsync(), g2.GerarAsync());
        }
        Assert.Equal(5, (await Titulos()).Count);

        // Título gerado não é excluído (seria gerado de novo), só cancelado; cancelado não volta
        var ultimo = titulos[^1];
        await admin.PostFormAsync($"/Financeiro/Excluir/{ultimo.Id}", "/Financeiro/ContasReceber", new());
        Assert.True(await NoBanco(db => db.Financeiros.AnyAsync(f => f.Id == ultimo.Id)));
        await admin.PostFormAsync($"/Financeiro/Cancelar/{ultimo.Id}", "/Financeiro/ContasReceber", new() { ["motivo"] = "cliente pausou" });
        var g3 = Servico<RecorrenciaService>(out var e3);
        using (e3) await g3.GerarAsync();
        Assert.Equal(5, (await Titulos()).Count);

        // Encerrar cancelando os futuros: competências depois do mês atual, ainda sem pagamento
        await admin.PostFormAsync($"/Recorrencias/Encerrar/{recId}", $"/Recorrencias/Detalhes/{recId}", new() { ["cancelarFuturos"] = "true" });
        titulos = await Titulos();
        Assert.All(titulos.Where(t => t.DataCompetencia > mesAtual), t => Assert.True(t.Cancelado));
        Assert.All(titulos.Where(t => t.DataCompetencia <= mesAtual), t => Assert.False(t.Cancelado));
        Assert.False((await NoBanco(db => db.RecorrenciasFinanceiras.SingleAsync(x => x.Id == recId))).Ativa);

        // Telas
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/Recorrencias/Detalhes/{recId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/Recorrencias/Form/{recId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/Financeiro/Detalhes/{titulos[0].Id}")).StatusCode);
    }

    [Fact]
    public async Task Lancamento_recorrente_pelo_formulario_vira_recorrencia_com_termino()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, "Ferramentas e softwares", TipoFinanceiro.Saida);
        var hoje = DataFinanceira.Hoje;
        var comp = DataFinanceira.InicioMes(hoje.Year, hoje.Month).AddMonths(-1).AddDays(4); // dia 5 do mês passado
        var r = await admin.PostFormAsync("/Financeiro/Criar", "/Financeiro/Novo?tipo=Saida", new()
        {
            ["Tipo"] = "Saida", ["Descricao"] = "Assinatura ferramenta", ["Valor"] = "99,90", ["CategoriaFinanceiraId"] = cat.ToString(),
            ["DataCompetencia"] = D(comp), ["DataVencimento"] = D(comp.AddDays(5)), ["Modo"] = "fixo", ["MesesFixa"] = "3", ["IntervaloMeses"] = "1"
        });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("/Recorrencias/Detalhes/", r.Headers.Location!.OriginalString);
        var rec = await NoBanco(db => db.RecorrenciasFinanceiras.SingleAsync(x => x.Descricao == "Assinatura ferramenta"));
        Assert.Equal(comp.AddMonths(2).AddDays(-4), rec.FimCompetencia); // 3 lançamentos
        Assert.Equal(10, rec.DiaVencimento);
        Assert.Equal(0, rec.MesesAposCompetencia);
        var titulos = await NoBanco(db => db.Financeiros.Where(f => f.RecorrenciaId == rec.Id).ToListAsync());
        Assert.Equal(3, titulos.Count);
        Assert.Equal(3, titulos.Select(t => t.DataCompetencia).Distinct().Count());
    }

    [Fact]
    public async Task Fluxo_de_caixa_separa_realizado_previsto_e_vencido()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cat = await CategoriaAsync(admin, "Serviços de marketing");
        var conta = await ContaAsync(admin, "Banco Fluxo", "2.000,00");
        var hoje = DataFinanceira.Hoje;

        var recebido = await CriarAsync(admin, "Entrada", "Fluxo recebido", "1.000,00", cat, hoje, hoje, conta);
        await PagarAsync(admin, recebido, hoje, conta);
        await CriarAsync(admin, "Entrada", "Fluxo a receber", "400,00", cat, hoje, hoje.AddDays(10), conta);
        await CriarAsync(admin, "Entrada", "Fluxo vencido", "70,00", cat, hoje.AddDays(-5), hoje.AddDays(-5), conta);

        var caixa = Servico<CaixaService>(out var e);
        using (e)
        {
            var fluxo = await caixa.FluxoAsync(new FiltroFluxo { De = hoje.AddDays(-7), Ate = hoje.AddDays(15), Agrupamento = "dia", ContaBancariaId = conta });
            Assert.Equal(23, fluxo.Linhas.Count);
            Assert.Equal(2000m, fluxo.SaldoInicial);
            Assert.Equal(1000m, fluxo.TotalEntradasRealizadas);
            Assert.Equal(470m, fluxo.TotalEntradasPrevistas); // 400 a vencer + 70 vencido, cada um no seu dia
            Assert.Equal(3000m, fluxo.SaldoHoje);
            Assert.Equal(3400m, fluxo.SaldoFinalProjetado); // o vencido fica fora da projeção
            Assert.Equal(70m, fluxo.VencidosReceber);
            Assert.Equal(1000m, fluxo.Linhas.Single(l => l.Inicio == hoje).EntradasRealizadas);
            Assert.Equal(400m, fluxo.Linhas.Single(l => l.Inicio == hoje.AddDays(10)).EntradasPrevistas);

            var semanal = await caixa.FluxoAsync(new FiltroFluxo { De = hoje.AddDays(-7), Ate = hoje.AddDays(15), Agrupamento = "semana", ContaBancariaId = conta });
            Assert.Equal(1000m, semanal.TotalEntradasRealizadas);
            Assert.Equal(hoje.AddDays(-7), semanal.Linhas[0].Inicio);
            Assert.Equal(hoje.AddDays(15), semanal.Linhas[^1].Fim);
            Assert.Equal(3400m, semanal.SaldoFinalProjetado);

            var detalhe = await caixa.DetalheAsync(hoje, hoje.AddDays(15), conta);
            Assert.Contains(detalhe.Movimentacoes, m => m.Descricao.Contains("Fluxo recebido"));
            Assert.Contains(detalhe.Titulos, t => t.Descricao == "Fluxo a receber");
        }
        var html = WebUtility.HtmlDecode(await (await admin.GetAsync($"/FluxoCaixa?ContaBancariaId={conta}&Agrupamento=semana")).Content.ReadAsStringAsync());
        Assert.Contains("Banco Fluxo", html);
    }
}
