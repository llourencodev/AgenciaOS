using System.Net;
using System.Text.RegularExpressions;
using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using AgenciaOS.Services.Tenancy;
using AgenciaOS.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AgenciaOS.Tests;

/// <summary>
/// Etapa 4 do financeiro (HTTP + Postgres): DRE por competência e por caixa, orçado x realizado de projetos/campanhas,
/// comissões (sem duplicar, com estorno e pagamento), rentabilidade e permissões das telas novas.
/// Cada teste usa um cliente próprio e filtra por ele, para não depender dos dados dos outros testes.
/// </summary>
[Collection("http")]
[Trait("Categoria", "Integracao")]
public class TestesFinanceiroGestao(AppMultiTenant app)
{
    private static readonly DateTime Dez = new(2025, 12, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Jan = new(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Jan15 = new(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Fev = new(2026, 2, 5, 0, 0, 0, DateTimeKind.Utc);

    private static string D(DateTime d) => d.ToString("yyyy-MM-dd");

    private static bool Negado(HttpResponseMessage r) =>
        r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden
        || (r.StatusCode == HttpStatusCode.Redirect && r.Headers.Location?.OriginalString.Contains("AcessoNegado") == true);

    private async Task<T> NoBanco<T>(Func<ApplicationDbContext, Task<T>> f)
    {
        using var db = app.BancoSistema(out var escopo);
        using (escopo) return await f(db);
    }

    private T Servico<T>(out IServiceScope escopo) where T : notnull
    {
        escopo = app.Services.CreateScope();
        escopo.ServiceProvider.GetRequiredService<TenantContext>().UsarAgencia(app.AgenciaAlpha);
        return escopo.ServiceProvider.GetRequiredService<T>();
    }

    private Task<int> ClienteAsync(string nome) => NoBanco(async db =>
    {
        var c = new Cliente { AgenciaId = app.AgenciaAlpha, NomeEmpresa = nome, Responsavel = "r", Email = "c@teste.local" };
        db.Clientes.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    });

    private async Task<int> CategoriaAsync(Navegador nav, string nome, TipoFinanceiro tipo)
    {
        Assert.Equal(HttpStatusCode.OK, (await nav.GetAsync("/Financeiro/ContasReceber")).StatusCode);
        return await NoBanco(db => db.CategoriasFinanceiras.Where(c => c.AgenciaId == app.AgenciaAlpha && c.Nome == nome && c.Tipo == tipo).Select(c => c.Id).SingleAsync());
    }

    private async Task<int> ContaAsync(Navegador nav, string nome)
    {
        var r = await nav.PostFormAsync("/ContasBancarias/Salvar", "/ContasBancarias/Form", new()
        {
            ["id"] = "0", ["nome"] = nome, ["tipo"] = "Corrente", ["saldoInicial"] = "0", ["dataSaldoInicial"] = "2025-01-01"
        });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return await NoBanco(db => db.ContasBancarias.Where(c => c.Nome == nome).Select(c => c.Id).SingleAsync());
    }

    private static async Task<int?> CriarAsync(Navegador nav, string tipo, string descricao, string valor, int categoria, DateTime competencia, DateTime vencimento,
        int? cliente = null, int? orcamento = null)
    {
        var campos = new Dictionary<string, string>
        {
            ["Tipo"] = tipo, ["Descricao"] = descricao, ["Valor"] = valor, ["CategoriaFinanceiraId"] = categoria.ToString(),
            ["DataCompetencia"] = D(competencia), ["DataVencimento"] = D(vencimento), ["Modo"] = "normal"
        };
        if (cliente != null) campos["ClienteId"] = cliente.ToString()!;
        if (orcamento != null) campos["OrcamentoId"] = orcamento.ToString()!;
        var r = await nav.PostFormAsync("/Financeiro/Criar", $"/Financeiro/Novo?tipo={tipo}", campos);
        var m = Regex.Match(r.Headers.Location?.OriginalString ?? "", @"/Financeiro/Detalhes/(\d+)");
        return r.StatusCode == HttpStatusCode.Redirect && m.Success ? int.Parse(m.Groups[1].Value) : null;
    }

    private static Task<HttpResponseMessage> PagarAsync(Navegador nav, int id, DateTime data, int conta, string valor, string? juros = null, string? desconto = null)
    {
        var campos = new Dictionary<string, string> { ["id"] = id.ToString(), ["data"] = D(data), ["contaBancariaId"] = conta.ToString(), ["forma"] = "Pix", ["valor"] = valor };
        if (juros != null) campos["juros"] = juros;
        if (desconto != null) campos["desconto"] = desconto;
        return nav.PostFormAsync("/Financeiro/Baixar", $"/Financeiro/Detalhes/{id}", campos);
    }

    private static decimal Linha(Dre dre, string rotulo) => dre.Linhas.Single(l => l.Rotulo == rotulo).Total;

    private async Task<Dre> DreAsync(int cliente, int ano, int de, int ate, string regime)
    {
        var svc = Servico<IndicadoresService>(out var e);
        using (e) return await svc.DreAsync(new FiltroDre { Ano = ano, MesInicio = de, MesFim = ate, Regime = regime, ClienteId = cliente });
    }

    // DRE: competência em dezembro, realização em fevereiro; cada regime mostra o valor só no seu mês
    [Fact]
    public async Task Dre_por_competencia_e_por_caixa_nao_se_misturam()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cli = await ClienteAsync("Cliente DRE");
        var receita = await CategoriaAsync(admin, "Consultoria", TipoFinanceiro.Entrada);
        var freela = await CategoriaAsync(admin, "Freelancers", TipoFinanceiro.Saida);
        var imposto = await CategoriaAsync(admin, "Impostos e taxas", TipoFinanceiro.Saida);
        var conta = await ContaAsync(admin, "Banco DRE");

        var r = (await CriarAsync(admin, "Entrada", "Consultoria dezembro", "10.000,00", receita, Dez, Jan, cli))!.Value;
        var d = (await CriarAsync(admin, "Saida", "Freelancer dezembro", "3.000,00", freela, Dez, Jan, cli))!.Value;
        await CriarAsync(admin, "Saida", "ISS dezembro", "500,00", imposto, Dez, Jan, cli);
        var cancelado = (await CriarAsync(admin, "Entrada", "Venda cancelada", "999,00", receita, Dez, Jan, cli))!.Value;
        await admin.PostFormAsync($"/Financeiro/Cancelar/{cancelado}", $"/Financeiro/Detalhes/{cancelado}", new() { ["motivo"] = "desistiu" });

        // Recebido com R$ 100 de juros; pago com R$ 200 de desconto
        Assert.Equal(HttpStatusCode.Redirect, (await PagarAsync(admin, r, Fev, conta, "10.100,00", juros: "100,00")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await PagarAsync(admin, d, Fev, conta, "2.800,00", desconto: "200,00")).StatusCode);
        Assert.True((await NoBanco(db => db.Financeiros.SingleAsync(f => f.Id == r))).Pago);
        Assert.True((await NoBanco(db => db.Financeiros.SingleAsync(f => f.Id == d))).Pago);

        // Competência de dezembro: o resultado econômico do mês, pago ou não, sem o cancelado
        var comp = await DreAsync(cli, 2025, 12, 12, "competencia");
        Assert.Equal(10000m, Linha(comp, "Receita bruta"));
        Assert.Equal(-500m, Linha(comp, "Deduções e impostos"));
        Assert.Equal(9500m, Linha(comp, "Receita líquida"));
        Assert.Equal(-3000m, Linha(comp, "Custos dos serviços prestados"));
        Assert.Equal(6500m, Linha(comp, "Lucro bruto"));
        Assert.Equal(6500m, comp.TotalResultado);
        Assert.Equal(65m, comp.Margem);

        // Competência de fevereiro: nenhuma receita/despesa, só os juros e o desconto negociados no pagamento
        var compFev = await DreAsync(cli, 2026, 2, 2, "competencia");
        Assert.Equal(0m, Linha(compFev, "Receita bruta"));
        Assert.Equal(100m, Linha(compFev, "Juros e multas recebidos"));
        Assert.Equal(200m, Linha(compFev, "Descontos obtidos no pagamento"));
        Assert.Equal(300m, compFev.TotalResultado);

        // Caixa: nada em dezembro nem em janeiro (vencimento); tudo em fevereiro, quando o dinheiro se moveu
        var caixaDez = await DreAsync(cli, 2025, 12, 12, "caixa");
        Assert.Equal(0m, caixaDez.TotalResultado);
        var caixa = await DreAsync(cli, 2026, 1, 2, "caixa");
        Assert.Equal(0m, caixa.Resultado[0]);
        Assert.Equal(10000m, Linha(caixa, "Receita bruta"));
        Assert.Equal(-3000m, Linha(caixa, "Custos dos serviços prestados"));
        Assert.Equal(7300m, caixa.TotalResultado); // 10.100 recebidos − 2.800 pagos
        Assert.Equal(10100m, caixa.TotalEntradas);
        Assert.Equal(2800m, caixa.TotalSaidas);

        // A tela mostra os mesmos números e o detalhamento leva aos lançamentos da categoria
        var html = await (await admin.GetAsync($"/Dre?Ano=2025&MesInicio=12&MesFim=12&ClienteId={cli}")).Content.ReadAsStringAsync();
        Assert.Contains("6.500,00", html);
        Assert.Contains($"CategoriaId={receita}", html);
    }

    [Fact]
    public async Task Orcamento_compara_previsto_com_realizado_pelos_lancamentos_vinculados()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cli = await ClienteAsync("Cliente Campanha");
        var outro = await ClienteAsync("Outro cliente");
        var receita = await CategoriaAsync(admin, "Gestão de tráfego", TipoFinanceiro.Entrada);
        var freela = await CategoriaAsync(admin, "Freelancers", TipoFinanceiro.Saida);
        var ferramentas = await CategoriaAsync(admin, "Ferramentas e softwares", TipoFinanceiro.Saida);

        Dictionary<string, string> Form(string nome, int catCusto) => new()
        {
            ["Id"] = "0", ["Nome"] = nome, ["Tipo"] = "Campanha", ["ClienteId"] = cli.ToString(), ["DataInicio"] = D(Dez),
            ["Itens[0].Tipo"] = "Entrada", ["Itens[0].CategoriaFinanceiraId"] = receita.ToString(), ["Itens[0].Valor"] = "8.000,00",
            ["Itens[1].Tipo"] = "Saida", ["Itens[1].CategoriaFinanceiraId"] = catCusto.ToString(), ["Itens[1].Valor"] = "2.000,00", ["Itens[1].Descricao"] = "Designer",
            ["Itens[2].Tipo"] = "Saida", ["Itens[2].Valor"] = "", // linha vazia: ignorada
        };

        // Item de custo com categoria de receita é recusado
        var antes = await NoBanco(db => db.Orcamentos.CountAsync());
        await admin.PostFormAsync("/Orcamentos/Salvar", "/Orcamentos/Form", Form("Campanha inválida", receita));
        Assert.Equal(antes, await NoBanco(db => db.Orcamentos.CountAsync()));

        var r = await admin.PostFormAsync("/Orcamentos/Salvar", "/Orcamentos/Form", Form("Campanha verão", freela));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var id = int.Parse(Regex.Match(r.Headers.Location!.OriginalString, @"/Orcamentos/Detalhes/(\d+)").Groups[1].Value);
        var orc = await NoBanco(db => db.Orcamentos.Include(o => o.Itens).Include(o => o.Historico).SingleAsync(o => o.Id == id));
        Assert.Equal(2, orc.Itens.Count);
        Assert.Equal((8000m, 2000m), (orc.ReceitaPrevista, orc.CustoPrevisto));
        Assert.Single(orc.Historico);

        Assert.NotNull(await CriarAsync(admin, "Entrada", "Gestão campanha", "8.000,00", receita, Dez, Jan, cli, id));
        Assert.NotNull(await CriarAsync(admin, "Saida", "Designer campanha", "2.500,00", freela, Dez, Jan, cli, id));
        Assert.NotNull(await CriarAsync(admin, "Saida", "Ferramenta campanha", "300,00", ferramentas, Jan, Jan, null, id));
        var cancelado = (await CriarAsync(admin, "Entrada", "Extra cancelado", "1.000,00", receita, Dez, Jan, cli, id))!.Value;
        await admin.PostFormAsync($"/Financeiro/Cancelar/{cancelado}", $"/Financeiro/Detalhes/{cancelado}", new() { ["motivo"] = "não houve" });
        // Projeto de um cliente não recebe lançamento de outro cliente
        Assert.Null(await CriarAsync(admin, "Entrada", "De outro cliente", "50,00", receita, Dez, Jan, outro, id));

        var svc = Servico<OrcamentoService>(out var e);
        OrcadoRealizado a;
        using (e) a = (await svc.OrcadoRealizadoAsync([(await svc.ObterAsync(id))!]))[0];
        Assert.Equal(8000m, a.ReceitaRealizada);
        Assert.Equal(2800m, a.CustoRealizado);
        Assert.True(a.CustoEstourado);
        Assert.Equal(5200m, a.ResultadoRealizado);
        Assert.Equal(6000m, a.ResultadoPrevisto);
        var naoPrevisto = Assert.Single(a.Linhas, l => l.NaoOrcado);
        Assert.Equal((ferramentas, 300m), (naoPrevisto.CategoriaId!.Value, naoPrevisto.Realizado));
        Assert.Equal(500m, a.Linhas.Single(l => l.CategoriaId == freela).Diferenca);

        var html = WebUtility.HtmlDecode(await (await admin.GetAsync($"/Orcamentos/Detalhes/{id}")).Content.ReadAsStringAsync());
        Assert.Contains("não previsto", html);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/Financeiro/Novo?tipo=Saida&orcamentoId={id}")).StatusCode);

        // Com lançamentos não pode ser excluído; concluído, não recebe novos lançamentos
        await admin.PostFormAsync($"/Orcamentos/Excluir/{id}", $"/Orcamentos/Detalhes/{id}", new());
        Assert.True(await NoBanco(db => db.Orcamentos.AnyAsync(o => o.Id == id)));
        await admin.PostFormAsync($"/Orcamentos/Situacao/{id}", $"/Orcamentos/Detalhes/{id}", new() { ["status"] = "Concluido" });
        Assert.Equal(StatusOrcamento.Concluido, await NoBanco(db => db.Orcamentos.Where(o => o.Id == id).Select(o => o.Status).SingleAsync()));
        Assert.Null(await CriarAsync(admin, "Entrada", "Depois de concluído", "10,00", receita, Fev, Fev, cli, id));

        // Outra agência não enxerga
        var beta = await app.LoginAsync("admin@beta.test");
        Assert.Equal(HttpStatusCode.NotFound, (await beta.GetAsync($"/Orcamentos/Detalhes/{id}")).StatusCode);
    }

    [Fact]
    public async Task Comissao_e_apurada_uma_vez_por_recebimento_e_acompanha_estornos()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var adminId = await NoBanco(db => db.Users.Where(u => u.Email == "admin@alpha.test").Select(u => u.Id).SingleAsync());
        var cli = await ClienteAsync("Cliente Comissão");
        var outro = await ClienteAsync("Cliente sem comissão");
        var receita = await CategoriaAsync(admin, "Mensalidades", TipoFinanceiro.Entrada);
        var conta = await ContaAsync(admin, "Banco Comissão");

        var r = await admin.PostFormAsync("/Comissoes/SalvarRegra", "/Comissoes/Regra", new()
        {
            ["Id"] = "0", ["Nome"] = "Executivo · Cliente Comissão", ["UsuarioId"] = adminId, ["Percentual"] = "10",
            ["ClienteId"] = cli.ToString(), ["DataInicio"] = "2025-01-01"
        });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var regra = await NoBanco(db => db.RegrasComissao.Where(x => x.ClienteId == cli).Select(x => x.Id).SingleAsync());

        var t = (await CriarAsync(admin, "Entrada", "Mensalidade com comissão", "5.000,00", receita, Dez, Jan, cli))!.Value;
        var semRegra = (await CriarAsync(admin, "Entrada", "Mensalidade sem comissão", "1.000,00", receita, Dez, Jan, outro))!.Value;
        await PagarAsync(admin, t, Jan15, conta, "2.000,00");
        await PagarAsync(admin, t, Fev, conta, "3.000,00");
        await PagarAsync(admin, semRegra, Fev, conta, "1.000,00");

        Task<List<Comissao>> Comissoes() => NoBanco(db => db.Comissoes.Where(c => c.RegraComissaoId == regra).OrderBy(c => c.Id).ToListAsync());

        // Abrir a tela duas vezes apura uma vez só: 10% de cada recebimento
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/Comissoes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/Comissoes")).StatusCode);
        var lista = await Comissoes();
        Assert.Equal([200m, 300m], lista.Select(c => c.Valor));
        Assert.All(lista, c => Assert.Equal(StatusComissao.Pendente, c.Status));
        Assert.False(await NoBanco(db => db.Comissoes.AnyAsync(c => c.FinanceiroId == semRegra)));

        // Estorno do recebimento de R$ 2.000 cancela a comissão pendente dele
        var liqs = await NoBanco(db => db.LiquidacoesFinanceiras.Where(l => l.FinanceiroId == t).OrderBy(l => l.Data).ToListAsync());
        await admin.PostFormAsync("/Financeiro/EstornarLiquidacao", $"/Financeiro/Detalhes/{t}", new() { ["id"] = liqs[0].Id.ToString(), ["motivo"] = "Pix devolvido" });
        await admin.GetAsync("/Comissoes");
        lista = await Comissoes();
        Assert.Equal(StatusComissao.Cancelada, lista[0].Status);
        Assert.Equal(ComissaoService.MotivoEstorno, lista[0].MotivoCancelamento);

        // Aprovar e pagar a de R$ 300: vira uma conta a pagar
        Assert.Equal(HttpStatusCode.Redirect, (await admin.PostFormAsync("/Comissoes/Aprovar", "/Comissoes", new() { ["ids[0]"] = lista[1].Id.ToString() })).StatusCode);
        var lancar = await admin.PostFormAsync("/Comissoes/Lancar", "/Comissoes", new() { ["ids[0]"] = lista[1].Id.ToString(), ["vencimento"] = D(Fev) });
        var pagamento = int.Parse(Regex.Match(lancar.Headers.Location!.OriginalString, @"/Financeiro/Detalhes/(\d+)").Groups[1].Value);
        var titulo = await NoBanco(db => db.Financeiros.Include(f => f.CategoriaFinanceira).SingleAsync(f => f.Id == pagamento));
        Assert.Equal((TipoFinanceiro.Saida, 300m, ComissaoService.NomeCategoria), (titulo.Tipo, titulo.Valor, titulo.CategoriaFinanceira!.Nome));
        Assert.Equal(GrupoDre.DespesasComerciais, titulo.CategoriaFinanceira.GrupoDre);
        lista = await Comissoes();
        Assert.Equal((StatusComissao.Lancada, (int?)pagamento), (lista[1].Status, lista[1].TituloPagamentoId));
        // Lançar de novo a mesma comissão não cria outra conta a pagar
        var contasAntes = await NoBanco(db => db.Financeiros.CountAsync());
        await admin.PostFormAsync("/Comissoes/Lancar", "/Comissoes", new() { ["ids[0]"] = lista[1].Id.ToString(), ["vencimento"] = D(Fev) });
        Assert.Equal(contasAntes, await NoBanco(db => db.Financeiros.CountAsync()));

        // Estorno depois de lançada: ajuste negativo (uma vez só)
        await admin.PostFormAsync("/Financeiro/EstornarLiquidacao", $"/Financeiro/Detalhes/{t}", new() { ["id"] = liqs[1].Id.ToString(), ["motivo"] = "chargeback" });
        await admin.GetAsync("/Comissoes");
        await admin.GetAsync("/Comissoes");
        lista = await Comissoes();
        Assert.Equal(3, lista.Count);
        var ajuste = lista[2];
        Assert.True(ajuste.Ajuste);
        Assert.Equal((-300m, StatusComissao.Pendente), (ajuste.Valor, ajuste.Status));

        // Cancelar a conta a pagar devolve a comissão; como o recebimento foi estornado, ela e o ajuste se cancelam
        await admin.PostFormAsync($"/Financeiro/Cancelar/{pagamento}", $"/Financeiro/Detalhes/{pagamento}", new() { ["motivo"] = "recebimento estornado" });
        await admin.GetAsync("/Comissoes");
        lista = await Comissoes();
        Assert.All(lista, c => Assert.Equal(StatusComissao.Cancelada, c.Status));
        Assert.Null(lista[1].TituloPagamentoId);
    }

    [Fact]
    public async Task Rentabilidade_por_cliente_soma_receita_custos_e_comissoes_do_periodo()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var adminId = await NoBanco(db => db.Users.Where(u => u.Email == "admin@alpha.test").Select(u => u.Id).SingleAsync());
        var cli = await ClienteAsync("Cliente Rentável");
        var receita = await CategoriaAsync(admin, "Consultoria", TipoFinanceiro.Entrada);
        var custo = await CategoriaAsync(admin, "Serviços terceirizados", TipoFinanceiro.Saida);
        var conta = await ContaAsync(admin, "Banco Rentabilidade");
        await admin.PostFormAsync("/Comissoes/SalvarRegra", "/Comissoes/Regra", new()
        {
            ["Id"] = "0", ["Nome"] = "Rentabilidade 10%", ["UsuarioId"] = adminId, ["Percentual"] = "10", ["ClienteId"] = cli.ToString(), ["DataInicio"] = "2025-01-01"
        });

        var r = (await CriarAsync(admin, "Entrada", "Projeto rentável", "1.000,00", receita, Dez, Jan, cli))!.Value;
        await CriarAsync(admin, "Saida", "Terceiro do projeto", "400,00", custo, Dez, Jan, cli);
        await CriarAsync(admin, "Entrada", "Parcela futura", "600,00", receita, Fev.AddMonths(2), Fev.AddMonths(2), cli); // fora do período
        await PagarAsync(admin, r, Jan15, conta, "1.000,00");
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/Rentabilidade?de=2025-12&ate=2026-02")).StatusCode);

        var svc = Servico<IndicadoresService>(out var e);
        Rentabilidade rent;
        using (e) rent = await svc.PorClienteAsync(Dez, Fev);
        var linha = rent.Linhas.Single(l => l.Id == cli);
        Assert.Equal((1000m, 400m, 100m), (linha.Receita, linha.Custos, linha.Comissoes));
        Assert.Equal(500m, linha.Resultado);
        Assert.Equal(50m, linha.Margem);
        Assert.Equal(1000m, linha.Recebido);
        Assert.Equal(600m, linha.EmAberto); // em aberto conta todos os períodos
    }

    [Fact]
    public async Task Telas_de_gestao_respeitam_as_permissoes_finas()
    {
        using (var escopo = app.Services.GetRequiredService<IServiceScopeFactory>().CriarEscopoSistema())
        {
            var um = escopo.ServiceProvider.GetRequiredService<UserManager<Usuario>>();
            if (await um.FindByEmailAsync("leitor-gestao@alpha.test") == null)
            {
                var u = new Usuario { UserName = "leitor-gestao@alpha.test", Email = "leitor-gestao@alpha.test", Nome = "Leitor gestão", AgenciaId = app.AgenciaAlpha,
                    Tipo = TipoUsuario.Equipe, EmailConfirmed = true, PermissoesFinanceiro = PermissoesFinanceiras.Visualizar };
                Assert.True((await um.CreateAsync(u, AppMultiTenant.Senha)).Succeeded);
                await um.AddToRoleAsync(u, "Equipe");
            }
        }
        var leitor = await app.LoginAsync("leitor-gestao@alpha.test");
        Assert.Equal(HttpStatusCode.OK, (await leitor.GetAsync("/Financeiro")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await leitor.GetAsync("/Orcamentos")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await leitor.GetAsync("/Comissoes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await leitor.GetAsync("/Comissoes/Regras")).StatusCode);
        Assert.True(Negado(await leitor.GetAsync("/Dre")));
        Assert.True(Negado(await leitor.GetAsync("/Rentabilidade")));
        Assert.True(Negado(await leitor.GetAsync("/Orcamentos/Form")));
        Assert.True(Negado(await leitor.GetAsync("/Comissoes/Regra")));

        var antes = await NoBanco(db => db.Orcamentos.CountAsync());
        Assert.True(Negado(await leitor.PostFormAsync("/Orcamentos/Salvar", "/Comissoes", new() { ["Id"] = "0", ["Nome"] = "Hack", ["DataInicio"] = "2026-01-01" })));
        Assert.Equal(antes, await NoBanco(db => db.Orcamentos.CountAsync()));
        Assert.True(Negado(await leitor.PostFormAsync("/Comissoes/Aprovar", "/Comissoes", new() { ["ids[0]"] = "1" })));
        Assert.True(Negado(await leitor.PostFormAsync("/Comissoes/Lancar", "/Comissoes", new() { ["ids[0]"] = "1", ["vencimento"] = "2026-01-01" })));
        Assert.True(Negado(await leitor.PostFormAsync("/Comissoes/SalvarRegra", "/Comissoes", new() { ["Id"] = "0", ["Nome"] = "Hack" })));

        // Quem não tem "Relatórios" não vê o atalho da DRE na visão geral nem no menu
        var html = await (await leitor.GetAsync("/Financeiro")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("href=\"/Dre", html);

        var cliente = await app.LoginAsync("clientea@alpha.test");
        Assert.True(Negado(await cliente.GetAsync("/Orcamentos")));
        Assert.True(Negado(await cliente.GetAsync("/Comissoes")));
    }
}
