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
