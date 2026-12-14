namespace AgenciaOS.Models;

// ── Orçamentos (projetos e campanhas) ─────────────────────────────────

public enum TipoOrcamento { Projeto, Campanha, Servico, Interno }

public enum StatusOrcamento { Rascunho, Aprovado, EmAndamento, Concluido, Cancelado }

/// <summary>
/// Orçamento de um projeto, campanha ou serviço. Os itens dizem quanto se espera receber e gastar por categoria;
/// o realizado vem dos títulos financeiros vinculados (<see cref="Financeiro.OrcamentoId"/>), nunca é digitado.
/// </summary>
public class Orcamento : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public string Nome { get; set; } = "";
    public TipoOrcamento Tipo { get; set; } = TipoOrcamento.Projeto;
    public StatusOrcamento Status { get; set; } = StatusOrcamento.Rascunho;
    public int? ClienteId { get; set; }
    public Cliente? Cliente { get; set; }
    public int? CentroCustoId { get; set; }
    public CentroCusto? CentroCusto { get; set; }
    public int? ContratoId { get; set; }
    public Contrato? Contrato { get; set; }
    public string? ResponsavelId { get; set; }
    public Usuario? Responsavel { get; set; }
    public DateTime DataInicio { get; set; }
    public DateTime? DataFim { get; set; }
    public string? Observacoes { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public string? CriadoPorId { get; set; }
    public DateTime AtualizadoEm { get; set; } = DateTime.UtcNow;
    /// <summary>Token de concorrência.</summary>
    public Guid Versao { get; set; } = Guid.NewGuid();

    public ICollection<OrcamentoItem> Itens { get; set; } = [];
    public ICollection<HistoricoOrcamento> Historico { get; set; } = [];

    public decimal ReceitaPrevista => Itens.Where(i => i.Tipo == TipoFinanceiro.Entrada).Sum(i => i.ValorPrevisto);
    public decimal CustoPrevisto => Itens.Where(i => i.Tipo == TipoFinanceiro.Saida).Sum(i => i.ValorPrevisto);
    public bool Encerrado => Status is StatusOrcamento.Concluido or StatusOrcamento.Cancelado;
}

/// <summary>Linha do orçamento: valor previsto de receita ou de custo numa categoria financeira.</summary>
public class OrcamentoItem : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public int OrcamentoId { get; set; }
    public Orcamento? Orcamento { get; set; }
    public TipoFinanceiro Tipo { get; set; }
    public int CategoriaFinanceiraId { get; set; }
    public CategoriaFinanceira? CategoriaFinanceira { get; set; }
    public string? Descricao { get; set; }
    public decimal ValorPrevisto { get; set; }
}

public class HistoricoOrcamento : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public int OrcamentoId { get; set; }
    public DateTime Quando { get; set; } = DateTime.UtcNow;
    public string? UsuarioId { get; set; }
    public string? UsuarioNome { get; set; }
    public string Acao { get; set; } = "";
    public string? Detalhes { get; set; }
}

// ── Comissões ─────────────────────────────────────────────────────────

/// <summary>
/// Regra de comissão: um percentual, para um colaborador, sobre o valor recebido (principal, sem juros) dos títulos
/// a receber que atendem aos filtros. Cada recebimento gera no máximo uma comissão por regra.
/// </summary>
public class RegraComissao : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public string Nome { get; set; } = "";
    public string UsuarioId { get; set; } = "";
    public Usuario? Usuario { get; set; }
    /// <summary>Percentual (ex.: 10 = 10%).</summary>
    public decimal Percentual { get; set; }
    public int? ClienteId { get; set; }
    public Cliente? Cliente { get; set; }
    public int? ContratoId { get; set; }
    public Contrato? Contrato { get; set; }
    public int? CategoriaFinanceiraId { get; set; }
    public CategoriaFinanceira? CategoriaFinanceira { get; set; }
    public int? OrcamentoId { get; set; }
    public Orcamento? Orcamento { get; set; }
    /// <summary>Recebimentos a partir desta data.</summary>
    public DateTime DataInicio { get; set; }
    /// <summary>Recebimentos até esta data (inclusive). null = sem término.</summary>
    public DateTime? DataFim { get; set; }
    public bool Ativa { get; set; } = true;
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public string? CriadoPorId { get; set; }
}

/// <summary>Pendente → Aprovada → Lançada (virou conta a pagar). Pendente/Aprovada podem ser canceladas.</summary>
public enum StatusComissao { Pendente, Aprovada, Lancada, Cancelada }

/// <summary>
/// Comissão apurada sobre um recebimento. Se o recebimento for estornado: a comissão ainda não lançada é cancelada;
/// a já lançada ganha um ajuste negativo (<see cref="Ajuste"/>), que desconta do próximo pagamento.
/// Índice único (regra, liquidação, ajuste): apurar de novo nunca duplica.
/// </summary>
public class Comissao : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public int RegraComissaoId { get; set; }
    public RegraComissao? Regra { get; set; }
    public string UsuarioId { get; set; } = "";
    public Usuario? Usuario { get; set; }
    public int LiquidacaoId { get; set; }
    public LiquidacaoFinanceira? Liquidacao { get; set; }
    /// <summary>Título a receber de origem.</summary>
    public int FinanceiroId { get; set; }
    public Financeiro? Financeiro { get; set; }
    /// <summary>Data do recebimento (ou do estorno, no ajuste).</summary>
    public DateTime DataReferencia { get; set; }
    public decimal ValorBase { get; set; }
    public decimal Percentual { get; set; }
    /// <summary>Valor da comissão (negativo no ajuste).</summary>
    public decimal Valor { get; set; }
    public bool Ajuste { get; set; }
    public StatusComissao Status { get; set; } = StatusComissao.Pendente;
    public DateTime? AprovadaEm { get; set; }
    public string? AprovadaPorId { get; set; }
    /// <summary>Conta a pagar gerada ao lançar o pagamento.</summary>
    public int? TituloPagamentoId { get; set; }
    public Financeiro? TituloPagamento { get; set; }
    public DateTime? CanceladaEm { get; set; }
    public string? MotivoCancelamento { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

public static class TextosGestao
{
    public static string Tipo(TipoOrcamento t) => t switch
    {
        TipoOrcamento.Projeto => "Projeto",
        TipoOrcamento.Campanha => "Campanha",
        TipoOrcamento.Servico => "Serviço",
        _ => "Interno"
    };

    public static string Status(StatusOrcamento s) => s switch
    {
        StatusOrcamento.Rascunho => "Rascunho",
        StatusOrcamento.Aprovado => "Aprovado",
        StatusOrcamento.EmAndamento => "Em andamento",
        StatusOrcamento.Concluido => "Concluído",
        _ => "Cancelado"
    };

    public static string Classe(StatusOrcamento s) => s switch
    {
        StatusOrcamento.Rascunho => "bg-secondary",
        StatusOrcamento.Aprovado => "bg-info text-dark",
        StatusOrcamento.EmAndamento => "bg-primary",
        StatusOrcamento.Concluido => "bg-success",
        _ => "bg-dark"
    };

    public static string Status(StatusComissao s) => s switch
    {
        StatusComissao.Pendente => "Pendente",
        StatusComissao.Aprovada => "Aprovada",
        StatusComissao.Lancada => "Lançada",
        _ => "Cancelada"
    };

    public static string Classe(StatusComissao s) => s switch
    {
        StatusComissao.Pendente => "bg-warning text-dark",
        StatusComissao.Aprovada => "bg-info text-dark",
        StatusComissao.Lancada => "bg-success",
        _ => "bg-secondary"
    };
}
