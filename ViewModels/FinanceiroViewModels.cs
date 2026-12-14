using AgenciaOS.Models;

namespace AgenciaOS.ViewModels;

/// <summary>Formulário de título (conta a pagar/receber). Valores chegam como texto no padrão brasileiro.</summary>
public class LancamentoForm
{
    public int Id { get; set; }
    public Guid? Versao { get; set; }
    public TipoFinanceiro Tipo { get; set; }
    public string Descricao { get; set; } = "";
    public string? Valor { get; set; }
    public string? Desconto { get; set; }
    public string? Juros { get; set; }
    public DateTime? DataEmissao { get; set; }
    public DateTime? DataCompetencia { get; set; }
    public DateTime? DataVencimento { get; set; }
    public int? CategoriaFinanceiraId { get; set; }
    public int? CentroCustoId { get; set; }
    public int? ClienteId { get; set; }
    public int? FornecedorId { get; set; }
    public int? ContratoId { get; set; }
    public int? ContaBancariaId { get; set; }
    public MeioPagamento? FormaPagamento { get; set; }
    public string? NumeroDocumento { get; set; }
    public string? ResponsavelId { get; set; }
    public string? Observacoes { get; set; }
    /// <summary>Projeto/campanha (orçamento).</summary>
    public int? OrcamentoId { get; set; }

    /// <summary>normal | parcelado | recorrente ("fixo", nome antigo, vira recorrente). Só na criação.</summary>
    public string Modo { get; set; } = "normal";
    public int NumeroParcelas { get; set; } = 2;
    /// <summary>Recorrente: quantos lançamentos ao todo (0 = sem término).</summary>
    public int MesesFixa { get; set; } = 12;
    /// <summary>Recorrente: 1, 2, 3, 6 ou 12 meses.</summary>
    public int IntervaloMeses { get; set; } = 1;
    public bool SemTermino { get; set; }

    /// <summary>Já liquidado na criação (só lançamento único).</summary>
    public bool JaPago { get; set; }
    public DateTime? DataPagamento { get; set; }
}

public class FiltroTitulos
{
    public TipoFinanceiro Tipo { get; set; }
    public DateTime? De { get; set; }
    public DateTime? Ate { get; set; }
    /// <summary>vencimento | competencia | pagamento | emissao</summary>
    public string Base { get; set; } = "vencimento";
    /// <summary>ativos (padrão: tudo menos cancelados) | pendentes | aberto | parcial | vencido | pago | cancelado | todos</summary>
    public string Status { get; set; } = "ativos";
    public int? ClienteId { get; set; }
    public int? FornecedorId { get; set; }
    public int? CategoriaId { get; set; }
    public int? CentroCustoId { get; set; }
    public int? ContaBancariaId { get; set; }
    public int? OrcamentoId { get; set; }
    public string? Busca { get; set; }
    /// <summary>vencimento | competencia | valor | descricao | status (sufixo _desc inverte)</summary>
    public string Ordem { get; set; } = "vencimento";
    public int Pagina { get; set; } = 1;
    public int PorPagina { get; set; } = 25;
}

public record ResumoTitulos(decimal TotalAberto, decimal TotalVencido, int QtdVencidos, decimal TotalLiquidado, decimal TotalGeral, int Quantidade);

public record PaginaTitulos(List<Financeiro> Itens, int Total, int Pagina, int PorPagina, ResumoTitulos Resumo)
{
    public int TotalPaginas => Math.Max(1, (int)Math.Ceiling(Total / (double)PorPagina));
}

public record SaldoConta(ContaBancaria Conta, decimal Entradas, decimal Saidas)
{
    public decimal SaldoAtual => Conta.SaldoInicial + Entradas - Saidas;
}

public class RecorrenciaForm
{
    public int Id { get; set; }
    public TipoFinanceiro Tipo { get; set; }
    public string Descricao { get; set; } = "";
    public string? Valor { get; set; }
    public int IntervaloMeses { get; set; } = 1;
    public DateTime? InicioCompetencia { get; set; }
    public DateTime? FimCompetencia { get; set; }
    public int DiaVencimento { get; set; } = 10;
    public int MesesAposCompetencia { get; set; }
    public int? CategoriaFinanceiraId { get; set; }
    public int? CentroCustoId { get; set; }
    public int? ClienteId { get; set; }
    public int? FornecedorId { get; set; }
    public int? ContratoId { get; set; }
    public int? ContaBancariaId { get; set; }
    public MeioPagamento? FormaPagamento { get; set; }
    public string? ResponsavelId { get; set; }
    public string? Observacoes { get; set; }
}

public class FiltroFluxo
{
    public DateTime? De { get; set; }
    public DateTime? Ate { get; set; }
    /// <summary>dia | semana | mes</summary>
    public string Agrupamento { get; set; } = "mes";
    public int? ContaBancariaId { get; set; }
}

/// <summary>Um período do fluxo de caixa. SaldoRealizado é null para períodos que ainda não começaram.</summary>
public record LinhaFluxo(DateTime Inicio, DateTime Fim, string Rotulo,
    decimal EntradasRealizadas, decimal SaidasRealizadas, decimal EntradasPrevistas, decimal SaidasPrevistas,
    decimal? SaldoRealizado, decimal SaldoProjetado, bool Atual)
{
    public decimal ResultadoRealizado => EntradasRealizadas - SaidasRealizadas;
    public decimal ResultadoPrevisto => EntradasPrevistas - SaidasPrevistas;
}

public record FluxoCaixa(FiltroFluxo Filtro, List<LinhaFluxo> Linhas, decimal SaldoInicial, decimal SaldoHoje,
    decimal VencidosReceber, int QtdVencidosReceber, decimal VencidosPagar, int QtdVencidosPagar)
{
    public decimal TotalEntradasRealizadas => Linhas.Sum(l => l.EntradasRealizadas);
    public decimal TotalSaidasRealizadas => Linhas.Sum(l => l.SaidasRealizadas);
    public decimal TotalEntradasPrevistas => Linhas.Sum(l => l.EntradasPrevistas);
    public decimal TotalSaidasPrevistas => Linhas.Sum(l => l.SaidasPrevistas);
    public decimal SaldoFinalProjetado => Linhas.Count > 0 ? Linhas[^1].SaldoProjetado : SaldoHoje;
}

public record DetalheFluxo(DateTime De, DateTime Ate, List<MovimentacaoBancaria> Movimentacoes, List<Financeiro> Titulos,
    List<AgenciaOS.Services.Financeiro.RecorrenciaService.Projecao> Projecoes);

public record LinhaExtrato(MovimentacaoBancaria Movimentacao, decimal SaldoApos);

public record ExtratoConta(SaldoConta Saldo, DateTime De, DateTime Ate, decimal SaldoAnterior, decimal Entradas, decimal Saidas,
    List<LinhaExtrato> Linhas, int Pagina, int TotalPaginas, int Total)
{
    public decimal SaldoFinal => SaldoAnterior + Entradas - Saidas;
}

// ── Etapa 4: gestão ──────────────────────────────────────────────────

public class RegraComissaoForm
{
    public int Id { get; set; }
    public string Nome { get; set; } = "";
    public string? UsuarioId { get; set; }
    public string? Percentual { get; set; }
    public int? ClienteId { get; set; }
    public int? ContratoId { get; set; }
    public int? CategoriaFinanceiraId { get; set; }
    public int? OrcamentoId { get; set; }
    public DateTime? DataInicio { get; set; }
    public DateTime? DataFim { get; set; }
}

public class OrcamentoItemForm
{
    public TipoFinanceiro Tipo { get; set; }
    public int? CategoriaFinanceiraId { get; set; }
    public string? Descricao { get; set; }
    public string? Valor { get; set; }
}

public class OrcamentoForm
{
    public int Id { get; set; }
    public Guid? Versao { get; set; }
    public string Nome { get; set; } = "";
    public TipoOrcamento Tipo { get; set; } = TipoOrcamento.Projeto;
    public int? ClienteId { get; set; }
    public int? CentroCustoId { get; set; }
    public int? ContratoId { get; set; }
    public string? ResponsavelId { get; set; }
    public DateTime? DataInicio { get; set; }
    public DateTime? DataFim { get; set; }
    public string? Observacoes { get; set; }
    public List<OrcamentoItemForm> Itens { get; set; } = [];
}

/// <summary>Uma linha do orçado x realizado: categoria prevista no orçamento, ou lançada sem estar prevista.</summary>
public record LinhaOrcado(TipoFinanceiro Tipo, int? CategoriaId, string Categoria, string? Descricao, decimal Previsto, decimal Realizado, decimal Liquidado)
{
    public decimal Diferenca => Realizado - Previsto;
    public decimal? Percentual => Previsto > 0 ? Math.Round(Realizado / Previsto * 100, 1) : null;
    public bool NaoOrcado => Previsto == 0 && Realizado != 0;
}

public record OrcadoRealizado(Orcamento Orcamento, List<LinhaOrcado> Linhas, decimal Comissoes)
{
    public decimal ReceitaPrevista => Linhas.Where(l => l.Tipo == TipoFinanceiro.Entrada).Sum(l => l.Previsto);
    public decimal ReceitaRealizada => Linhas.Where(l => l.Tipo == TipoFinanceiro.Entrada).Sum(l => l.Realizado);
    public decimal CustoPrevisto => Linhas.Where(l => l.Tipo == TipoFinanceiro.Saida).Sum(l => l.Previsto);
    public decimal CustoRealizado => Linhas.Where(l => l.Tipo == TipoFinanceiro.Saida).Sum(l => l.Realizado);
    public decimal Recebido => Linhas.Where(l => l.Tipo == TipoFinanceiro.Entrada).Sum(l => l.Liquidado);
    public decimal Pago => Linhas.Where(l => l.Tipo == TipoFinanceiro.Saida).Sum(l => l.Liquidado);
    public decimal ResultadoPrevisto => ReceitaPrevista - CustoPrevisto;
    public decimal ResultadoRealizado => ReceitaRealizada - CustoRealizado - Comissoes;
    public decimal? Margem => ReceitaRealizada > 0 ? Math.Round(ResultadoRealizado / ReceitaRealizada * 100, 1) : null;
    public bool CustoEstourado => CustoPrevisto > 0 && CustoRealizado > CustoPrevisto;
}

public class FiltroDre
{
    public int Ano { get; set; }
    public int MesInicio { get; set; } = 1;
    public int MesFim { get; set; } = 12;
    /// <summary>competencia (padrão) | caixa</summary>
    public string Regime { get; set; } = "competencia";
    public int? CentroCustoId { get; set; }
    public int? ClienteId { get; set; }
    public int? OrcamentoId { get; set; }
}

public enum TipoLinhaDre { Grupo, Categoria, Subtotal, Percentual }

public record LinhaDre(TipoLinhaDre Tipo, string Rotulo, decimal[] Valores, GrupoDre? Grupo = null, int? CategoriaId = null,
    TipoFinanceiro? TipoTitulo = null, bool SemCategoria = false)
{
    public decimal Total => Tipo == TipoLinhaDre.Percentual ? 0 : Valores.Sum();
    /// <summary>Só para a linha de margem: percentual do período inteiro.</summary>
    public decimal? TotalPercentual { get; init; }
}

public class Dre
{
    public FiltroDre Filtro { get; init; } = new();
    public DateTime Inicio { get; init; }
    public List<DateTime> Meses { get; init; } = [];
    public List<LinhaDre> Linhas { get; init; } = [];
    public decimal[] Entradas { get; init; } = [];
    public decimal[] Saidas { get; init; } = [];
    public decimal[] ReceitaBruta { get; init; } = [];
    public decimal[] Resultado { get; init; } = [];
    public decimal TotalEntradas => Entradas.Sum();
    public decimal TotalSaidas => Saidas.Sum();
    public decimal TotalReceitaBruta => ReceitaBruta.Sum();
    public decimal TotalResultado => Resultado.Sum();
    public decimal? Margem => TotalReceitaBruta > 0 ? Math.Round(TotalResultado / TotalReceitaBruta * 100, 1) : null;
}

public record MesPainel(DateTime Mes, decimal ReceitasCompetencia, decimal DespesasCompetencia, decimal Recebido, decimal Pago)
{
    public decimal ResultadoCompetencia => ReceitasCompetencia - DespesasCompetencia;
}

public record FatiaPainel(string Rotulo, decimal Valor);

public class PainelFinanceiro
{
    public DateTime Mes { get; init; }
    public decimal ReceitasCompetencia { get; init; }
    public decimal DespesasCompetencia { get; init; }
    public decimal ResultadoCompetencia => ReceitasCompetencia - DespesasCompetencia;
    public decimal? MargemCompetencia { get; init; }
    public decimal Recebido { get; init; }
    public decimal Pago { get; init; }
    public decimal ResultadoCaixa => Recebido - Pago;
    public decimal AReceberMes { get; init; }
    public decimal APagarMes { get; init; }
    public decimal VencidoReceber { get; init; }
    public decimal VencidoPagar { get; init; }
    public int QtdVencidoReceber { get; init; }
    public int QtdVencidoPagar { get; init; }
    public decimal SaldoContas { get; init; }
    public List<SaldoConta> Saldos { get; init; } = [];
    public List<MesPainel> Serie { get; init; } = [];
    public List<FatiaPainel> DespesasPorGrupo { get; init; } = [];
    public List<FatiaPainel> TopClientes { get; init; } = [];
    public List<AgenciaOS.Models.Financeiro> ProximosVencimentos { get; init; } = [];
    public decimal ComissoesPendentes { get; init; }
    public decimal ComissoesAprovadas { get; init; }
    public int OrcamentosAtivos { get; init; }
    public List<OrcadoRealizado> OrcamentosEstourados { get; init; } = [];
}

public record LinhaRentabilidade(int? Id, string Nome, string? Detalhe, decimal Receita, decimal Custos, decimal Comissoes, decimal Recebido, decimal EmAberto,
    decimal? ReceitaPrevista = null, decimal? CustoPrevisto = null)
{
    public decimal Resultado => Receita - Custos - Comissoes;
    public decimal? Margem => Receita > 0 ? Math.Round(Resultado / Receita * 100, 1) : null;
}

public class Rentabilidade
{
    public string Visao { get; init; } = "clientes";
    public DateTime De { get; init; }
    public DateTime Ate { get; init; }
    public List<LinhaRentabilidade> Linhas { get; init; } = [];
    public decimal ReceitaSemCliente { get; init; }
    public decimal DespesaSemCliente { get; init; }
}
