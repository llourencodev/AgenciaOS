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

    /// <summary>normal | parcelado | fixo (só na criação).</summary>
    public string Modo { get; set; } = "normal";
    public int NumeroParcelas { get; set; } = 2;
    public int MesesFixa { get; set; } = 12;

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
    /// <summary>ativos (padrão: tudo menos cancelados) | pendentes | aberto | vencido | pago | cancelado | todos</summary>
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
