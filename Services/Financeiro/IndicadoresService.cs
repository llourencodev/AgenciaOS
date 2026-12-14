using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Services.Financeiro;

/// <summary>
/// Indicadores gerenciais: DRE (competência ou caixa), visão geral e rentabilidade.
/// Tudo é somado no banco a partir dos títulos, liquidações e comissões; nada é digitado nem fixo.
/// Competência: títulos não cancelados pela DataCompetencia, valor = original − desconto + juros do título.
/// Caixa: principal de cada liquidação válida pela data em que o dinheiro entrou/saiu.
/// Nos dois regimes, juros e descontos dados na hora do pagamento entram no resultado financeiro pela data da liquidação.
/// </summary>
public class IndicadoresService(ApplicationDbContext db, CaixaService caixa, OrcamentoService orcamentos)
{
    public static readonly GrupoDre[] GruposDespesa =
        [GrupoDre.Deducoes, GrupoDre.CustoServicos, GrupoDre.DespesasOperacionais, GrupoDre.DespesasAdministrativas, GrupoDre.DespesasComerciais];

    // ── DRE ───────────────────────────────────────────────────────────

    public Task<Dre> DreAsync(FiltroDre f, CancellationToken ct = default)
    {
        var hoje = DataFinanceira.Hoje;
        if (f.Ano is < 2000 or > 2100) f.Ano = hoje.Year;
        f.MesInicio = Math.Clamp(f.MesInicio, 1, 12);
        f.MesFim = Math.Clamp(f.MesFim, f.MesInicio, 12);
        if (f.Regime != "caixa") f.Regime = "competencia";
        return DreAsync(DataFinanceira.InicioMes(f.Ano, f.MesInicio), f.MesFim - f.MesInicio + 1, f, ct);
    }

    private IQueryable<Models.Financeiro> Titulos(FiltroDre f)
    {
        var q = db.Financeiros.AsNoTracking().Where(t => !t.Cancelado);
        if (f.CentroCustoId is { } cc) q = q.Where(t => t.CentroCustoId == cc);
        if (f.ClienteId is { } cli) q = q.Where(t => t.ClienteId == cli);
        if (f.OrcamentoId is { } orc) q = q.Where(t => t.OrcamentoId == orc);
        return q;
    }

    private IQueryable<LiquidacaoFinanceira> Liquidacoes(FiltroDre f, DateTime inicio, DateTime fim)
    {
        var q = db.LiquidacoesFinanceiras.AsNoTracking().Where(l => !l.Estornada && l.Data >= inicio && l.Data < fim && !l.Financeiro!.Cancelado);
        if (f.CentroCustoId is { } cc) q = q.Where(l => l.Financeiro!.CentroCustoId == cc);
        if (f.ClienteId is { } cli) q = q.Where(l => l.Financeiro!.ClienteId == cli);
        if (f.OrcamentoId is { } orc) q = q.Where(l => l.Financeiro!.OrcamentoId == orc);
        return q;
    }

    private record Extra(TipoFinanceiro Tipo, int Ano, int Mes, decimal Juros, decimal Desconto);
    private record Valor(int? Categoria, TipoFinanceiro Tipo, int Ano, int Mes, decimal Total);

    public async Task<Dre> DreAsync(DateTime inicio, int nMeses, FiltroDre f, CancellationToken ct = default)
    {
        nMeses = Math.Clamp(nMeses, 1, 24);
        var fim = inicio.AddMonths(nMeses);
        var meses = Enumerable.Range(0, nMeses).Select(i => inicio.AddMonths(i)).ToList();
        int Indice(int ano, int mes) => (ano - inicio.Year) * 12 + mes - inicio.Month;

        List<Valor> valores;
        if (f.Regime == "caixa")
            valores = (await Liquidacoes(f, inicio, fim)
                .GroupBy(l => new { l.Financeiro!.CategoriaFinanceiraId, l.Financeiro.Tipo, l.Data.Year, l.Data.Month })
                .Select(g => new { g.Key.CategoriaFinanceiraId, g.Key.Tipo, g.Key.Year, g.Key.Month, Total = g.Sum(l => l.ValorPrincipal) })
                .ToListAsync(ct)).Select(x => new Valor(x.CategoriaFinanceiraId, x.Tipo, x.Year, x.Month, x.Total)).ToList();
        else
            valores = (await Titulos(f).Where(t => t.DataCompetencia >= inicio && t.DataCompetencia < fim)
                .GroupBy(t => new { t.CategoriaFinanceiraId, t.Tipo, t.DataCompetencia.Year, t.DataCompetencia.Month })
                .Select(g => new { g.Key.CategoriaFinanceiraId, g.Key.Tipo, g.Key.Year, g.Key.Month, Total = g.Sum(t => t.Valor - t.Desconto + t.Juros) })
                .ToListAsync(ct)).Select(x => new Valor(x.CategoriaFinanceiraId, x.Tipo, x.Year, x.Month, x.Total)).ToList();

        // Juros e descontos negociados no pagamento: resultado financeiro, pela data da liquidação
        var extras = await Liquidacoes(f, inicio, fim)
            .GroupBy(l => new { l.Financeiro!.Tipo, l.Data.Year, l.Data.Month })
            .Select(g => new { g.Key.Tipo, g.Key.Year, g.Key.Month, Juros = g.Sum(l => l.Juros), Desconto = g.Sum(l => l.Desconto) })
            .ToListAsync(ct);
        var ajustes = extras.Select(e => new Extra(e.Tipo, e.Year, e.Month, e.Juros, e.Desconto)).ToList();

        var categorias = await db.CategoriasFinanceiras.AsNoTracking().Include(c => c.CategoriaPai).ToDictionaryAsync(c => c.Id, ct);
        GrupoDre GrupoDe(int? cat, TipoFinanceiro tipo) => cat is { } id && categorias.TryGetValue(id, out var c) ? c.GrupoDre
            : tipo == TipoFinanceiro.Entrada ? GrupoDre.ReceitaBruta : GrupoDre.DespesasOperacionais;
        static decimal Sinal(TipoFinanceiro t, decimal v) => t == TipoFinanceiro.Entrada ? v : -v;

        var entradas = new decimal[nMeses];
        var saidas = new decimal[nMeses];
        foreach (var v in valores)
        {
            var i = Indice(v.Ano, v.Mes);
            if (v.Tipo == TipoFinanceiro.Entrada) entradas[i] += v.Total; else saidas[i] += v.Total;
        }

        var linhas = new List<LinhaDre>();
        var porGrupo = new Dictionary<GrupoDre, decimal[]>();
        foreach (var g in Enum.GetValues<GrupoDre>())
        {
            var totalGrupo = new decimal[nMeses];
            var filhas = new List<LinhaDre>();
            foreach (var cat in valores.Where(v => GrupoDe(v.Categoria, v.Tipo) == g).GroupBy(v => new { v.Categoria, v.Tipo }))
            {
                var arr = new decimal[nMeses];
                foreach (var v in cat) arr[Indice(v.Ano, v.Mes)] += Sinal(v.Tipo, v.Total);
                for (var i = 0; i < nMeses; i++) totalGrupo[i] += arr[i];
                var nome = cat.Key.Categoria is { } id && categorias.TryGetValue(id, out var c) ? c.NomeCompleto
                    : cat.Key.Tipo == TipoFinanceiro.Entrada ? "Receitas sem categoria" : "Despesas sem categoria";
                filhas.Add(new LinhaDre(TipoLinhaDre.Categoria, nome, arr, g, cat.Key.Categoria, cat.Key.Tipo, cat.Key.Categoria == null));
            }
            if (g == GrupoDre.ResultadoFinanceiro)
            {
                void Linha(string rotulo, TipoFinanceiro tipo, Func<Extra, decimal> campo, int sinal)
                {
                    var arr = new decimal[nMeses];
                    foreach (var e in ajustes.Where(e => e.Tipo == tipo)) arr[Indice(e.Ano, e.Mes)] += sinal * campo(e);
                    if (arr.All(x => x == 0)) return;
                    for (var i = 0; i < nMeses; i++)
                    {
                        totalGrupo[i] += arr[i];
                        // Juros/desconto do recebimento ajustam as entradas; os do pagamento, as saídas
                        if (tipo == TipoFinanceiro.Entrada) entradas[i] += arr[i]; else saidas[i] -= arr[i];
                    }
                    filhas.Add(new LinhaDre(TipoLinhaDre.Categoria, rotulo, arr, g));
                }
                Linha("Juros e multas recebidos", TipoFinanceiro.Entrada, e => e.Juros, 1);
                Linha("Descontos concedidos no recebimento", TipoFinanceiro.Entrada, e => e.Desconto, -1);
                Linha("Juros e multas pagos", TipoFinanceiro.Saida, e => e.Juros, -1);
                Linha("Descontos obtidos no pagamento", TipoFinanceiro.Saida, e => e.Desconto, 1);
            }
            porGrupo[g] = totalGrupo;
            linhas.Add(new LinhaDre(TipoLinhaDre.Grupo, TextosFinanceiro.GrupoDre(g), totalGrupo, g));
            linhas.AddRange(filhas.OrderByDescending(l => Math.Abs(l.Total)));

            decimal[] Soma(params GrupoDre[] gs) => Enumerable.Range(0, nMeses).Select(i => gs.Sum(x => porGrupo[x][i])).ToArray();
            switch (g)
            {
                case GrupoDre.Deducoes:
                    linhas.Add(new LinhaDre(TipoLinhaDre.Subtotal, "Receita líquida", Soma(GrupoDre.ReceitaBruta, GrupoDre.Deducoes)));
                    break;
                case GrupoDre.CustoServicos:
                    linhas.Add(new LinhaDre(TipoLinhaDre.Subtotal, "Lucro bruto", Soma(GrupoDre.ReceitaBruta, GrupoDre.Deducoes, GrupoDre.CustoServicos)));
                    break;
                case GrupoDre.DespesasComerciais:
                    linhas.Add(new LinhaDre(TipoLinhaDre.Subtotal, "Resultado operacional", Soma(GrupoDre.ReceitaBruta, GrupoDre.Deducoes, GrupoDre.CustoServicos,
                        GrupoDre.DespesasOperacionais, GrupoDre.DespesasAdministrativas, GrupoDre.DespesasComerciais)));
                    break;
            }
        }
        var resultado = Enumerable.Range(0, nMeses).Select(i => Enum.GetValues<GrupoDre>().Sum(x => porGrupo[x][i])).ToArray();
        var receitaBruta = porGrupo[GrupoDre.ReceitaBruta];
        linhas.Add(new LinhaDre(TipoLinhaDre.Subtotal, "Resultado líquido", resultado));
        var dre = new Dre
        {
            Filtro = f, Inicio = inicio, Meses = meses, Entradas = entradas, Saidas = saidas, ReceitaBruta = receitaBruta, Resultado = resultado
        };
        linhas.Add(new LinhaDre(TipoLinhaDre.Percentual, "Margem líquida",
            Enumerable.Range(0, nMeses).Select(i => receitaBruta[i] > 0 ? Math.Round(resultado[i] / receitaBruta[i] * 100, 1) : 0).ToArray())
            { TotalPercentual = dre.Margem });
        dre.Linhas.AddRange(linhas);
        return dre;
    }

    // ── Visão geral ───────────────────────────────────────────────────

    public async Task<PainelFinanceiro> PainelAsync(int ano, int mes, CancellationToken ct = default)
    {
        var hoje = DataFinanceira.Hoje;
        var inicioMes = DataFinanceira.InicioMes(ano, mes);
        var fimMes = inicioMes.AddMonths(1);
        var inicioSerie = inicioMes.AddMonths(-11);

        var dre = await DreAsync(inicioSerie, 12, new FiltroDre(), ct);
        const int ult = 11;

        var realizado = await db.LiquidacoesFinanceiras.AsNoTracking()
            .Where(l => !l.Estornada && l.Data >= inicioSerie && l.Data < fimMes)
            .GroupBy(l => new { l.Financeiro!.Tipo, l.Data.Year, l.Data.Month })
            .Select(g => new { g.Key.Tipo, g.Key.Year, g.Key.Month, Total = g.Sum(l => l.ValorPrincipal + l.Juros - l.Desconto) })
            .ToListAsync(ct);
        decimal Real(TipoFinanceiro t, DateTime m) => realizado.Where(r => r.Tipo == t && r.Year == m.Year && r.Month == m.Month).Sum(r => r.Total);
        var serie = dre.Meses.Select((m, i) => new MesPainel(m, dre.Entradas[i], dre.Saidas[i], Real(TipoFinanceiro.Entrada, m), Real(TipoFinanceiro.Saida, m))).ToList();

        var abertos = db.Financeiros.AsNoTracking().Where(f => !f.Cancelado && !f.Pago);
        var noMes = await abertos.Where(f => f.DataVencimento >= inicioMes && f.DataVencimento < fimMes)
            .GroupBy(f => f.Tipo).Select(g => new { Tipo = g.Key, Total = g.Sum(f => f.Valor - f.Desconto + f.Juros - f.ValorPago) }).ToListAsync(ct);
        var vencidos = await abertos.Where(f => f.DataVencimento < hoje)
            .GroupBy(f => f.Tipo).Select(g => new { Tipo = g.Key, Total = g.Sum(f => f.Valor - f.Desconto + f.Juros - f.ValorPago), Qtd = g.Count() }).ToListAsync(ct);

        // Despesas do mês por categoria (competência), maiores primeiro
        var despesas = dre.Linhas.Where(l => l.Tipo == TipoLinhaDre.Categoria && l.Valores[ult] < 0)
            .Select(l => new FatiaPainel(l.Rotulo, -l.Valores[ult])).OrderByDescending(x => x.Valor).ToList();
        if (despesas.Count > 6)
            despesas = [.. despesas.Take(5), new FatiaPainel("Outras", despesas.Skip(5).Sum(x => x.Valor))];

        var topClientes = await db.Financeiros.AsNoTracking()
            .Where(f => !f.Cancelado && f.Tipo == TipoFinanceiro.Entrada && f.ClienteId != null && f.DataCompetencia >= inicioMes && f.DataCompetencia < fimMes)
            .GroupBy(f => f.ClienteId)
            .Select(g => new { ClienteId = g.Key, Valor = g.Sum(f => f.Valor - f.Desconto + f.Juros) })
            .OrderByDescending(x => x.Valor).Take(5).ToListAsync(ct);
        var idsTop = topClientes.Select(t => t.ClienteId!.Value).ToList();
        var nomesTop = await db.Clientes.AsNoTracking().Where(c => idsTop.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.NomeEmpresa, ct);

        var proximos = await abertos.Where(f => f.DataVencimento >= hoje && f.DataVencimento <= hoje.AddDays(7))
            .Include(f => f.Cliente).Include(f => f.Fornecedor)
            .OrderBy(f => f.DataVencimento).ThenByDescending(f => f.Valor).Take(8).ToListAsync(ct);

        var comissoes = await db.Comissoes.AsNoTracking()
            .Where(c => c.Status == StatusComissao.Pendente || c.Status == StatusComissao.Aprovada)
            .GroupBy(c => c.Status).Select(g => new { Status = g.Key, Total = g.Sum(c => c.Valor) }).ToListAsync(ct);

        var ativos = await db.Orcamentos.AsNoTracking().Include(o => o.Itens).Include(o => o.Cliente)
            .Where(o => o.Status == StatusOrcamento.Aprovado || o.Status == StatusOrcamento.EmAndamento)
            .OrderBy(o => o.DataInicio).Take(200).ToListAsync(ct);
        var analise = await orcamentos.OrcadoRealizadoAsync(ativos, ct);

        var saldos = await caixa.SaldosAsync(incluirInativas: false, ct);
        return new PainelFinanceiro
        {
            Mes = inicioMes,
            ReceitasCompetencia = dre.Entradas[ult], DespesasCompetencia = dre.Saidas[ult],
            MargemCompetencia = dre.ReceitaBruta[ult] > 0 ? Math.Round(dre.Resultado[ult] / dre.ReceitaBruta[ult] * 100, 1) : null,
            Recebido = serie[ult].Recebido, Pago = serie[ult].Pago,
            AReceberMes = noMes.Where(x => x.Tipo == TipoFinanceiro.Entrada).Sum(x => x.Total),
            APagarMes = noMes.Where(x => x.Tipo == TipoFinanceiro.Saida).Sum(x => x.Total),
            VencidoReceber = vencidos.Where(x => x.Tipo == TipoFinanceiro.Entrada).Sum(x => x.Total),
            VencidoPagar = vencidos.Where(x => x.Tipo == TipoFinanceiro.Saida).Sum(x => x.Total),
            QtdVencidoReceber = vencidos.Where(x => x.Tipo == TipoFinanceiro.Entrada).Sum(x => x.Qtd),
            QtdVencidoPagar = vencidos.Where(x => x.Tipo == TipoFinanceiro.Saida).Sum(x => x.Qtd),
            Saldos = saldos, SaldoContas = saldos.Sum(s => s.SaldoAtual),
            Serie = serie, DespesasPorGrupo = despesas, TopClientes = topClientes.Select(t => new FatiaPainel(nomesTop.GetValueOrDefault(t.ClienteId!.Value, "Cliente"), t.Valor)).ToList(), ProximosVencimentos = proximos,
            ComissoesPendentes = comissoes.Where(c => c.Status == StatusComissao.Pendente).Sum(c => c.Total),
            ComissoesAprovadas = comissoes.Where(c => c.Status == StatusComissao.Aprovada).Sum(c => c.Total),
            OrcamentosAtivos = ativos.Count,
            OrcamentosEstourados = analise.Where(a => a.CustoEstourado).ToList()
        };
    }

    // ── Rentabilidade ─────────────────────────────────────────────────

    /// <summary>Por cliente, no período (competência). Comissões pela data do recebimento que as gerou.</summary>
    public async Task<Rentabilidade> PorClienteAsync(DateTime de, DateTime ate, CancellationToken ct = default)
    {
        var inicio = DataFinanceira.InicioMes(de.Year, de.Month);
        var fim = DataFinanceira.InicioMes(ate.Year, ate.Month).AddMonths(1);
        if (fim <= inicio) fim = inicio.AddMonths(1);

        var noPeriodo = db.Financeiros.AsNoTracking().Where(f => !f.Cancelado && f.DataCompetencia >= inicio && f.DataCompetencia < fim);
        var valores = await noPeriodo.GroupBy(f => new { f.ClienteId, f.Tipo })
            .Select(g => new { g.Key.ClienteId, g.Key.Tipo, Total = g.Sum(f => f.Valor - f.Desconto + f.Juros) }).ToListAsync(ct);
        var comissoes = await db.Comissoes.AsNoTracking()
            .Where(c => c.Status != StatusComissao.Cancelada && c.DataReferencia >= inicio && c.DataReferencia < fim && c.Financeiro!.ClienteId != null)
            .GroupBy(c => c.Financeiro!.ClienteId).Select(g => new { ClienteId = g.Key, Total = g.Sum(c => c.Valor) }).ToListAsync(ct);
        var recebido = await db.LiquidacoesFinanceiras.AsNoTracking()
            .Where(l => !l.Estornada && l.Data >= inicio && l.Data < fim && l.Financeiro!.Tipo == TipoFinanceiro.Entrada && l.Financeiro.ClienteId != null)
            .GroupBy(l => l.Financeiro!.ClienteId).Select(g => new { ClienteId = g.Key, Total = g.Sum(l => l.ValorPrincipal + l.Juros - l.Desconto) }).ToListAsync(ct);
        var aberto = await db.Financeiros.AsNoTracking()
            .Where(f => !f.Cancelado && !f.Pago && f.Tipo == TipoFinanceiro.Entrada && f.ClienteId != null)
            .GroupBy(f => f.ClienteId).Select(g => new { ClienteId = g.Key, Total = g.Sum(f => f.Valor - f.Desconto + f.Juros - f.ValorPago) }).ToListAsync(ct);

        var ids = valores.Where(v => v.ClienteId != null).Select(v => v.ClienteId!.Value)
            .Concat(comissoes.Select(c => c.ClienteId!.Value)).Concat(recebido.Select(r => r.ClienteId!.Value)).Distinct().ToList();
        var nomes = await db.Clientes.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.NomeEmpresa, ct);

        var linhas = ids.Select(id => new LinhaRentabilidade(id, nomes.GetValueOrDefault(id, $"Cliente {id}"), null,
                valores.Where(v => v.ClienteId == id && v.Tipo == TipoFinanceiro.Entrada).Sum(v => v.Total),
                valores.Where(v => v.ClienteId == id && v.Tipo == TipoFinanceiro.Saida).Sum(v => v.Total),
                comissoes.Where(c => c.ClienteId == id).Sum(c => c.Total),
                recebido.Where(r => r.ClienteId == id).Sum(r => r.Total),
                aberto.Where(a => a.ClienteId == id).Sum(a => a.Total)))
            .OrderByDescending(l => l.Resultado).ToList();

        return new Rentabilidade
        {
            Visao = "clientes", De = inicio, Ate = fim.AddDays(-1), Linhas = linhas,
            ReceitaSemCliente = valores.Where(v => v.ClienteId == null && v.Tipo == TipoFinanceiro.Entrada).Sum(v => v.Total),
            DespesaSemCliente = valores.Where(v => v.ClienteId == null && v.Tipo == TipoFinanceiro.Saida).Sum(v => v.Total)
        };
    }

    /// <summary>Por projeto/campanha: a vida inteira do orçamento (todos os títulos vinculados).</summary>
    public async Task<Rentabilidade> PorOrcamentoAsync(bool incluirCancelados, CancellationToken ct = default)
    {
        var q = db.Orcamentos.AsNoTracking().Include(o => o.Itens).Include(o => o.Cliente).AsQueryable();
        if (!incluirCancelados) q = q.Where(o => o.Status != StatusOrcamento.Cancelado);
        var lista = await q.OrderByDescending(o => o.DataInicio).Take(500).ToListAsync(ct);
        var analise = await orcamentos.OrcadoRealizadoAsync(lista, ct);
        var linhas = analise.Select(a => new LinhaRentabilidade(a.Orcamento.Id, a.Orcamento.Nome,
                $"{TextosGestao.Tipo(a.Orcamento.Tipo)}{(a.Orcamento.Cliente != null ? " · " + a.Orcamento.Cliente.NomeEmpresa : "")} · {TextosGestao.Status(a.Orcamento.Status)}",
                a.ReceitaRealizada, a.CustoRealizado, a.Comissoes, a.Recebido, Math.Max(0, a.ReceitaRealizada - a.Recebido),
                a.ReceitaPrevista, a.CustoPrevisto))
            .OrderByDescending(l => l.Resultado).ToList();
        return new Rentabilidade { Visao = "orcamentos", Linhas = linhas };
    }
}
