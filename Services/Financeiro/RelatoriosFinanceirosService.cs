using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Tenancy;
using AgenciaOS.ViewModels;
using Microsoft.EntityFrameworkCore;
using Titulo = AgenciaOS.Models.Financeiro;

namespace AgenciaOS.Services.Financeiro;

/// <summary>
/// Monta os relatórios financeiros como <see cref="TabelaRelatorio"/>, a mesma estrutura usada na tela,
/// no Excel e no PDF. Os números vêm dos mesmos serviços das telas (DRE, fluxo, rentabilidade, extrato),
/// então o arquivo exportado bate com o que o usuário vê.
/// </summary>
public class RelatoriosFinanceirosService(ApplicationDbContext db, ITenantContext tenant, FinanceiroService financeiro,
    CaixaService caixa, IndicadoresService indicadores)
{
    private static string D(DateTime d) => d.ToString("dd/MM/yyyy");
    private static string Periodo(DateTime? de, DateTime? ate) =>
        de == null && ate == null ? "Todo o período" : $"{(de is { } a ? D(a) : "início")} a {(ate is { } b ? D(b) : "hoje")}";
    private static string TipoTexto(TipoFinanceiro t) => t == TipoFinanceiro.Entrada ? "Receber" : "Pagar";

    public async Task<string> NomeAgenciaAsync(CancellationToken ct = default) =>
        await db.Agencias.AsNoTracking().Where(a => a.Id == tenant.AgenciaId)
            .Select(a => a.NomeFantasia ?? a.Nome).FirstOrDefaultAsync(ct) ?? "Agência";

    // ── Títulos (contas a pagar / receber) ────────────────────────────

    public async Task<TabelaRelatorio> TitulosAsync(FiltroTitulos f, CancellationToken ct = default)
    {
        var q = financeiro.AplicarFiltros(db.Financeiros.AsNoTracking(), f);
        var desc = f.Ordem.EndsWith("_desc");
        q = f.Ordem.Replace("_desc", "") switch
        {
            "competencia" => desc ? q.OrderByDescending(x => x.DataCompetencia) : q.OrderBy(x => x.DataCompetencia),
            "valor" => desc ? q.OrderByDescending(x => x.Valor - x.Desconto + x.Juros) : q.OrderBy(x => x.Valor - x.Desconto + x.Juros),
            "descricao" => desc ? q.OrderByDescending(x => x.Descricao) : q.OrderBy(x => x.Descricao),
            "pagamento" => desc ? q.OrderByDescending(x => x.DataPagamento) : q.OrderBy(x => x.DataPagamento),
            _ => desc ? q.OrderByDescending(x => x.DataVencimento) : q.OrderBy(x => x.DataVencimento)
        };
        var itens = await ((IOrderedQueryable<Titulo>)q).ThenBy(x => x.Id)
            .Include(x => x.Cliente).Include(x => x.Fornecedor)
            .Include(x => x.CategoriaFinanceira!).ThenInclude(c => c.CategoriaPai)
            .Include(x => x.CentroCusto).Include(x => x.Orcamento)
            .Take(ExportadorRelatorios.MaxLinhas + 1).ToListAsync(ct);
        var cortado = itens.Count > ExportadorRelatorios.MaxLinhas;
        if (cortado) itens.RemoveAt(itens.Count - 1);

        var t = new TabelaRelatorio
        {
            Titulo = f.Tipo == TipoFinanceiro.Entrada ? "Contas a receber" : "Contas a pagar",
            Subtitulo = $"Por data de {BaseTexto(f.Base)}: {Periodo(f.De, f.Ate)}",
            Filtros = await FiltrosTitulosAsync(f, ct),
            Paisagem = true,
            Colunas =
            [
                new("Vencimento", TipoColuna.Data), new("Competência", TipoColuna.Data), new("Descrição"),
                new(f.Tipo == TipoFinanceiro.Entrada ? "Cliente" : "Fornecedor / cliente"), new("Categoria"), new("Centro de custo"),
                new("Projeto / campanha"), new("Valor total", TipoColuna.Moeda, true), new(f.Tipo == TipoFinanceiro.Entrada ? "Recebido" : "Pago", TipoColuna.Moeda, true),
                new("Em aberto", TipoColuna.Moeda, true), new("Situação")
            ],
            Rodape = cortado ? $"Limite de {ExportadorRelatorios.MaxLinhas:N0} linhas atingido: refine os filtros para ver o restante." : null
        };
        foreach (var x in itens)
            t.Adicionar(x.DataVencimento, x.DataCompetencia,
                x.Descricao + (x.DescricaoParcela is { } p ? $" ({p})" : ""),
                x.Fornecedor?.Nome ?? x.Cliente?.NomeEmpresa, x.CategoriaFinanceira?.NomeCompleto, x.CentroCusto?.Nome, x.Orcamento?.Nome,
                x.Cancelado ? 0m : x.ValorTotal, x.Cancelado ? 0m : x.ValorPago, x.SaldoAberto,
                TextosFinanceiro.Status(x.Status, x.Tipo));
        return t.ComTotais($"Total ({itens.Count} títulos)");
    }

    private static string BaseTexto(string b) => b switch
    {
        "competencia" => "competência",
        "pagamento" => "pagamento",
        "emissao" => "emissão",
        _ => "vencimento"
    };

    private async Task<List<(string, string)>> FiltrosTitulosAsync(FiltroTitulos f, CancellationToken ct)
    {
        var l = new List<(string, string)>();
        if (f.Status != "ativos") l.Add(("Situação", f.Status switch
        {
            "pendentes" => "Pendentes", "aberto" => "Em aberto", "parcial" => "Parcial", "vencido" => "Vencidos",
            "pago" => f.Tipo == TipoFinanceiro.Entrada ? "Recebidos" : "Pagos", "cancelado" => "Cancelados", "todos" => "Todos", _ => f.Status
        }));
        if (f.ClienteId is { } c) l.Add(("Cliente", await db.Clientes.Where(x => x.Id == c).Select(x => x.NomeEmpresa).FirstOrDefaultAsync(ct) ?? "-"));
        if (f.FornecedorId is { } fo) l.Add(("Fornecedor", await db.Fornecedores.Where(x => x.Id == fo).Select(x => x.Nome).FirstOrDefaultAsync(ct) ?? "-"));
        if (f.CategoriaId is { } ca) l.Add(("Categoria", await db.CategoriasFinanceiras.Where(x => x.Id == ca).Select(x => x.Nome).FirstOrDefaultAsync(ct) ?? "-"));
        if (f.CentroCustoId is { } ce) l.Add(("Centro de custo", await db.CentrosCusto.Where(x => x.Id == ce).Select(x => x.Nome).FirstOrDefaultAsync(ct) ?? "-"));
        if (f.ContaBancariaId is { } co) l.Add(("Conta", await db.ContasBancarias.Where(x => x.Id == co).Select(x => x.Nome).FirstOrDefaultAsync(ct) ?? "-"));
        if (f.OrcamentoId is { } o) l.Add(("Projeto / campanha", await db.Orcamentos.Where(x => x.Id == o).Select(x => x.Nome).FirstOrDefaultAsync(ct) ?? "-"));
        if (!string.IsNullOrWhiteSpace(f.Busca)) l.Add(("Busca", f.Busca.Trim()));
        return l;
    }

    // ── Recebimentos e pagamentos (liquidações, regime de caixa) ──────

    public class FiltroLiquidacoes
    {
        public DateTime? De { get; set; }
        public DateTime? Ate { get; set; }
        public TipoFinanceiro? Tipo { get; set; }
        public int? ContaBancariaId { get; set; }
        public int? ClienteId { get; set; }
        public bool IncluirEstornadas { get; set; }
    }

    public async Task<TabelaRelatorio> LiquidacoesAsync(FiltroLiquidacoes f, CancellationToken ct = default)
    {
        var hoje = DataFinanceira.Hoje;
        var de = DataFinanceira.Dia(f.De ?? DataFinanceira.InicioMes(hoje.Year, hoje.Month));
        var ate = DataFinanceira.Dia(f.Ate ?? hoje);
        if (ate < de) (de, ate) = (ate, de);
        f.De = de; f.Ate = ate;
        var fim = ate.AddDays(1);

        var q = db.LiquidacoesFinanceiras.AsNoTracking().Where(l => l.Data >= de && l.Data < fim);
        if (!f.IncluirEstornadas) q = q.Where(l => !l.Estornada);
        if (f.Tipo is { } tp) q = q.Where(l => l.Financeiro!.Tipo == tp);
        if (f.ContaBancariaId is { } c) q = q.Where(l => l.ContaBancariaId == c);
        if (f.ClienteId is { } cl) q = q.Where(l => l.Financeiro!.ClienteId == cl);

        var lista = await q.OrderBy(l => l.Data).ThenBy(l => l.Id)
            .Include(l => l.ContaBancaria)
            .Include(l => l.Financeiro!).ThenInclude(x => x.Cliente)
            .Include(l => l.Financeiro!).ThenInclude(x => x.Fornecedor)
            .Include(l => l.Financeiro!).ThenInclude(x => x.CategoriaFinanceira)
            .Take(ExportadorRelatorios.MaxLinhas + 1).ToListAsync(ct);
        var cortado = lista.Count > ExportadorRelatorios.MaxLinhas;
        if (cortado) lista.RemoveAt(lista.Count - 1);

        var filtros = new List<(string, string)>();
        if (f.Tipo is { } t1) filtros.Add(("Tipo", t1 == TipoFinanceiro.Entrada ? "Recebimentos" : "Pagamentos"));
        if (f.ContaBancariaId is { } c1) filtros.Add(("Conta", await db.ContasBancarias.Where(x => x.Id == c1).Select(x => x.Nome).FirstOrDefaultAsync(ct) ?? "-"));
        if (f.ClienteId is { } cl1) filtros.Add(("Cliente", await db.Clientes.Where(x => x.Id == cl1).Select(x => x.NomeEmpresa).FirstOrDefaultAsync(ct) ?? "-"));
        if (f.IncluirEstornadas) filtros.Add(("Estornos", "incluídos na lista, fora dos totais"));

        var t = new TabelaRelatorio
        {
            Titulo = "Recebimentos e pagamentos",
            Subtitulo = $"Pela data do pagamento: {D(de)} a {D(ate)}",
            Filtros = filtros,
            Paisagem = true,
            Colunas =
            [
                new("Data", TipoColuna.Data), new("Tipo"), new("Descrição"), new("Cliente / fornecedor"), new("Categoria"),
                new("Conta"), new("Forma"), new("Principal", TipoColuna.Moeda, true), new("Juros/multa", TipoColuna.Moeda, true),
                new("Desconto", TipoColuna.Moeda, true), new("Valor movimentado", TipoColuna.Moeda, true), new("Situação")
            ],
            Rodape = cortado ? $"Limite de {ExportadorRelatorios.MaxLinhas:N0} linhas atingido: refine os filtros." : null
        };
        foreach (var l in lista)
        {
            var x = l.Financeiro!;
            t.Adicionar(l.Estornada ? EstiloLinha.Secundaria : EstiloLinha.Normal,
                l.Data, x.Tipo == TipoFinanceiro.Entrada ? "Recebimento" : "Pagamento", x.Descricao,
                x.Fornecedor?.Nome ?? x.Cliente?.NomeEmpresa, x.CategoriaFinanceira?.Nome, l.ContaBancaria?.Nome,
                l.FormaPagamento is { } fp ? TextosFinanceiro.Forma(fp) : null,
                l.ValorPrincipal, l.Juros, l.Desconto, l.ValorMovimentado,
                l.Estornada ? $"Estornado{(l.EstornadaEm is { } e ? " em " + D(e) : "")}" : "Válido");
        }
        // Somar recebimentos com pagamentos não faz sentido: com os dois tipos, os totais ficam no resumo
        var tiposPresentes = lista.Where(l => !l.Estornada).Select(l => l.Financeiro!.Tipo).Distinct().Count();
        if (tiposPresentes <= 1) t.ComTotais($"Total ({lista.Count(l => !l.Estornada)} válidos)");

        var validas = lista.Where(l => !l.Estornada).ToList();
        var resumo = new TabelaRelatorio
        {
            Titulo = "Resumo",
            Colunas = [new("Tipo"), new("Quantidade", TipoColuna.Numero), new("Principal", TipoColuna.Moeda), new("Juros/multa", TipoColuna.Moeda),
                new("Desconto", TipoColuna.Moeda), new("Valor movimentado", TipoColuna.Moeda)]
        };
        foreach (var tipo in new[] { TipoFinanceiro.Entrada, TipoFinanceiro.Saida })
        {
            var g = validas.Where(l => l.Financeiro!.Tipo == tipo).ToList();
            resumo.Adicionar(tipo == TipoFinanceiro.Entrada ? "Recebimentos" : "Pagamentos", g.Count,
                g.Sum(l => l.ValorPrincipal), g.Sum(l => l.Juros), g.Sum(l => l.Desconto), g.Sum(l => l.ValorMovimentado));
        }
        var ent = validas.Where(l => l.Financeiro!.Tipo == TipoFinanceiro.Entrada).Sum(l => l.ValorMovimentado);
        var sai = validas.Where(l => l.Financeiro!.Tipo == TipoFinanceiro.Saida).Sum(l => l.ValorMovimentado);
        resumo.Adicionar(EstiloLinha.Subtotal, "Saldo do período (recebido − pago)", null, null, null, null, ent - sai);
        t.Resumos.Add(resumo);
        return t;
    }

    // ── Inadimplência por faixa de atraso ─────────────────────────────

    public static readonly (int De, int Ate, string Nome)[] Faixas =
        [(1, 30, "1 a 30 dias"), (31, 60, "31 a 60 dias"), (61, 90, "61 a 90 dias"), (91, int.MaxValue, "Mais de 90 dias")];

    public static string Faixa(int dias) => Faixas.First(f => dias >= f.De && dias <= f.Ate).Nome;

    public async Task<TabelaRelatorio> InadimplenciaAsync(TipoFinanceiro tipo, int? clienteId, string? faixa, CancellationToken ct = default)
    {
        var hoje = DataFinanceira.Hoje;
        var q = db.Financeiros.AsNoTracking().Where(x => x.Tipo == tipo && !x.Cancelado && !x.Pago && x.DataVencimento < hoje);
        if (clienteId is { } c) q = q.Where(x => x.ClienteId == c);
        var lista = await q.OrderBy(x => x.DataVencimento).ThenBy(x => x.Id)
            .Include(x => x.Cliente).Include(x => x.Fornecedor).Include(x => x.CategoriaFinanceira)
            .Take(ExportadorRelatorios.MaxLinhas).ToListAsync(ct);

        var comDias = lista.Select(x => (Titulo: x, Dias: (hoje - x.DataVencimento.Date).Days))
            .Where(x => x.Dias >= 1 && x.Titulo.SaldoAberto > 0).ToList();
        var todas = comDias;
        if (!string.IsNullOrEmpty(faixa)) comDias = comDias.Where(x => Faixa(x.Dias) == faixa).ToList();

        var filtros = new List<(string, string)>();
        if (clienteId is { } c1) filtros.Add(("Cliente", await db.Clientes.Where(x => x.Id == c1).Select(x => x.NomeEmpresa).FirstOrDefaultAsync(ct) ?? "-"));
        if (!string.IsNullOrEmpty(faixa)) filtros.Add(("Faixa", faixa));

        var t = new TabelaRelatorio
        {
            Titulo = tipo == TipoFinanceiro.Entrada ? "Inadimplência: contas a receber vencidas" : "Contas a pagar vencidas",
            Subtitulo = $"Posição em {D(hoje)}, com os pagamentos parciais já descontados",
            Filtros = filtros,
            Paisagem = true,
            Colunas =
            [
                new("Vencimento", TipoColuna.Data), new("Dias em atraso", TipoColuna.Numero), new("Faixa"), new("Descrição"),
                new(tipo == TipoFinanceiro.Entrada ? "Cliente" : "Fornecedor / cliente"), new("Categoria"),
                new("Valor total", TipoColuna.Moeda, true), new(tipo == TipoFinanceiro.Entrada ? "Já recebido" : "Já pago", TipoColuna.Moeda, true),
                new("Em atraso", TipoColuna.Moeda, true)
            ]
        };
        foreach (var (x, dias) in comDias)
            t.Adicionar(x.DataVencimento, dias, Faixa(dias), x.Descricao, x.Fornecedor?.Nome ?? x.Cliente?.NomeEmpresa,
                x.CategoriaFinanceira?.Nome, x.ValorTotal, x.ValorPago, x.SaldoAberto);
        t.ComTotais($"Total ({comDias.Count} títulos)");

        // Resumo por faixa sempre sobre todo o atraso (o filtro de faixa só recorta a lista)
        var totalGeral = todas.Sum(x => x.Titulo.SaldoAberto);
        var resumo = new TabelaRelatorio
        {
            Titulo = "Resumo por faixa de atraso",
            Colunas = [new("Faixa"), new("Títulos", TipoColuna.Numero, true), new("Em atraso", TipoColuna.Moeda, true), new("% do total", TipoColuna.Percentual)]
        };
        foreach (var fx in Faixas)
        {
            var g = todas.Where(x => x.Dias >= fx.De && x.Dias <= fx.Ate).ToList();
            var v = g.Sum(x => x.Titulo.SaldoAberto);
            resumo.Adicionar(fx.Nome, g.Count, v, totalGeral > 0 ? Math.Round(v / totalGeral * 100, 1) : 0m);
        }
        resumo.ComTotais();
        if (resumo.Totais != null) resumo.Totais[3] = totalGeral > 0 ? 100m : 0m;
        t.Resumos.Add(resumo);

        if (tipo == TipoFinanceiro.Entrada)
        {
            var porCliente = new TabelaRelatorio
            {
                Titulo = "Maiores devedores",
                Colunas = [new("Cliente"), new("Títulos", TipoColuna.Numero), new("Maior atraso (dias)", TipoColuna.Numero), new("Em atraso", TipoColuna.Moeda)]
            };
            foreach (var g in todas.GroupBy(x => x.Titulo.Cliente?.NomeEmpresa ?? "Sem cliente")
                         .Select(g => (Nome: g.Key, Qtd: g.Count(), Dias: g.Max(x => x.Dias), Valor: g.Sum(x => x.Titulo.SaldoAberto)))
                         .OrderByDescending(g => g.Valor).Take(10))
                porCliente.Adicionar(g.Nome, g.Qtd, g.Dias, g.Valor);
            t.Resumos.Add(porCliente);
        }
        return t;
    }

    // ── DRE ───────────────────────────────────────────────────────────

    public async Task<TabelaRelatorio> DreAsync(FiltroDre f, CancellationToken ct = default)
    {
        var dre = await indicadores.DreAsync(f, ct);
        var meses = dre.Meses;
        var filtros = new List<(string, string)> { ("Regime", f.Regime == "caixa" ? "Caixa (data do pagamento)" : "Competência") };
        if (f.ClienteId is { } c) filtros.Add(("Cliente", await db.Clientes.Where(x => x.Id == c).Select(x => x.NomeEmpresa).FirstOrDefaultAsync(ct) ?? "-"));
        if (f.CentroCustoId is { } ce) filtros.Add(("Centro de custo", await db.CentrosCusto.Where(x => x.Id == ce).Select(x => x.Nome).FirstOrDefaultAsync(ct) ?? "-"));
        if (f.OrcamentoId is { } o) filtros.Add(("Projeto / campanha", await db.Orcamentos.Where(x => x.Id == o).Select(x => x.Nome).FirstOrDefaultAsync(ct) ?? "-"));

        var colunas = new List<ColunaRelatorio> { new("Conta") };
        colunas.AddRange(meses.Select(m => new ColunaRelatorio(m.ToString("MMM/yy", DataFinanceira.PtBr), TipoColuna.Moeda)));
        colunas.Add(new("Total", TipoColuna.Moeda));
        colunas.Add(new("% receita bruta", TipoColuna.Percentual));

        var t = new TabelaRelatorio
        {
            Titulo = "DRE gerencial",
            Subtitulo = meses.Count > 0 ? $"{meses[0]:MM/yyyy} a {meses[^1]:MM/yyyy}" : null,
            Filtros = filtros,
            Paisagem = true,
            Colunas = colunas,
            Rodape = "Valores negativos reduzem o resultado. Receitas e despesas canceladas não entram."
        };
        foreach (var l in dre.Linhas)
        {
            var valores = new List<object?> { l.Rotulo };
            if (l.Tipo == TipoLinhaDre.Percentual)
            {
                valores.AddRange(l.Valores.Select(v => (object?)v));
                valores.Add(l.TotalPercentual);
                valores.Add(null);
                // A linha de margem é toda em %: marca as colunas como texto formatado
                for (var i = 1; i < valores.Count - 1; i++)
                    valores[i] = valores[i] is decimal d ? d.ToString("0.0", DataFinanceira.PtBr) + "%" : "–";
                t.Adicionar(EstiloLinha.Subtotal, valores.ToArray());
                continue;
            }
            valores.AddRange(l.Valores.Select(v => (object?)v));
            valores.Add(l.Total);
            valores.Add(dre.TotalReceitaBruta != 0 ? Math.Round(l.Total / dre.TotalReceitaBruta * 100, 1) : null);
            t.Adicionar(l.Tipo switch
            {
                TipoLinhaDre.Grupo => EstiloLinha.Grupo,
                TipoLinhaDre.Subtotal => EstiloLinha.Subtotal,
                _ => EstiloLinha.Normal
            }, valores.ToArray());
        }
        return t;
    }

    // ── Fluxo de caixa ────────────────────────────────────────────────

    public async Task<TabelaRelatorio> FluxoAsync(FiltroFluxo f, CancellationToken ct = default)
    {
        var fluxo = await caixa.FluxoAsync(f, ct);
        var filtros = new List<(string, string)> { ("Agrupamento", f.Agrupamento switch { "dia" => "Dia", "semana" => "Semana", _ => "Mês" }) };
        if (f.ContaBancariaId is { } c) filtros.Add(("Conta", await db.ContasBancarias.Where(x => x.Id == c).Select(x => x.Nome).FirstOrDefaultAsync(ct) ?? "-"));
        var t = new TabelaRelatorio
        {
            Titulo = "Fluxo de caixa",
            Subtitulo = $"{Periodo(fluxo.Filtro.De, fluxo.Filtro.Ate)} · saldo inicial {Dinheiro.Formatar(fluxo.SaldoInicial)}",
            Filtros = filtros,
            Paisagem = true,
            Colunas =
            [
                new("Período"), new("Entradas realizadas", TipoColuna.Moeda, true), new("Saídas realizadas", TipoColuna.Moeda, true),
                new("Entradas previstas", TipoColuna.Moeda, true), new("Saídas previstas", TipoColuna.Moeda, true),
                new("Resultado realizado", TipoColuna.Moeda, true), new("Resultado previsto", TipoColuna.Moeda, true),
                new("Saldo realizado", TipoColuna.Moeda), new("Saldo projetado", TipoColuna.Moeda)
            ],
            Rodape = $"Vencidos fora do período: a receber {Dinheiro.Formatar(fluxo.VencidosReceber)} ({fluxo.QtdVencidosReceber}), " +
                     $"a pagar {Dinheiro.Formatar(fluxo.VencidosPagar)} ({fluxo.QtdVencidosPagar})."
        };
        foreach (var l in fluxo.Linhas)
            t.Adicionar(l.Atual ? EstiloLinha.Grupo : EstiloLinha.Normal, l.Rotulo, l.EntradasRealizadas, l.SaidasRealizadas, l.EntradasPrevistas,
                l.SaidasPrevistas, l.ResultadoRealizado, l.ResultadoPrevisto, l.SaldoRealizado, l.SaldoProjetado);
        // A linha do período atual usa o estilo Grupo só para destaque; entra nos totais
        var tot = new object?[t.Colunas.Count];
        tot[0] = "Total";
        tot[1] = fluxo.TotalEntradasRealizadas; tot[2] = fluxo.TotalSaidasRealizadas;
        tot[3] = fluxo.TotalEntradasPrevistas; tot[4] = fluxo.TotalSaidasPrevistas;
        tot[5] = fluxo.TotalEntradasRealizadas - fluxo.TotalSaidasRealizadas;
        tot[6] = fluxo.TotalEntradasPrevistas - fluxo.TotalSaidasPrevistas;
        tot[8] = fluxo.SaldoFinalProjetado;
        t.Totais = tot;
        return t;
    }

    // ── Rentabilidade ─────────────────────────────────────────────────

    public async Task<TabelaRelatorio> RentabilidadeAsync(string visao, DateTime? de, DateTime? ate, bool cancelados, CancellationToken ct = default)
    {
        Rentabilidade r;
        if (visao == "orcamentos") r = await indicadores.PorOrcamentoAsync(cancelados, ct);
        else
        {
            var hoje = DataFinanceira.Hoje;
            var inicio = de ?? DataFinanceira.InicioMes(hoje.Year, 1);
            var fim = ate ?? hoje;
            if (fim < inicio) (inicio, fim) = (fim, inicio);
            if ((fim.Year - inicio.Year) * 12 + fim.Month - inicio.Month > 35) inicio = DataFinanceira.InicioMes(fim.Year, fim.Month).AddMonths(-35);
            r = await indicadores.PorClienteAsync(inicio, fim, ct);
        }
        var porOrc = r.Visao == "orcamentos";
        var colunas = new List<ColunaRelatorio> { new(porOrc ? "Projeto / campanha" : "Cliente") };
        if (porOrc) colunas.Add(new("Detalhes"));
        if (porOrc) colunas.Add(new("Receita prevista", TipoColuna.Moeda, true));
        colunas.AddRange([new("Receita", TipoColuna.Moeda, true)]);
        if (porOrc) colunas.Add(new("Custo previsto", TipoColuna.Moeda, true));
        colunas.AddRange([new("Custos", TipoColuna.Moeda, true), new("Comissões", TipoColuna.Moeda, true), new("Resultado", TipoColuna.Moeda, true),
            new("Margem", TipoColuna.Percentual), new("Recebido", TipoColuna.Moeda, true), new("A receber", TipoColuna.Moeda, true)]);

        var t = new TabelaRelatorio
        {
            Titulo = porOrc ? "Rentabilidade por projeto e campanha" : "Rentabilidade por cliente",
            Subtitulo = porOrc ? "Todos os lançamentos vinculados a cada projeto/campanha" : $"Por competência: {D(r.De)} a {D(r.Ate)}",
            Filtros = porOrc && cancelados ? [("Cancelados", "incluídos")] : [],
            Paisagem = true,
            Colunas = colunas,
            Rodape = !porOrc && (r.ReceitaSemCliente != 0 || r.DespesaSemCliente != 0)
                ? $"Fora da tabela, sem cliente: receitas {Dinheiro.Formatar(r.ReceitaSemCliente)}, despesas {Dinheiro.Formatar(r.DespesaSemCliente)}."
                : null
        };
        foreach (var l in r.Linhas)
        {
            var v = new List<object?> { l.Nome };
            if (porOrc) { v.Add(l.Detalhe); v.Add(l.ReceitaPrevista); }
            v.Add(l.Receita);
            if (porOrc) v.Add(l.CustoPrevisto);
            v.AddRange([l.Custos, l.Comissoes, l.Resultado, l.Margem, l.Recebido, l.EmAberto]);
            t.Adicionar(v.ToArray());
        }
        t.ComTotais();
        var iRec = colunas.FindIndex(c => c.Titulo == "Receita");
        var iRes = colunas.FindIndex(c => c.Titulo == "Resultado");
        var iMar = colunas.FindIndex(c => c.Titulo == "Margem");
        if (t.Totais != null && t.Totais[iRec] is decimal rec && rec > 0 && t.Totais[iRes] is decimal res)
            t.Totais[iMar] = Math.Round(res / rec * 100, 1);
        return t;
    }

    // ── Comissões ─────────────────────────────────────────────────────

    public async Task<TabelaRelatorio> ComissoesAsync(string status, string? usuarioId, DateTime? de, DateTime? ate, CancellationToken ct = default)
    {
        var q = db.Comissoes.AsNoTracking().AsQueryable();
        q = status switch
        {
            "todas" => q,
            "abertas" => q.Where(c => c.Status == StatusComissao.Pendente || c.Status == StatusComissao.Aprovada),
            _ when Enum.TryParse<StatusComissao>(status, out var st) => q.Where(c => c.Status == st),
            _ => q
        };
        if (!string.IsNullOrEmpty(usuarioId)) q = q.Where(c => c.UsuarioId == usuarioId);
        if (de is { } d) { var x = DataFinanceira.Dia(d); q = q.Where(c => c.DataReferencia >= x); }
        if (ate is { } a) { var x = DataFinanceira.Dia(a).AddDays(1); q = q.Where(c => c.DataReferencia < x); }
        var lista = await q.OrderBy(c => c.DataReferencia).ThenBy(c => c.Id)
            .Include(c => c.Usuario).Include(c => c.Regra).Include(c => c.Financeiro!).ThenInclude(f => f.Cliente)
            .Take(ExportadorRelatorios.MaxLinhas).ToListAsync(ct);

        var filtros = new List<(string, string)> { ("Situação", status switch
        {
            "abertas" => "Pendentes e aprovadas", "todas" => "Todas",
            _ when Enum.TryParse<StatusComissao>(status, out var st) => TextosGestao.Status(st), _ => status
        }) };
        if (lista.FirstOrDefault(c => c.UsuarioId == usuarioId)?.Usuario is { } u) filtros.Add(("Colaborador", u.NomeCompleto));

        var t = new TabelaRelatorio
        {
            Titulo = "Comissões",
            Subtitulo = $"Pela data do recebimento: {Periodo(de, ate)}",
            Filtros = filtros,
            Paisagem = true,
            Colunas =
            [
                new("Recebimento", TipoColuna.Data), new("Colaborador"), new("Regra"), new("Título recebido"), new("Cliente"),
                new("Base", TipoColuna.Moeda), new("%", TipoColuna.Percentual), new("Comissão", TipoColuna.Moeda, true), new("Situação")
            ]
        };
        foreach (var c in lista)
            t.Adicionar(c.Status == StatusComissao.Cancelada ? EstiloLinha.Secundaria : EstiloLinha.Normal,
                c.DataReferencia, c.Usuario?.NomeCompleto, c.Regra?.Nome, (c.Ajuste ? "Ajuste de estorno: " : "") + c.Financeiro?.Descricao,
                c.Financeiro?.Cliente?.NomeEmpresa, c.ValorBase, c.Percentual, c.Valor, TextosGestao.Status(c.Status));
        t.ComTotais($"Total ({lista.Count(c => c.Status != StatusComissao.Cancelada)} válidas)");

        var resumo = new TabelaRelatorio
        {
            Titulo = "Por colaborador",
            Colunas = [new("Colaborador"), new("Pendente", TipoColuna.Moeda, true), new("Aprovada", TipoColuna.Moeda, true),
                new("Lançada para pagamento", TipoColuna.Moeda, true), new("Total", TipoColuna.Moeda, true)]
        };
        foreach (var g in lista.Where(c => c.Status != StatusComissao.Cancelada).GroupBy(c => c.Usuario?.NomeCompleto ?? "-").OrderBy(g => g.Key))
            resumo.Adicionar(g.Key, g.Where(c => c.Status == StatusComissao.Pendente).Sum(c => c.Valor),
                g.Where(c => c.Status == StatusComissao.Aprovada).Sum(c => c.Valor),
                g.Where(c => c.Status == StatusComissao.Lancada).Sum(c => c.Valor), g.Sum(c => c.Valor));
        resumo.ComTotais();
        t.Resumos.Add(resumo);
        return t;
    }

    // ── Extrato de conta ──────────────────────────────────────────────

    public async Task<TabelaRelatorio?> ExtratoAsync(int contaId, DateTime? de, DateTime? ate, CancellationToken ct = default)
    {
        var e = await caixa.ExtratoAsync(contaId, de, ate, 1, ct, ExportadorRelatorios.MaxLinhas);
        if (e == null) return null;
        var t = new TabelaRelatorio
        {
            Titulo = $"Extrato {e.Saldo.Conta.Nome}",
            Subtitulo = $"{D(e.De)} a {D(e.Ate)} · saldo anterior {Dinheiro.Formatar(e.SaldoAnterior)}",
            Colunas = [new("Data", TipoColuna.Data), new("Descrição"), new("Origem"), new("Entrada", TipoColuna.Moeda, true),
                new("Saída", TipoColuna.Moeda, true), new("Saldo", TipoColuna.Moeda)],
            Rodape = e.TotalPaginas > 1 ? $"Limite de {ExportadorRelatorios.MaxLinhas:N0} lançamentos atingido: reduza o período." : null
        };
        // O extrato da tela vem do mais recente para o mais antigo; no arquivo, ordem cronológica
        foreach (var l in Enumerable.Reverse(e.Linhas))
        {
            var m = l.Movimentacao;
            t.Adicionar(m.Data, m.Descricao, m.Origem switch
            {
                OrigemMovimentacao.Liquidacao => "Pagamento/recebimento",
                OrigemMovimentacao.EstornoLiquidacao => "Estorno",
                OrigemMovimentacao.Transferencia => "Transferência",
                _ => "Estorno de transferência"
            }, m.Tipo == TipoFinanceiro.Entrada ? m.Valor : null, m.Tipo == TipoFinanceiro.Saida ? m.Valor : null, l.SaldoApos);
        }
        var tot = new object?[6];
        tot[0] = "Total do período"; tot[3] = e.Entradas; tot[4] = e.Saidas; tot[5] = e.SaldoFinal;
        t.Totais = tot;
        return t;
    }
}
