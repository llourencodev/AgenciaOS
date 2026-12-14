using System.Net;
using System.Text.RegularExpressions;
using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using AgenciaOS.Services.Tenancy;
using AgenciaOS.ViewModels;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AgenciaOS.Tests;

/// <summary>Etapa 5: relatórios com exportação Excel/PDF e conferência de integridade.</summary>
[Collection("http")]
[Trait("Categoria", "Integracao")]
public class TestesFinanceiroRelatorios(AppMultiTenant app)
{
    private static readonly DateTime Mar = new(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Mar20 = new(2026, 3, 20, 0, 0, 0, DateTimeKind.Utc);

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


    private static async Task<XLWorkbook> PlanilhaAsync(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(ExportadorRelatorios.MimeExcel, r.Content.Headers.ContentType?.MediaType);
        Assert.EndsWith(".xlsx", r.Content.Headers.ContentDisposition?.FileName?.Trim('"') ?? "");
        return new XLWorkbook(new MemoryStream(await r.Content.ReadAsByteArrayAsync()));
    }

    /// <summary>Procura a linha de totais (primeira coluna começando com "Total") e devolve o valor da coluna pedida.</summary>
    private static decimal TotalDaColuna(IXLWorksheet ws, string titulo)
    {
        // Cabeçalho da tabela principal: a última linha só de textos que tem o título (vem depois dos resumos)
        var cabecalho = ws.RowsUsed().Last(r => r.CellsUsed().Any(c => c.GetString() == titulo) && r.CellsUsed().Count() >= 4
            && r.CellsUsed().All(c => c.DataType == XLDataType.Text));
        var col = cabecalho.CellsUsed().First(c => c.GetString() == titulo).Address.ColumnNumber;
        var total = ws.RowsUsed().Last(r => r.RowNumber() > cabecalho.RowNumber() && r.Cell(1).GetString().StartsWith("Total"));
        return total.Cell(col).GetValue<decimal>();
    }

    [Fact]
    public async Task Recebimentos_exportados_em_excel_e_pdf_batem_com_os_pagamentos()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cli = await ClienteAsync("Cliente Relatório");
        var receita = await CategoriaAsync(admin, "Consultoria", TipoFinanceiro.Entrada);
        var conta = await ContaAsync(admin, "Banco Relatório");

        var a = (await CriarAsync(admin, "Entrada", "Projeto março", "1.000,00", receita, Mar, Mar, cli))!.Value;
        var b = (await CriarAsync(admin, "Entrada", "Mensalidade março", "500,00", receita, Mar, Mar, cli))!.Value;
        Assert.Equal(HttpStatusCode.Redirect, (await PagarAsync(admin, a, Mar20, conta, "1.050,00", juros: "50,00")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await PagarAsync(admin, b, Mar20, conta, "200,00")).StatusCode);
        // Um estorno: aparece só com "mostrar estornados" e nunca entra nos totais
        var liq = await NoBanco(db => db.LiquidacoesFinanceiras.Where(l => l.FinanceiroId == b).Select(l => l.Id).SingleAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await admin.PostFormAsync($"/Financeiro/EstornarLiquidacao/{liq}", $"/Financeiro/Detalhes/{b}", new() { ["motivo"] = "teste" })).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await PagarAsync(admin, b, Mar20, conta, "300,00")).StatusCode);

        var url = $"/RelatoriosFinanceiros/Liquidacoes?De=2026-03-01&Ate=2026-03-31&ClienteId={cli}&IncluirEstornadas=true";
        var tela = WebUtility.HtmlDecode(await (await admin.GetAsync(url)).Content.ReadAsStringAsync());
        Assert.Contains("Projeto março", tela);
        Assert.Contains("Estornado", tela);

        using (var wb = await PlanilhaAsync(await admin.GetAsync(url + "&formato=xlsx")))
        {
            var ws = wb.Worksheets.First();
            Assert.Equal(1300m, TotalDaColuna(ws, "Principal"));
            Assert.Equal(50m, TotalDaColuna(ws, "Juros/multa"));
            Assert.Equal(1350m, TotalDaColuna(ws, "Valor movimentado"));
            Assert.Contains(ws.RowsUsed(), r => r.CellsUsed().Any(c => c.GetString().StartsWith("Estornado")));
        }

        var pdf = await admin.GetAsync(url + "&formato=pdf");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal(ExportadorRelatorios.MimePdf, pdf.Content.Headers.ContentType?.MediaType);
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));

        // Contas a receber exportadas com o filtro do cliente: valor, pago e em aberto
        using (var wb = await PlanilhaAsync(await admin.GetAsync($"/RelatoriosFinanceiros/Titulos?Tipo=Entrada&De=2026-03-01&Ate=2026-03-31&ClienteId={cli}&formato=xlsx")))
        {
            var ws = wb.Worksheets.First();
            Assert.Equal(1500m, TotalDaColuna(ws, "Valor total")); // juros do pagamento ficam na liquidação, não no título
            Assert.Equal(1300m, TotalDaColuna(ws, "Recebido"));
            Assert.Equal(200m, TotalDaColuna(ws, "Em aberto"));
        }

        // A exportação fica registrada na auditoria
        Assert.True(await NoBanco(db => db.RegistrosAuditoria.AnyAsync(r => r.Acao == "financeiro.relatorio.exportar")));
    }

    [Fact]
    public async Task Inadimplencia_separa_por_faixa_de_atraso()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var cli = await ClienteAsync("Cliente Atrasado");
        var receita = await CategoriaAsync(admin, "Consultoria", TipoFinanceiro.Entrada);
        var conta = await ContaAsync(admin, "Banco Atraso");
        var hoje = DataFinanceira.Hoje;

        await CriarAsync(admin, "Entrada", "Atraso 10", "100,00", receita, hoje.AddDays(-10), hoje.AddDays(-10), cli);
        await CriarAsync(admin, "Entrada", "Atraso 45", "200,00", receita, hoje.AddDays(-45), hoje.AddDays(-45), cli);
        var p = (await CriarAsync(admin, "Entrada", "Atraso 120 parcial", "1.000,00", receita, hoje.AddDays(-120), hoje.AddDays(-120), cli))!.Value;
        await CriarAsync(admin, "Entrada", "A vencer", "999,00", receita, hoje.AddDays(5), hoje.AddDays(5), cli);
        Assert.Equal(HttpStatusCode.Redirect, (await PagarAsync(admin, p, hoje, conta, "400,00")).StatusCode);

        var svc = Servico<RelatoriosFinanceirosService>(out var e);
        TabelaRelatorio t;
        using (e) t = await svc.InadimplenciaAsync(TipoFinanceiro.Entrada, cli, null);
        Assert.Equal(3, t.Linhas.Count);
        Assert.Equal(900m, (decimal)t.Totais![8]!); // 100 + 200 + 600 (o parcial conta só o que falta)
        var faixas = t.Resumos[0].Linhas.ToDictionary(l => (string)l.Valores[0]!, l => (decimal)l.Valores[2]!);
        Assert.Equal(100m, faixas["1 a 30 dias"]);
        Assert.Equal(200m, faixas["31 a 60 dias"]);
        Assert.Equal(0m, faixas["61 a 90 dias"]);
        Assert.Equal(600m, faixas["Mais de 90 dias"]);

        var tela = WebUtility.HtmlDecode(await (await admin.GetAsync($"/RelatoriosFinanceiros/Inadimplencia?clienteId={cli}&faixa=Mais de 90 dias")).Content.ReadAsStringAsync());
        Assert.Contains("Atraso 120 parcial", tela);
        Assert.DoesNotContain("Atraso 10<", tela);
    }

    [Fact]
    public async Task Telas_de_gestao_exportam_com_os_mesmos_numeros()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        foreach (var (url, titulo) in new[]
        {
            ("/RelatoriosFinanceiros/Dre?Ano=2026&MesInicio=1&MesFim=3", "DRE gerencial"),
            ("/RelatoriosFinanceiros/Fluxo?De=2026-01-01&Ate=2026-03-31", "Fluxo de caixa"),
            ("/RelatoriosFinanceiros/Rentabilidade?visao=clientes&de=2026-01-01&ate=2026-03-31", "Rentabilidade por cliente"),
            ("/RelatoriosFinanceiros/Rentabilidade?visao=orcamentos", "Rentabilidade por projeto e campanha"),
            ("/RelatoriosFinanceiros/Comissoes?status=todas", "Comissões"),
            ("/RelatoriosFinanceiros/Inadimplencia?tipo=Saida", "Contas a pagar vencidas"),
        })
        {
            using var wb = await PlanilhaAsync(await admin.GetAsync(url + (url.Contains('?') ? "&" : "?") + "formato=xlsx"));
            Assert.Contains(wb.Worksheets.First().CellsUsed(), c => c.GetString() == titulo);
            var pdf = await admin.GetAsync(url + "&formato=pdf");
            Assert.Equal(ExportadorRelatorios.MimePdf, pdf.Content.Headers.ContentType?.MediaType);
        }

        // DRE exportada = DRE do serviço (resultado líquido do período)
        var svc = Servico<IndicadoresService>(out var e);
        Dre dre;
        using (e) dre = await svc.DreAsync(new FiltroDre { Ano = 2026, MesInicio = 1, MesFim = 3 });
        using (var wb = await PlanilhaAsync(await admin.GetAsync("/RelatoriosFinanceiros/Dre?Ano=2026&MesInicio=1&MesFim=3&formato=xlsx")))
        {
            var ws = wb.Worksheets.First();
            var linha = ws.RowsUsed().Single(r => r.Cell(1).GetString() == "Resultado líquido");
            Assert.Equal(dre.TotalResultado, linha.Cell(5).GetValue<decimal>()); // Conta, jan, fev, mar, Total
        }

        // Extrato de uma conta
        var conta = await ContaAsync(admin, "Banco Extrato Export");
        var r = await admin.GetAsync($"/RelatoriosFinanceiros/Extrato?id={conta}&formato=xlsx");
        using (var wb = await PlanilhaAsync(r)) Assert.Contains(wb.Worksheets.First().CellsUsed(), c => c.GetString().StartsWith("Extrato"));

        // Sem formato, os atalhos levam para a tela correspondente
        var semFormato = await admin.GetAsync("/RelatoriosFinanceiros/Dre?Ano=2026");
        Assert.Equal(HttpStatusCode.Redirect, semFormato.StatusCode);
        Assert.Contains("/Dre", semFormato.Headers.Location!.OriginalString);

        foreach (var tela in new[] { "/RelatoriosFinanceiros", "/RelatoriosFinanceiros/Titulos?Tipo=Saida", "/RelatoriosFinanceiros/Liquidacoes",
                     "/RelatoriosFinanceiros/Inadimplencia", "/RelatoriosFinanceiros/Integridade", "/Dre", "/FluxoCaixa", "/Rentabilidade", "/Comissoes" })
        {
            var resp = await admin.GetAsync(tela);
            Assert.True(resp.StatusCode == HttpStatusCode.OK, $"{tela}: {resp.StatusCode}");
        }
        // Os botões de exportação aparecem para quem tem a permissão
        Assert.Contains("formato=xlsx", await (await admin.GetAsync("/Dre")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Sem_permissao_de_relatorios_nao_exporta()
    {
        using (var escopo = app.Services.GetRequiredService<IServiceScopeFactory>().CriarEscopoSistema())
        {
            var um = escopo.ServiceProvider.GetRequiredService<UserManager<Usuario>>();
            if (await um.FindByEmailAsync("leitor-rel@alpha.test") == null)
            {
                var u = new Usuario { UserName = "leitor-rel@alpha.test", Email = "leitor-rel@alpha.test", Nome = "Leitor relatórios", AgenciaId = app.AgenciaAlpha,
                    Tipo = TipoUsuario.Equipe, EmailConfirmed = true, PermissoesFinanceiro = PermissoesFinanceiras.Visualizar };
                Assert.True((await um.CreateAsync(u, AppMultiTenant.Senha)).Succeeded);
                await um.AddToRoleAsync(u, "Equipe");
            }
        }
        var leitor = await app.LoginAsync("leitor-rel@alpha.test");
        foreach (var url in new[] { "/RelatoriosFinanceiros", "/RelatoriosFinanceiros/Liquidacoes?formato=xlsx", "/RelatoriosFinanceiros/Titulos?Tipo=Entrada&formato=pdf",
                     "/RelatoriosFinanceiros/Comissoes?formato=xlsx", "/RelatoriosFinanceiros/Integridade" })
            Assert.True(Negado(await leitor.GetAsync(url)), url);
        // Na lista de contas (que ele pode ver) os botões de exportação não aparecem
        var lista = await (await leitor.GetAsync("/Financeiro/ContasReceber")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("formato=xlsx", lista);

        var cliente = await app.LoginAsync("clientea@alpha.test");
        Assert.True(Negado(await cliente.GetAsync("/RelatoriosFinanceiros/Liquidacoes?formato=xlsx")));
    }

    [Fact]
    public async Task Integridade_aponta_valor_pago_adulterado()
    {
        var admin = await app.LoginAsync("admin@alpha.test");
        var receita = await CategoriaAsync(admin, "Consultoria", TipoFinanceiro.Entrada);
        var conta = await ContaAsync(admin, "Banco Integridade");
        var id = (await CriarAsync(admin, "Entrada", "Título íntegro", "700,00", receita, Mar, Mar))!.Value;
        Assert.Equal(HttpStatusCode.Redirect, (await PagarAsync(admin, id, Mar20, conta, "300,00")).StatusCode);

        IntegridadeFinanceiraService.Resultado Verificar()
        {
            var svc = Servico<IntegridadeFinanceiraService>(out var e);
            using (e) return svc.VerificarAsync().GetAwaiter().GetResult();
        }
        bool Aponta(IntegridadeFinanceiraService.Resultado r, string verificacao) =>
            r.Verificacoes.Single(v => v.Nome == verificacao).Ocorrencias.Any(o => o.Id == id);

        var antes = Verificar();
        Assert.False(Aponta(antes, "Valor pago dos títulos"));
        Assert.False(Aponta(antes, "Pagamentos x extrato bancário"));

        // Alguém mexe direto no banco: valor pago e movimentação deixam de bater com o pagamento
        await NoBanco(db => db.Financeiros.Where(f => f.Id == id).ExecuteUpdateAsync(s => s.SetProperty(f => f.ValorPago, 700m).SetProperty(f => f.Pago, false)));
        await NoBanco(db => db.MovimentacoesBancarias.Where(m => m.Liquidacao!.FinanceiroId == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Valor, 1m)));

        var depois = Verificar();
        Assert.True(Aponta(depois, "Valor pago dos títulos"));
        Assert.True(Aponta(depois, "Situação de quitação"));
        Assert.True(Aponta(depois, "Pagamentos x extrato bancário"));
        Assert.False(depois.Ok);

        var tela = WebUtility.HtmlDecode(await (await admin.GetAsync("/RelatoriosFinanceiros/Integridade")).Content.ReadAsStringAsync());
        Assert.Contains("Título íntegro", tela);

        // Desfaz para não afetar os outros testes
        await NoBanco(db => db.Financeiros.Where(f => f.Id == id).ExecuteUpdateAsync(s => s.SetProperty(f => f.ValorPago, 300m)));
        await NoBanco(db => db.MovimentacoesBancarias.Where(m => m.Liquidacao!.FinanceiroId == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Valor, 300m)));
    }
}
