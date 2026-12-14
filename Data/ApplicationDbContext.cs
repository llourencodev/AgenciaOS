using AgenciaOS.Models;
using AgenciaOS.Services.Tenancy;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AgenciaOS.Data;

public partial class ApplicationDbContext : IdentityDbContext<Usuario>, IDataProtectionKeyContext
{
    private readonly ITenantContext? _tenant;

    /// <param name="tenant">Agência atual. Sem tenant (testes antigos, dotnet ef) o contexto opera em modo Sistema.</param>
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, ITenantContext? tenant = null) : base(options)
    {
        _tenant = tenant;
    }

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<Agencia> Agencias => Set<Agencia>();
    public DbSet<ConsentimentoTermos> ConsentimentosTermos => Set<ConsentimentoTermos>();
    public DbSet<ConviteUsuario> ConvitesUsuario => Set<ConviteUsuario>();
    public DbSet<Plano> Planos => Set<Plano>();
    public DbSet<Assinatura> Assinaturas => Set<Assinatura>();
    public DbSet<Pagamento> Pagamentos => Set<Pagamento>();
    public DbSet<EventoWebhook> EventosWebhook => Set<EventoWebhook>();
    public DbSet<RegistroAuditoria> RegistrosAuditoria => Set<RegistroAuditoria>();
    public DbSet<ConfiguracaoPlataforma> ConfiguracoesPlataforma => Set<ConfiguracaoPlataforma>();
    public DbSet<SolicitacaoPrivacidade> SolicitacoesPrivacidade => Set<SolicitacaoPrivacidade>();
    public DbSet<DominioAgencia> DominiosAgencia => Set<DominioAgencia>();

    public DbSet<Cliente> Clientes => Set<Cliente>();
    public DbSet<Conteudo> Conteudos => Set<Conteudo>();
    public DbSet<ComentarioConteudo> ComentariosConteudo => Set<ComentarioConteudo>();
    public DbSet<HistoricoConteudo> HistoricosConteudo => Set<HistoricoConteudo>();
    public DbSet<Tarefa> Tarefas => Set<Tarefa>();
    public DbSet<Arquivo> Arquivos => Set<Arquivo>();
    public DbSet<Financeiro> Financeiros => Set<Financeiro>();
    public DbSet<CategoriaFinanceira> CategoriasFinanceiras => Set<CategoriaFinanceira>();
    public DbSet<CentroCusto> CentrosCusto => Set<CentroCusto>();
    public DbSet<Fornecedor> Fornecedores => Set<Fornecedor>();
    public DbSet<ContaBancaria> ContasBancarias => Set<ContaBancaria>();
    public DbSet<HistoricoFinanceiro> HistoricosFinanceiros => Set<HistoricoFinanceiro>();
    public DbSet<AnexoFinanceiro> AnexosFinanceiros => Set<AnexoFinanceiro>();
    public DbSet<LiquidacaoFinanceira> LiquidacoesFinanceiras => Set<LiquidacaoFinanceira>();
    public DbSet<MovimentacaoBancaria> MovimentacoesBancarias => Set<MovimentacaoBancaria>();
    public DbSet<TransferenciaBancaria> TransferenciasBancarias => Set<TransferenciaBancaria>();
    public DbSet<RecorrenciaFinanceira> RecorrenciasFinanceiras => Set<RecorrenciaFinanceira>();
    public DbSet<Orcamento> Orcamentos => Set<Orcamento>();
    public DbSet<OrcamentoItem> OrcamentoItens => Set<OrcamentoItem>();
    public DbSet<HistoricoOrcamento> HistoricosOrcamento => Set<HistoricoOrcamento>();
    public DbSet<RegraComissao> RegrasComissao => Set<RegraComissao>();
    public DbSet<Comissao> Comissoes => Set<Comissao>();
    public DbSet<Notificacao> Notificacoes => Set<Notificacao>();
    public DbSet<DataComemorativa> DatasComemorativas => Set<DataComemorativa>();
    public DbSet<Contrato> Contratos => Set<Contrato>();
    public DbSet<Chamado> Chamados => Set<Chamado>();
    public DbSet<Configuracao> Configuracoes => Set<Configuracao>();

    // Central de Inteligência de Marketing
    public DbSet<ConexaoMarketing> ConexoesMarketing => Set<ConexaoMarketing>();
    public DbSet<ContaMarketing> ContasMarketing => Set<ContaMarketing>();
    public DbSet<MetricaDiaria> MetricasDiarias => Set<MetricaDiaria>();
    public DbSet<MetricaDimensao> MetricasDimensao => Set<MetricaDimensao>();
    public DbSet<PublicacaoMarketing> PublicacoesMarketing => Set<PublicacaoMarketing>();
    public DbSet<HistoricoSincronizacao> HistoricosSincronizacao => Set<HistoricoSincronizacao>();
    public DbSet<RelatorioMarketing> RelatoriosMarketing => Set<RelatorioMarketing>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Converte todos os DateTime para UTC antes de salvar no PostgreSQL
        var utcConverter = new ValueConverter<DateTime, DateTime>(
            v => v.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : v.ToUniversalTime(),
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        var utcNullableConverter = new ValueConverter<DateTime?, DateTime?>(
            v => v == null ? null : v.Value.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc)
                : v.Value.ToUniversalTime(),
            v => v == null ? null : DateTime.SpecifyKind(v.Value, DateTimeKind.Utc));

        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(DateTime))
                    property.SetValueConverter(utcConverter);
                else if (property.ClrType == typeof(DateTime?))
                    property.SetValueConverter(utcNullableConverter);
            }
        }

        builder.Entity<Usuario>(e =>
        {
            e.Property(u => u.Nome).HasMaxLength(100);
            e.Property(u => u.Sobrenome).HasMaxLength(100);
            e.Property(u => u.PermissoesFinanceiro).HasMaxLength(300);
        });

        builder.Entity<Conteudo>(e =>
        {
            e.HasOne(c => c.CriadoPor).WithMany().HasForeignKey(c => c.CriadoPorId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(c => c.Cliente).WithMany(cl => cl.Conteudos).HasForeignKey(c => c.ClienteId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ComentarioConteudo>(e =>
        {
            e.HasOne(c => c.Usuario).WithMany().HasForeignKey(c => c.UsuarioId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<HistoricoConteudo>(e =>
        {
            e.HasOne(h => h.Usuario).WithMany().HasForeignKey(h => h.UsuarioId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<Tarefa>(e =>
        {
            e.HasOne(t => t.Responsavel).WithMany(u => u.TarefasAtribuidas).HasForeignKey(t => t.ResponsavelId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(t => t.CriadoPor).WithMany().HasForeignKey(t => t.CriadoPorId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<Arquivo>(e =>
        {
            e.HasOne(a => a.UploadPor).WithMany().HasForeignKey(a => a.UploadPorId).OnDelete(DeleteBehavior.NoAction);
            e.Property(a => a.ChaveArmazenamento).HasMaxLength(500);
            e.Property(a => a.Provedor).HasMaxLength(20);
            e.Property(a => a.HashSha256).HasMaxLength(64);
        });

        builder.Entity<Chamado>(e =>
        {
            e.HasOne(c => c.Autor).WithMany().HasForeignKey(c => c.AutorId).OnDelete(DeleteBehavior.SetNull);
            e.Property(c => c.Titulo).HasMaxLength(150);
            e.Property(c => c.Situacao).HasMaxLength(4000);
            e.Property(c => c.Resposta).HasMaxLength(4000);
            e.Property(c => c.Tipo).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.ImagemChave).HasMaxLength(500);
            e.Property(c => c.ImagemNome).HasMaxLength(150);
            e.Property(c => c.ImagemMime).HasMaxLength(50);
            e.HasIndex(c => new { c.Status, c.CriadoEm });
        });

        builder.Entity<Financeiro>(e =>
        {
            e.Property(f => f.Valor).HasPrecision(18, 2);
            e.HasOne(f => f.CriadoPor).WithMany().HasForeignKey(f => f.CriadoPorId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(f => f.Responsavel).WithMany().HasForeignKey(f => f.ResponsavelId).OnDelete(DeleteBehavior.NoAction);

            // Estrutura financeira (Etapa 2)
            e.Property(f => f.Desconto).HasPrecision(18, 2);
            e.Property(f => f.Juros).HasPrecision(18, 2);
            e.Property(f => f.NumeroDocumento).HasMaxLength(60);
            e.Property(f => f.MotivoCancelamento).HasMaxLength(500);
            e.Property(f => f.CanceladoPorId).HasMaxLength(450);
            e.Property(f => f.FormaPagamento).HasConversion<string>().HasMaxLength(30);
            e.Property(f => f.Versao).IsConcurrencyToken();
            // Cadastros referenciados não são apagados enquanto houver título (só desativados)
            e.HasOne(f => f.CategoriaFinanceira).WithMany().HasForeignKey(f => f.CategoriaFinanceiraId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(f => f.CentroCusto).WithMany().HasForeignKey(f => f.CentroCustoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(f => f.Fornecedor).WithMany().HasForeignKey(f => f.FornecedorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(f => f.ContaBancaria).WithMany().HasForeignKey(f => f.ContaBancariaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(f => f.Contrato).WithMany().HasForeignKey(f => f.ContratoId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(f => new { f.AgenciaId, f.Tipo, f.DataVencimento });
            e.HasIndex(f => new { f.AgenciaId, f.Tipo, f.DataCompetencia });
            e.HasIndex(f => f.GrupoParcelamentoId);

            // Operação financeira (Etapa 3)
            e.Property(f => f.ValorPago).HasPrecision(18, 2);
            e.HasOne(f => f.Recorrencia).WithMany(r => r.Titulos).HasForeignKey(f => f.RecorrenciaId).OnDelete(DeleteBehavior.Restrict);
            // Uma recorrência gera no máximo um título por competência (geração idempotente)
            e.HasIndex(f => new { f.RecorrenciaId, f.DataCompetencia }).IsUnique().HasFilter("\"RecorrenciaId\" IS NOT NULL");
            e.HasOne(f => f.Orcamento).WithMany().HasForeignKey(f => f.OrcamentoId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<LiquidacaoFinanceira>(e =>
        {
            e.HasOne(l => l.Financeiro).WithMany(f => f.Liquidacoes).HasForeignKey(l => l.FinanceiroId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.ContaBancaria).WithMany().HasForeignKey(l => l.ContaBancariaId).OnDelete(DeleteBehavior.Restrict);
            e.Property(l => l.ValorPrincipal).HasPrecision(18, 2);
            e.Property(l => l.Juros).HasPrecision(18, 2);
            e.Property(l => l.Desconto).HasPrecision(18, 2);
            e.Property(l => l.FormaPagamento).HasConversion<string>().HasMaxLength(30);
            e.Property(l => l.Observacao).HasMaxLength(500);
            e.Property(l => l.ChaveIdempotencia).HasMaxLength(80);
            e.Property(l => l.MotivoEstorno).HasMaxLength(500);
            e.Property(l => l.EstornadaPorId).HasMaxLength(450);
            e.Property(l => l.CriadoPorId).HasMaxLength(450);
            e.Property(l => l.CriadoPorNome).HasMaxLength(200);
            e.HasIndex(l => new { l.AgenciaId, l.ChaveIdempotencia }).IsUnique();
            e.HasIndex(l => new { l.AgenciaId, l.Data });
            e.HasIndex(l => l.FinanceiroId);
        });

        builder.Entity<MovimentacaoBancaria>(e =>
        {
            e.HasOne(m => m.ContaBancaria).WithMany().HasForeignKey(m => m.ContaBancariaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(m => m.Liquidacao).WithMany().HasForeignKey(m => m.LiquidacaoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(m => m.Transferencia).WithMany().HasForeignKey(m => m.TransferenciaId).OnDelete(DeleteBehavior.Restrict);
            e.Property(m => m.Valor).HasPrecision(18, 2);
            e.Property(m => m.Tipo).HasConversion<string>().HasMaxLength(10);
            e.Property(m => m.Origem).HasConversion<string>().HasMaxLength(30);
            e.Property(m => m.Descricao).HasMaxLength(400);
            e.HasIndex(m => new { m.AgenciaId, m.ContaBancariaId, m.Data });
            e.HasIndex(m => new { m.AgenciaId, m.Data });
        });

        builder.Entity<TransferenciaBancaria>(e =>
        {
            e.HasOne(t => t.ContaOrigem).WithMany().HasForeignKey(t => t.ContaOrigemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.ContaDestino).WithMany().HasForeignKey(t => t.ContaDestinoId).OnDelete(DeleteBehavior.Restrict);
            e.Property(t => t.Valor).HasPrecision(18, 2);
            e.Property(t => t.Descricao).HasMaxLength(300);
            e.Property(t => t.ChaveIdempotencia).HasMaxLength(80);
            e.Property(t => t.MotivoEstorno).HasMaxLength(500);
            e.Property(t => t.EstornadaPorId).HasMaxLength(450);
            e.Property(t => t.CriadoPorId).HasMaxLength(450);
            e.Property(t => t.CriadoPorNome).HasMaxLength(200);
            e.HasIndex(t => new { t.AgenciaId, t.ChaveIdempotencia }).IsUnique();
            e.HasIndex(t => new { t.AgenciaId, t.Data });
        });

        builder.Entity<Orcamento>(e =>
        {
            e.Property(o => o.Nome).HasMaxLength(200);
            e.Property(o => o.Tipo).HasConversion<string>().HasMaxLength(20);
            e.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(o => o.ResponsavelId).HasMaxLength(450);
            e.Property(o => o.CriadoPorId).HasMaxLength(450);
            e.Property(o => o.Observacoes).HasMaxLength(2000);
            e.Property(o => o.Versao).IsConcurrencyToken();
            e.HasOne(o => o.Cliente).WithMany().HasForeignKey(o => o.ClienteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(o => o.CentroCusto).WithMany().HasForeignKey(o => o.CentroCustoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(o => o.Contrato).WithMany().HasForeignKey(o => o.ContratoId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(o => o.Responsavel).WithMany().HasForeignKey(o => o.ResponsavelId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(o => new { o.AgenciaId, o.Status });
        });

        builder.Entity<OrcamentoItem>(e =>
        {
            e.Property(i => i.Tipo).HasConversion<string>().HasMaxLength(10);
            e.Property(i => i.Descricao).HasMaxLength(200);
            e.Property(i => i.ValorPrevisto).HasPrecision(18, 2);
            e.HasOne(i => i.Orcamento).WithMany(o => o.Itens).HasForeignKey(i => i.OrcamentoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(i => i.CategoriaFinanceira).WithMany().HasForeignKey(i => i.CategoriaFinanceiraId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<HistoricoOrcamento>(e =>
        {
            e.Property(h => h.UsuarioId).HasMaxLength(450);
            e.Property(h => h.UsuarioNome).HasMaxLength(200);
            e.Property(h => h.Acao).HasMaxLength(60);
            e.Property(h => h.Detalhes).HasMaxLength(2000);
            e.HasOne<Orcamento>().WithMany(o => o.Historico).HasForeignKey(h => h.OrcamentoId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RegraComissao>(e =>
        {
            e.Property(r => r.Nome).HasMaxLength(200);
            e.Property(r => r.UsuarioId).HasMaxLength(450);
            e.Property(r => r.CriadoPorId).HasMaxLength(450);
            e.Property(r => r.Percentual).HasPrecision(7, 4);
            e.HasOne(r => r.Usuario).WithMany().HasForeignKey(r => r.UsuarioId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Cliente).WithMany().HasForeignKey(r => r.ClienteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Contrato).WithMany().HasForeignKey(r => r.ContratoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.CategoriaFinanceira).WithMany().HasForeignKey(r => r.CategoriaFinanceiraId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Orcamento).WithMany().HasForeignKey(r => r.OrcamentoId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(r => new { r.AgenciaId, r.Ativa });
        });

        builder.Entity<Comissao>(e =>
        {
            e.Property(c => c.UsuarioId).HasMaxLength(450);
            e.Property(c => c.AprovadaPorId).HasMaxLength(450);
            e.Property(c => c.MotivoCancelamento).HasMaxLength(500);
            e.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.ValorBase).HasPrecision(18, 2);
            e.Property(c => c.Valor).HasPrecision(18, 2);
            e.Property(c => c.Percentual).HasPrecision(7, 4);
            e.HasOne(c => c.Regra).WithMany().HasForeignKey(c => c.RegraComissaoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Usuario).WithMany().HasForeignKey(c => c.UsuarioId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Liquidacao).WithMany().HasForeignKey(c => c.LiquidacaoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Financeiro).WithMany().HasForeignKey(c => c.FinanceiroId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.TituloPagamento).WithMany().HasForeignKey(c => c.TituloPagamentoId).OnDelete(DeleteBehavior.Restrict);
            // Apurar de novo nunca duplica: uma comissão (e no máximo um ajuste) por regra e recebimento
            e.HasIndex(c => new { c.RegraComissaoId, c.LiquidacaoId, c.Ajuste }).IsUnique();
            e.HasIndex(c => new { c.AgenciaId, c.Status, c.UsuarioId });
        });

        builder.Entity<RecorrenciaFinanceira>(e =>
        {
            e.Property(r => r.Descricao).HasMaxLength(300);
            e.Property(r => r.Valor).HasPrecision(18, 2);
            e.Property(r => r.FormaPagamento).HasConversion<string>().HasMaxLength(30);
            e.Property(r => r.ResponsavelId).HasMaxLength(450);
            e.Property(r => r.CriadoPorId).HasMaxLength(450);
            e.Property(r => r.Observacoes).HasMaxLength(2000);
            e.HasOne(r => r.CategoriaFinanceira).WithMany().HasForeignKey(r => r.CategoriaFinanceiraId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.CentroCusto).WithMany().HasForeignKey(r => r.CentroCustoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Fornecedor).WithMany().HasForeignKey(r => r.FornecedorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.ContaBancaria).WithMany().HasForeignKey(r => r.ContaBancariaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Cliente).WithMany().HasForeignKey(r => r.ClienteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Contrato).WithMany().HasForeignKey(r => r.ContratoId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(r => new { r.AgenciaId, r.Ativa });
        });

        builder.Entity<CategoriaFinanceira>(e =>
        {
            e.Property(c => c.Nome).HasMaxLength(100);
            e.Property(c => c.Tipo).HasConversion<string>().HasMaxLength(10);
            e.Property(c => c.GrupoDre).HasConversion<string>().HasMaxLength(40);
            e.HasOne(c => c.CategoriaPai).WithMany(c => c.Subcategorias).HasForeignKey(c => c.CategoriaPaiId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(c => new { c.AgenciaId, c.Tipo, c.Nome }).IsUnique();
        });

        builder.Entity<CentroCusto>(e =>
        {
            e.Property(c => c.Nome).HasMaxLength(100);
            e.Property(c => c.Codigo).HasMaxLength(20);
            e.Property(c => c.Descricao).HasMaxLength(300);
            e.HasIndex(c => new { c.AgenciaId, c.Nome }).IsUnique();
        });

        builder.Entity<Fornecedor>(e =>
        {
            e.Property(f => f.Nome).HasMaxLength(150);
            e.Property(f => f.Documento).HasMaxLength(18);
            e.Property(f => f.Email).HasMaxLength(256);
            e.Property(f => f.Telefone).HasMaxLength(30);
            e.Property(f => f.Contato).HasMaxLength(100);
            e.Property(f => f.ChavePix).HasMaxLength(150);
            e.Property(f => f.Observacoes).HasMaxLength(1000);
            e.HasIndex(f => new { f.AgenciaId, f.Nome });
        });

        builder.Entity<ContaBancaria>(e =>
        {
            e.Property(c => c.Nome).HasMaxLength(100);
            e.Property(c => c.Instituicao).HasMaxLength(100);
            e.Property(c => c.CodigoBanco).HasMaxLength(10);
            e.Property(c => c.AgenciaNumero).HasMaxLength(20);
            e.Property(c => c.NumeroConta).HasMaxLength(30);
            e.Property(c => c.Tipo).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.SaldoInicial).HasPrecision(18, 2);
        });

        builder.Entity<HistoricoFinanceiro>(e =>
        {
            e.HasOne(h => h.Financeiro).WithMany(f => f.Historico).HasForeignKey(h => h.FinanceiroId).OnDelete(DeleteBehavior.Cascade);
            e.Property(h => h.UsuarioId).HasMaxLength(450);
            e.Property(h => h.UsuarioNome).HasMaxLength(200);
            e.Property(h => h.Acao).HasMaxLength(60);
            e.Property(h => h.Detalhes).HasMaxLength(4000);
            e.HasIndex(h => new { h.FinanceiroId, h.Quando });
        });

        builder.Entity<AnexoFinanceiro>(e =>
        {
            e.HasOne(a => a.Financeiro).WithMany(f => f.Anexos).HasForeignKey(a => a.FinanceiroId).OnDelete(DeleteBehavior.Restrict);
            e.Property(a => a.NomeOriginal).HasMaxLength(255);
            e.Property(a => a.ChaveArmazenamento).HasMaxLength(500);
            e.Property(a => a.Provedor).HasMaxLength(20);
            e.Property(a => a.TipoMime).HasMaxLength(150);
            e.Property(a => a.HashSha256).HasMaxLength(64);
            e.Property(a => a.EnviadoPorId).HasMaxLength(450);
        });

        builder.Entity<Cliente>(e =>
        {
            e.HasOne(c => c.UsuarioCliente).WithMany().HasForeignKey(c => c.UsuarioClienteId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<Contrato>(e =>
        {
            e.HasOne(c => c.Cliente).WithMany().HasForeignKey(c => c.ClienteId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(c => c.CriadoPor).WithMany().HasForeignKey(c => c.CriadoPorId).OnDelete(DeleteBehavior.NoAction);
            e.Property(c => c.Valor).HasPrecision(18, 2);
        });

        // ── Central de Inteligência de Marketing ──────────────────────────
        builder.Entity<ConexaoMarketing>(e =>
        {
            e.HasOne(c => c.Cliente).WithMany().HasForeignKey(c => c.ClienteId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(c => c.ConectadoPor).WithMany().HasForeignKey(c => c.ConectadoPorId).OnDelete(DeleteBehavior.SetNull);
            e.Property(c => c.Plataforma).HasConversion<string>().HasMaxLength(30);
            e.Property(c => c.Status).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(c => new { c.ClienteId, c.Plataforma }).IsUnique();
        });

        builder.Entity<ContaMarketing>(e =>
        {
            e.HasOne(c => c.Cliente).WithMany().HasForeignKey(c => c.ClienteId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(c => c.Conexao).WithMany(x => x.Contas).HasForeignKey(c => c.ConexaoMarketingId).OnDelete(DeleteBehavior.Cascade);
            e.Property(c => c.Plataforma).HasConversion<string>().HasMaxLength(30);
            e.Property(c => c.Status).HasConversion<string>().HasMaxLength(30);
            e.Property(c => c.IdExterno).HasMaxLength(300);
            e.HasIndex(c => new { c.ClienteId, c.Plataforma, c.IdExterno }).IsUnique();
            e.HasIndex(c => new { c.Ativa, c.ProximaSincronizacao });
        });

        builder.Entity<MetricaDiaria>(e =>
        {
            e.HasOne(m => m.Conta).WithMany(c => c.Metricas).HasForeignKey(m => m.ContaMarketingId).OnDelete(DeleteBehavior.Cascade);
            e.Property(m => m.Plataforma).HasConversion<string>().HasMaxLength(30);
            e.Property(m => m.Metrica).HasMaxLength(60);
            e.Property(m => m.Fonte).HasMaxLength(120);
            e.Property(m => m.Valor).HasPrecision(20, 4);
            e.HasIndex(m => new { m.ContaMarketingId, m.Data, m.Metrica }).IsUnique();
            e.HasIndex(m => new { m.ClienteId, m.Plataforma, m.Data });
        });

        builder.Entity<MetricaDimensao>(e =>
        {
            e.HasOne(m => m.Conta).WithMany().HasForeignKey(m => m.ContaMarketingId).OnDelete(DeleteBehavior.Cascade);
            e.Property(m => m.Plataforma).HasConversion<string>().HasMaxLength(30);
            e.Property(m => m.Dimensao).HasMaxLength(60);
            e.Property(m => m.ValorDimensao).HasMaxLength(500);
            e.Property(m => m.Metrica).HasMaxLength(60);
            e.Property(m => m.Valor).HasPrecision(20, 4);
            e.HasIndex(m => new { m.ContaMarketingId, m.Data, m.Dimensao, m.ValorDimensao, m.Metrica }).IsUnique();
            e.HasIndex(m => new { m.ClienteId, m.Dimensao, m.Data });
        });

        builder.Entity<PublicacaoMarketing>(e =>
        {
            e.HasOne(p => p.Conta).WithMany(c => c.Publicacoes).HasForeignKey(p => p.ContaMarketingId).OnDelete(DeleteBehavior.Cascade);
            e.Property(p => p.Plataforma).HasConversion<string>().HasMaxLength(30);
            e.Property(p => p.IdExterno).HasMaxLength(200);
            e.HasIndex(p => new { p.ContaMarketingId, p.IdExterno }).IsUnique();
            e.HasIndex(p => new { p.ClienteId, p.PublicadoEm });
        });

        builder.Entity<HistoricoSincronizacao>(e =>
        {
            e.HasOne(h => h.Conta).WithMany().HasForeignKey(h => h.ContaMarketingId).OnDelete(DeleteBehavior.Cascade);
            e.Property(h => h.Plataforma).HasConversion<string>().HasMaxLength(30);
            e.Property(h => h.Tipo).HasConversion<string>().HasMaxLength(20);
            e.Property(h => h.Mensagem).HasMaxLength(2000);
            e.HasIndex(h => new { h.ClienteId, h.IniciadoEm });
        });

        builder.Entity<RelatorioMarketing>(e =>
        {
            e.HasOne(r => r.Cliente).WithMany().HasForeignKey(r => r.ClienteId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(r => r.GeradoPor).WithMany().HasForeignKey(r => r.GeradoPorId).OnDelete(DeleteBehavior.SetNull);
            e.Property(r => r.Titulo).HasMaxLength(200);
        });

        // ── Contas (Fase 3) ───────────────────────────────────────────────
        builder.Entity<ConsentimentoTermos>(e =>
        {
            e.HasOne(c => c.Usuario).WithMany().HasForeignKey(c => c.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Agencia>().WithMany().HasForeignKey(c => c.AgenciaId).OnDelete(DeleteBehavior.Restrict);
            e.Property(c => c.Documento).HasMaxLength(60);
            e.Property(c => c.Versao).HasMaxLength(30);
            e.Property(c => c.Ip).HasMaxLength(64);
            e.Property(c => c.UserAgent).HasMaxLength(400);
            e.HasIndex(c => new { c.UsuarioId, c.Documento });
        });

        builder.Entity<ConviteUsuario>(e =>
        {
            e.HasOne(c => c.CriadoPor).WithMany().HasForeignKey(c => c.CriadoPorId).OnDelete(DeleteBehavior.SetNull);
            e.Property(c => c.Email).HasMaxLength(256);
            e.Property(c => c.Nome).HasMaxLength(100);
            e.Property(c => c.TokenHash).HasMaxLength(64);
            e.HasIndex(c => c.TokenHash).IsUnique();
        });

        // ── Planos e cobrança (Fase 4) ───────────────────────────────────
        builder.Entity<Plano>(e =>
        {
            e.Property(p => p.Codigo).HasMaxLength(50);
            e.HasIndex(p => p.Codigo).IsUnique();
            e.Property(p => p.Nome).HasMaxLength(100);
            e.Property(p => p.Descricao).HasMaxLength(1000);
            e.Property(p => p.Preco).HasPrecision(18, 2);
            e.Property(p => p.Periodicidade).HasConversion<string>().HasMaxLength(20);
            e.Property(p => p.Modulos).HasMaxLength(500);
            e.Property(p => p.RecursosAdicionais).HasMaxLength(2000);
        });

        builder.Entity<Assinatura>(e =>
        {
            e.HasOne(a => a.Plano).WithMany().HasForeignKey(a => a.PlanoId).OnDelete(DeleteBehavior.Restrict);
            e.Property(a => a.Situacao).HasConversion<string>().HasMaxLength(30);
            e.Property(a => a.FormaPagamento).HasConversion<string>().HasMaxLength(20);
            e.Property(a => a.Valor).HasPrecision(18, 2);
            e.Property(a => a.Gateway).HasMaxLength(20);
            e.Property(a => a.GatewayClienteId).HasMaxLength(100);
            e.Property(a => a.GatewayAssinaturaId).HasMaxLength(100);
            e.HasIndex(a => new { a.Gateway, a.GatewayAssinaturaId }).IsUnique();
            e.HasIndex(a => new { a.AgenciaId, a.Vigente });
        });

        builder.Entity<Pagamento>(e =>
        {
            e.HasOne(p => p.Assinatura).WithMany(a => a.Pagamentos).HasForeignKey(p => p.AssinaturaId).OnDelete(DeleteBehavior.Restrict);
            e.Property(p => p.GatewayPagamentoId).HasMaxLength(100);
            e.HasIndex(p => p.GatewayPagamentoId).IsUnique();
            e.Property(p => p.Valor).HasPrecision(18, 2);
            e.Property(p => p.ValorLiquido).HasPrecision(18, 2);
            e.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(p => p.FormaPagamento).HasConversion<string>().HasMaxLength(20);
            e.Property(p => p.UrlFatura).HasMaxLength(500);
        });

        builder.Entity<EventoWebhook>(e =>
        {
            e.Property(w => w.Gateway).HasMaxLength(20);
            e.Property(w => w.EventoId).HasMaxLength(100);
            e.Property(w => w.Tipo).HasMaxLength(80);
            e.Property(w => w.Erro).HasMaxLength(2000);
            e.HasIndex(w => new { w.Gateway, w.EventoId }).IsUnique();
        });

        // ── Plataforma e LGPD (Fase 5) ───────────────────────────────────
        builder.Entity<RegistroAuditoria>(e =>
        {
            e.Property(r => r.UsuarioId).HasMaxLength(450);
            e.Property(r => r.UsuarioEmail).HasMaxLength(256);
            e.Property(r => r.Acao).HasMaxLength(80);
            e.Property(r => r.Entidade).HasMaxLength(60);
            e.Property(r => r.EntidadeId).HasMaxLength(100);
            e.Property(r => r.Detalhes).HasMaxLength(4000);
            e.Property(r => r.Ip).HasMaxLength(64);
            e.HasIndex(r => r.Quando);
            e.HasIndex(r => new { r.AgenciaId, r.Quando });
        });

        builder.Entity<ConfiguracaoPlataforma>(e =>
        {
            e.Property(c => c.Id).ValueGeneratedNever();
            e.Property(c => c.EmailSuporte).HasMaxLength(256);
            e.Property(c => c.EncarregadoNome).HasMaxLength(150);
            e.Property(c => c.EncarregadoEmail).HasMaxLength(256);
        });

        builder.Entity<SolicitacaoPrivacidade>(e =>
        {
            e.Property(s => s.Protocolo).HasMaxLength(20);
            e.HasIndex(s => s.Protocolo).IsUnique();
            e.HasOne<Agencia>().WithMany().HasForeignKey(s => s.AgenciaId).OnDelete(DeleteBehavior.Restrict);
            e.Property(s => s.UsuarioId).HasMaxLength(450);
            e.Property(s => s.NomeTitular).HasMaxLength(150);
            e.Property(s => s.EmailTitular).HasMaxLength(256);
            e.Property(s => s.Descricao).HasMaxLength(4000);
            e.Property(s => s.Resposta).HasMaxLength(4000);
            e.Property(s => s.Tipo).HasConversion<string>().HasMaxLength(40);
            e.Property(s => s.Status).HasConversion<string>().HasMaxLength(30);
            e.Property(s => s.Ip).HasMaxLength(64);
            e.HasIndex(s => new { s.Status, s.PrazoEm });
        });

        builder.Entity<Agencia>().Property(a => a.MotivoSuspensao).HasMaxLength(500);

        // ── Domínios (Fase 7) ─────────────────────────────────────────────
        builder.Entity<DominioAgencia>(e =>
        {
            e.Property(d => d.Host).HasMaxLength(253);
            e.HasIndex(d => d.Host).IsUnique(); // um domínio pertence a uma única agência
            e.Property(d => d.TokenVerificacao).HasMaxLength(64);
            e.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(d => d.UltimoErro).HasMaxLength(500);
            e.Property(d => d.CriadoPorId).HasMaxLength(450);
        });

        ConfigurarMultiTenancy(builder);
    }
}
