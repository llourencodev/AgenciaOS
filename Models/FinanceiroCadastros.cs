namespace AgenciaOS.Models;

/// <summary>Grupo da DRE gerencial em que a categoria é apresentada.</summary>
public enum GrupoDre
{
    ReceitaBruta,
    Deducoes,
    CustoServicos,
    DespesasOperacionais,
    DespesasAdministrativas,
    DespesasComerciais,
    ResultadoFinanceiro
}

/// <summary>Categoria financeira da agência. Até dois níveis (categoria → subcategoria), do mesmo tipo.</summary>
public class CategoriaFinanceira : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public string Nome { get; set; } = "";
    /// <summary>Entrada = categoria de receita; Saida = de despesa.</summary>
    public TipoFinanceiro Tipo { get; set; }
    public GrupoDre GrupoDre { get; set; }
    public int? CategoriaPaiId { get; set; }
    public CategoriaFinanceira? CategoriaPai { get; set; }
    public ICollection<CategoriaFinanceira> Subcategorias { get; set; } = [];
    public bool Ativa { get; set; } = true;
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;

    public string NomeCompleto => CategoriaPai == null ? Nome : $"{CategoriaPai.Nome} › {Nome}";
}

public class CentroCusto : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public string Nome { get; set; } = "";
    public string? Codigo { get; set; }
    public string? Descricao { get; set; }
    public bool Ativo { get; set; } = true;
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

public class Fornecedor : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public string Nome { get; set; } = "";
    /// <summary>CPF ou CNPJ.</summary>
    public string? Documento { get; set; }
    public string? Email { get; set; }
    public string? Telefone { get; set; }
    public string? Contato { get; set; }
    public string? ChavePix { get; set; }
    public string? Observacoes { get; set; }
    public bool Ativo { get; set; } = true;
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

public enum TipoContaBancaria { Corrente, Poupanca, Pagamento, Investimento, Caixa, Outra }

public class ContaBancaria : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    /// <summary>Apelido exibido nas telas (ex.: "Itaú PJ").</summary>
    public string Nome { get; set; } = "";
    public string? Instituicao { get; set; }
    public string? CodigoBanco { get; set; }
    public string? AgenciaNumero { get; set; }
    public string? NumeroConta { get; set; }
    public TipoContaBancaria Tipo { get; set; } = TipoContaBancaria.Corrente;
    public decimal SaldoInicial { get; set; }
    public DateTime DataSaldoInicial { get; set; }
    public bool Ativa { get; set; } = true;
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

/// <summary>Trilha de alterações de um título (quem, quando, o quê). Nunca é editada.</summary>
public class HistoricoFinanceiro : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public int FinanceiroId { get; set; }
    public Financeiro? Financeiro { get; set; }
    public DateTime Quando { get; set; } = DateTime.UtcNow;
    public string? UsuarioId { get; set; }
    public string? UsuarioNome { get; set; }
    public string Acao { get; set; } = "";
    public string? Detalhes { get; set; }
}

/// <summary>Comprovante ou documento de um título, no armazenamento privado.</summary>
public class AnexoFinanceiro : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }
    public int FinanceiroId { get; set; }
    public Financeiro? Financeiro { get; set; }
    public string NomeOriginal { get; set; } = "";
    public string ChaveArmazenamento { get; set; } = "";
    public string Provedor { get; set; } = "";
    public string TipoMime { get; set; } = "";
    public long TamanhoBytes { get; set; }
    public string? HashSha256 { get; set; }
    public string? EnviadoPorId { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

/// <summary>Permissões finas do módulo Financeiro (Usuario.PermissoesFinanceiro; vazio = todas, como AbasPermitidas).</summary>
public static class PermissoesFinanceiras
{
    public const string Visualizar = "Visualizar";
    public const string Lancar = "Lancar";
    public const string Editar = "Editar";
    public const string AprovarPagamentos = "AprovarPagamentos";
    public const string Baixar = "Baixar";
    public const string CancelarEstornar = "CancelarEstornar";
    public const string Relatorios = "Relatorios";
    public const string Configurar = "Configurar";

    public static readonly (string Codigo, string Nome)[] Todas =
    [
        (Visualizar, "Visualizar informações financeiras"),
        (Lancar, "Cadastrar lançamentos e fornecedores"),
        (Editar, "Editar lançamentos e anexos"),
        (AprovarPagamentos, "Aprovar pagamentos"),
        (Baixar, "Realizar baixas (pagamentos e recebimentos)"),
        (CancelarEstornar, "Cancelar, excluir e estornar"),
        (Relatorios, "Visualizar relatórios"),
        (Configurar, "Gerenciar categorias, centros de custo e contas bancárias"),
    ];

    public static bool Existe(string codigo) => Todas.Any(p => p.Codigo == codigo);
}
