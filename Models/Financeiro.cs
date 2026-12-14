namespace AgenciaOS.Models;

/// <summary>
/// Título financeiro (conta a pagar ou a receber).
/// Três datas com papéis distintos, que nunca se misturam nos relatórios:
/// <see cref="DataCompetencia"/> (período econômico, usado pela DRE),
/// <see cref="DataVencimento"/> (previsão de caixa) e
/// <see cref="DataPagamento"/> (realização: quando o dinheiro entrou ou saiu).
/// </summary>
public class Financeiro : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public string Descricao { get; set; } = "";
    /// <summary>Valor original do título.</summary>
    public decimal Valor { get; set; }
    public TipoFinanceiro Tipo { get; set; }
    /// <summary>Legado (antes do plano de categorias). Mantido para não perder a classificação antiga.</summary>
    public CategoriaFinanceiro Categoria { get; set; } = CategoriaFinanceiro.Outros;
    public DateTime DataVencimento { get; set; }
    public DateTime? DataPagamento { get; set; }
    public bool Pago { get; set; }
    public string? Observacoes { get; set; }
    public bool ContaFixa { get; set; }
    public bool Parcelado { get; set; }
    public int? NumeroParcelas { get; set; }
    public int? ParcelaAtual { get; set; }
    public Guid? GrupoParcelamentoId { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;

    public int? ClienteId { get; set; }
    public Cliente? Cliente { get; set; }

    public string? ResponsavelId { get; set; }
    public Usuario? Responsavel { get; set; }

    public string? CriadoPorId { get; set; }
    public Usuario? CriadoPor { get; set; }

    // ── Estrutura financeira (Etapa 2) ─────────────────────────────────
    public DateTime? DataEmissao { get; set; }
    /// <summary>Mês/dia a que a receita ou despesa pertence economicamente (regime de competência).</summary>
    public DateTime DataCompetencia { get; set; }
    public decimal Desconto { get; set; }
    public decimal Juros { get; set; }

    public int? CategoriaFinanceiraId { get; set; }
    public CategoriaFinanceira? CategoriaFinanceira { get; set; }
    public int? CentroCustoId { get; set; }
    public CentroCusto? CentroCusto { get; set; }
    public int? FornecedorId { get; set; }
    public Fornecedor? Fornecedor { get; set; }
    public int? ContratoId { get; set; }
    public Contrato? Contrato { get; set; }
    /// <summary>Conta bancária prevista (ou usada, quando pago).</summary>
    public int? ContaBancariaId { get; set; }
    public ContaBancaria? ContaBancaria { get; set; }
    public MeioPagamento? FormaPagamento { get; set; }
    public string? NumeroDocumento { get; set; }

    public bool Cancelado { get; set; }
    public DateTime? CanceladoEm { get; set; }
    public string? MotivoCancelamento { get; set; }
    public string? CanceladoPorId { get; set; }

    public DateTime AtualizadoEm { get; set; } = DateTime.UtcNow;
    /// <summary>Token de concorrência: duas gravações simultâneas no mesmo título não passam as duas.</summary>
    public Guid Versao { get; set; } = Guid.NewGuid();

    public ICollection<HistoricoFinanceiro> Historico { get; set; } = [];
    public ICollection<AnexoFinanceiro> Anexos { get; set; } = [];

    // ── Operação financeira (Etapa 3) ──────────────────────────────────
    /// <summary>
    /// Soma do principal abatido pelas liquidações não estornadas (mantida pelo serviço, na mesma transação).
    /// <see cref="Pago"/> e <see cref="DataPagamento"/> passam a ser consequência dela.
    /// </summary>
    public decimal ValorPago { get; set; }
    public ICollection<LiquidacaoFinanceira> Liquidacoes { get; set; } = [];
    /// <summary>Recorrência que gerou este título (null = lançamento avulso).</summary>
    public int? RecorrenciaId { get; set; }
    public RecorrenciaFinanceira? Recorrencia { get; set; }

    // ── Gestão (Etapa 4) ───────────────────────────────────────────────
    /// <summary>Projeto/campanha (orçamento) a que o título pertence: base do orçado x realizado e da rentabilidade.</summary>
    public int? OrcamentoId { get; set; }
    public Orcamento? Orcamento { get; set; }

    /// <summary>Valor a liquidar: original − desconto + juros.</summary>
    public decimal ValorTotal => Valor - Desconto + Juros;

    /// <summary>Quanto ainda falta pagar/receber.</summary>
    public decimal SaldoAberto => Cancelado ? 0 : Math.Max(0, ValorTotal - ValorPago);

    public bool Vencida => !Pago && !Cancelado && DataVencimento.Date < Services.Financeiro.DataFinanceira.Hoje;

    public StatusTitulo Status => Cancelado ? StatusTitulo.Cancelado
        : Pago ? StatusTitulo.Pago
        : Vencida ? StatusTitulo.Vencido
        : ValorPago > 0 ? StatusTitulo.ParcialmentePago
        : StatusTitulo.EmAberto;

    public string? DescricaoParcela => Parcelado && NumeroParcelas.HasValue && ParcelaAtual.HasValue
        ? $"{ParcelaAtual}/{NumeroParcelas}"
        : ContaFixa ? "Fixa" : null;
}

public enum TipoFinanceiro { Entrada, Saida }

/// <summary>Categorias antigas (enum fixo). As novas ficam em <see cref="CategoriaFinanceira"/>.</summary>
public enum CategoriaFinanceiro
{
    Mensalidade,
    Projeto,
    PagamentoExtra,
    Freelancer,
    Software,
    Anuncio,
    Fornecedor,
    Outros
}

/// <summary>Vencido tem prioridade sobre ParcialmentePago: um título parcialmente pago e vencido aparece como vencido.</summary>
public enum StatusTitulo { EmAberto, ParcialmentePago, Pago, Vencido, Cancelado }

public enum MeioPagamento { Pix, Boleto, Transferencia, CartaoCredito, CartaoDebito, Dinheiro, DebitoAutomatico, Cheque, Outro }

public static class TextosFinanceiro
{
    public static string Status(StatusTitulo s, TipoFinanceiro t) => s switch
    {
        StatusTitulo.EmAberto => "Em aberto",
        StatusTitulo.ParcialmentePago => t == TipoFinanceiro.Entrada ? "Parcialmente recebido" : "Parcialmente pago",
        StatusTitulo.Pago => t == TipoFinanceiro.Entrada ? "Recebido" : "Pago",
        StatusTitulo.Vencido => "Vencido",
        StatusTitulo.Cancelado => "Cancelado",
        _ => s.ToString()
    };

    public static string ClasseStatus(StatusTitulo s) => s switch
    {
        StatusTitulo.Pago => "bg-success",
        StatusTitulo.Vencido => "bg-danger",
        StatusTitulo.ParcialmentePago => "bg-info text-dark",
        StatusTitulo.Cancelado => "bg-secondary",
        _ => "bg-warning text-dark"
    };

    public static string Forma(MeioPagamento f) => f switch
    {
        MeioPagamento.Pix => "PIX",
        MeioPagamento.Boleto => "Boleto",
        MeioPagamento.Transferencia => "Transferência / TED",
        MeioPagamento.CartaoCredito => "Cartão de crédito",
        MeioPagamento.CartaoDebito => "Cartão de débito",
        MeioPagamento.Dinheiro => "Dinheiro",
        MeioPagamento.DebitoAutomatico => "Débito automático",
        MeioPagamento.Cheque => "Cheque",
        _ => "Outro"
    };

    public static string GrupoDre(GrupoDre g) => g switch
    {
        Models.GrupoDre.ReceitaBruta => "Receita bruta",
        Models.GrupoDre.Deducoes => "Deduções e impostos",
        Models.GrupoDre.CustoServicos => "Custos dos serviços prestados",
        Models.GrupoDre.DespesasOperacionais => "Despesas operacionais",
        Models.GrupoDre.DespesasAdministrativas => "Despesas administrativas",
        Models.GrupoDre.DespesasComerciais => "Despesas comerciais",
        Models.GrupoDre.ResultadoFinanceiro => "Resultado financeiro",
        _ => g.ToString()
    };

    public static string TipoConta(TipoContaBancaria t) => t switch
    {
        TipoContaBancaria.Corrente => "Conta corrente",
        TipoContaBancaria.Poupanca => "Poupança",
        TipoContaBancaria.Pagamento => "Conta de pagamento",
        TipoContaBancaria.Investimento => "Investimento",
        TipoContaBancaria.Caixa => "Caixa (dinheiro)",
        _ => "Outra"
    };
}
