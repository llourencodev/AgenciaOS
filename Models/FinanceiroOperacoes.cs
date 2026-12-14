namespace AgenciaOS.Models;

/// <summary>
/// Liquidação (pagamento ou recebimento, total ou parcial) de um título.
/// É a realização: a data dela é a data em que o dinheiro entrou ou saiu.
/// Nunca é apagada: um estorno marca a liquidação e gera a movimentação inversa.
/// </summary>
public class LiquidacaoFinanceira : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public int FinanceiroId { get; set; }
    public Financeiro? Financeiro { get; set; }
    /// <summary>Data da realização (dia, sem hora).</summary>
    public DateTime Data { get; set; }
    /// <summary>Quanto esta liquidação abate do saldo em aberto do título.</summary>
    public decimal ValorPrincipal { get; set; }
    /// <summary>Juros/multa cobrados nesta liquidação (somam ao valor movimentado).</summary>
    public decimal Juros { get; set; }
    /// <summary>Desconto concedido nesta liquidação (abate o saldo sem movimentar dinheiro).</summary>
    public decimal Desconto { get; set; }
    public int ContaBancariaId { get; set; }
    public ContaBancaria? ContaBancaria { get; set; }
    public MeioPagamento? FormaPagamento { get; set; }
    public string? Observacao { get; set; }
    /// <summary>Gerada pelo formulário: o mesmo envio repetido (duplo clique, reenvio) não liquida duas vezes.</summary>
    public string ChaveIdempotencia { get; set; } = "";
    public bool Estornada { get; set; }
    public DateTime? EstornadaEm { get; set; }
    public string? MotivoEstorno { get; set; }
    public string? EstornadaPorId { get; set; }
    public string? CriadoPorId { get; set; }
    public string? CriadoPorNome { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;

    /// <summary>Dinheiro que efetivamente entrou ou saiu da conta.</summary>
    public decimal ValorMovimentado => ValorPrincipal + Juros - Desconto;
}

public enum OrigemMovimentacao { Liquidacao, EstornoLiquidacao, Transferencia, EstornoTransferencia }

/// <summary>
/// Razão de caixa: cada entrada ou saída de dinheiro numa conta bancária.
/// O saldo da conta é o saldo inicial mais a soma das movimentações. Nunca é editada nem apagada.
/// </summary>
public class MovimentacaoBancaria : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public int ContaBancariaId { get; set; }
    public ContaBancaria? ContaBancaria { get; set; }
    public DateTime Data { get; set; }
    /// <summary>Entrada soma ao saldo; Saida subtrai.</summary>
    public TipoFinanceiro Tipo { get; set; }
    /// <summary>Sempre positivo; o sentido vem de <see cref="Tipo"/>.</summary>
    public decimal Valor { get; set; }
    public OrigemMovimentacao Origem { get; set; }
    public string Descricao { get; set; } = "";
    public int? LiquidacaoId { get; set; }
    public LiquidacaoFinanceira? Liquidacao { get; set; }
    public int? TransferenciaId { get; set; }
    public TransferenciaBancaria? Transferencia { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;

    public decimal ValorComSinal => Tipo == TipoFinanceiro.Entrada ? Valor : -Valor;
}

/// <summary>Transferência entre duas contas da agência: duas movimentações, sem efeito na DRE.</summary>
public class TransferenciaBancaria : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public int ContaOrigemId { get; set; }
    public ContaBancaria? ContaOrigem { get; set; }
    public int ContaDestinoId { get; set; }
    public ContaBancaria? ContaDestino { get; set; }
    public DateTime Data { get; set; }
    public decimal Valor { get; set; }
    public string? Descricao { get; set; }
    public string ChaveIdempotencia { get; set; } = "";
    public bool Estornada { get; set; }
    public DateTime? EstornadaEm { get; set; }
    public string? MotivoEstorno { get; set; }
    public string? EstornadaPorId { get; set; }
    public string? CriadoPorId { get; set; }
    public string? CriadoPorNome { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Receita ou despesa recorrente (mensalidade, assinatura de ferramenta, aluguel...).
/// Gera um título por competência, sempre com alguns meses de antecedência, sem duplicar.
/// </summary>
public class RecorrenciaFinanceira : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public TipoFinanceiro Tipo { get; set; }
    public string Descricao { get; set; } = "";
    public decimal Valor { get; set; }
    /// <summary>1 = mensal, 2 = bimestral, 3 = trimestral, 6 = semestral, 12 = anual.</summary>
    public int IntervaloMeses { get; set; } = 1;
    /// <summary>Primeira competência (sempre o dia 1 do mês).</summary>
    public DateTime InicioCompetencia { get; set; }
    /// <summary>Última competência (dia 1 do mês); null = sem término.</summary>
    public DateTime? FimCompetencia { get; set; }
    /// <summary>Dia do vencimento (1 a 31; em meses mais curtos, o último dia).</summary>
    public int DiaVencimento { get; set; } = 10;
    /// <summary>0 = vence no mês da competência; 1 = no mês seguinte (ex.: serviço de dezembro cobrado em janeiro).</summary>
    public int MesesAposCompetencia { get; set; }

    public int? CategoriaFinanceiraId { get; set; }
    public CategoriaFinanceira? CategoriaFinanceira { get; set; }
    public int? CentroCustoId { get; set; }
    public CentroCusto? CentroCusto { get; set; }
    public int? ClienteId { get; set; }
    public Cliente? Cliente { get; set; }
    public int? FornecedorId { get; set; }
    public Fornecedor? Fornecedor { get; set; }
    public int? ContratoId { get; set; }
    public Contrato? Contrato { get; set; }
    public int? ContaBancariaId { get; set; }
    public ContaBancaria? ContaBancaria { get; set; }
    public MeioPagamento? FormaPagamento { get; set; }
    public string? ResponsavelId { get; set; }
    public string? Observacoes { get; set; }

    public bool Ativa { get; set; } = true;
    public DateTime? EncerradaEm { get; set; }
    public string? CriadoPorId { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public DateTime AtualizadoEm { get; set; } = DateTime.UtcNow;

    public ICollection<Financeiro> Titulos { get; set; } = [];

    public string Frequencia => IntervaloMeses switch
    {
        1 => "Mensal", 2 => "Bimestral", 3 => "Trimestral", 6 => "Semestral", 12 => "Anual", _ => $"A cada {IntervaloMeses} meses"
    };
}
