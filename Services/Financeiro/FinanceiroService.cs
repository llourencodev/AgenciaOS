using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Armazenamento;
using AgenciaOS.Services.Tenancy;
using AgenciaOS.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Services.Financeiro;

using Titulo = AgenciaOS.Models.Financeiro;

/// <summary>
/// Regras de negócio dos títulos financeiros (contas a pagar e a receber) e dos cadastros de apoio.
/// Todo cálculo é feito aqui, sobre os registros do banco; controllers só orquestram e views só formatam.
/// </summary>
public class FinanceiroService(ApplicationDbContext db, ITenantContext tenant, ServicoArquivos arquivos,
    LiquidacaoService liquidacoes, RecorrenciaService recorrencias, ILogger<FinanceiroService> logger)
{
    public record Resultado(bool Ok, string? Erro = null, List<Titulo>? Titulos = null)
    {
        /// <summary>Preenchido quando o lançamento virou uma recorrência.</summary>
        public int? RecorrenciaId { get; init; }
        public static Resultado Falha(string erro) => new(false, erro);
    }

    // ── Cadastros padrão ──────────────────────────────────────────────

    public static readonly (string Nome, GrupoDre Grupo)[] CategoriasReceitaPadrao =
    [
        ("Mensalidades", GrupoDre.ReceitaBruta),
        ("Gestão de tráfego", GrupoDre.ReceitaBruta),
        ("Consultoria", GrupoDre.ReceitaBruta),
        ("Desenvolvimento de sites", GrupoDre.ReceitaBruta),
        ("Serviços de marketing", GrupoDre.ReceitaBruta),
        ("Projetos especiais", GrupoDre.ReceitaBruta),
        ("Outras receitas", GrupoDre.ReceitaBruta),
        ("Receitas financeiras", GrupoDre.ResultadoFinanceiro),
    ];

    public static readonly (string Nome, GrupoDre Grupo)[] CategoriasDespesaPadrao =
    [
        ("Salários e colaboradores", GrupoDre.DespesasOperacionais),
        ("Freelancers", GrupoDre.CustoServicos),
        ("Ferramentas e softwares", GrupoDre.DespesasOperacionais),
        ("Marketing e publicidade", GrupoDre.DespesasComerciais),
        ("Infraestrutura", GrupoDre.DespesasAdministrativas),
        ("Despesas administrativas", GrupoDre.DespesasAdministrativas),
        ("Impostos e taxas", GrupoDre.Deducoes),
        ("Serviços terceirizados", GrupoDre.CustoServicos),
        ("Outras despesas", GrupoDre.DespesasAdministrativas),
        ("Despesas financeiras", GrupoDre.ResultadoFinanceiro),
    ];

    public static readonly string[] CentrosPadrao =
        ["Comercial", "Administrativo", "Operacional", "Design", "Tráfego pago", "Desenvolvimento", "Atendimento", "Produção de conteúdo"];

    /// <summary>Categoria antiga (enum) → categoria nova, por tipo.</summary>
    public static string CategoriaEquivalente(TipoFinanceiro tipo, CategoriaFinanceiro antiga) => tipo == TipoFinanceiro.Entrada
        ? antiga switch
        {
            CategoriaFinanceiro.Mensalidade => "Mensalidades",
            CategoriaFinanceiro.Projeto => "Projetos especiais",
            CategoriaFinanceiro.PagamentoExtra => "Serviços de marketing",
            CategoriaFinanceiro.Anuncio => "Gestão de tráfego",
            _ => "Outras receitas"
        }
        : antiga switch
        {
            CategoriaFinanceiro.Freelancer => "Freelancers",
            CategoriaFinanceiro.Software => "Ferramentas e softwares",
            CategoriaFinanceiro.Anuncio => "Marketing e publicidade",
            CategoriaFinanceiro.Fornecedor => "Serviços terceirizados",
            _ => "Outras despesas"
        };

    /// <summary>
    /// Na primeira vez que a agência usa o financeiro: cria categorias e centros de custo sugeridos
    /// e classifica os lançamentos antigos (categoria enum) nas categorias novas. Idempotente.
    /// </summary>
    public async Task GarantirPadroesAsync(CancellationToken ct = default)
    {
        if (tenant.Modo != ModoTenant.Agencia) return;

        try
        {
            if (!await db.CategoriasFinanceiras.AnyAsync(ct))
            {
                db.CategoriasFinanceiras.AddRange(CategoriasReceitaPadrao.Select(c => new CategoriaFinanceira { Nome = c.Nome, Tipo = TipoFinanceiro.Entrada, GrupoDre = c.Grupo }));
                db.CategoriasFinanceiras.AddRange(CategoriasDespesaPadrao.Select(c => new CategoriaFinanceira { Nome = c.Nome, Tipo = TipoFinanceiro.Saida, GrupoDre = c.Grupo }));
                await db.SaveChangesAsync(ct);
            }
            if (!await db.CentrosCusto.AnyAsync(ct))
            {
                db.CentrosCusto.AddRange(CentrosPadrao.Select(n => new CentroCusto { Nome = n }));
                await db.SaveChangesAsync(ct);
            }
        }
        catch (DbUpdateException ex)
        {
            // Duas requisições simultâneas criando os padrões: o índice único segura a segunda
            logger.LogInformation(ex, "Padrões do financeiro já criados por outra requisição");
            db.ChangeTracker.Clear();
        }

        // Recorrências: gera o que faltar (o worker também gera, mas assim a tela já abre atualizada)
        await recorrencias.GerarAsync(ct: ct);

        if (!await db.Financeiros.AnyAsync(f => f.CategoriaFinanceiraId == null, ct)) return;

        var categorias = await db.CategoriasFinanceiras.AsNoTracking().ToListAsync(ct);
        foreach (var tipo in new[] { TipoFinanceiro.Entrada, TipoFinanceiro.Saida })
        {
            var doTipo = categorias.Where(c => c.Tipo == tipo).ToList();
            if (doTipo.Count == 0) continue;
            foreach (var antiga in Enum.GetValues<CategoriaFinanceiro>())
            {
                var nome = CategoriaEquivalente(tipo, antiga);
                var alvo = doTipo.FirstOrDefault(c => c.Nome == nome)
                           ?? doTipo.FirstOrDefault(c => c.Nome == (tipo == TipoFinanceiro.Entrada ? "Outras receitas" : "Outras despesas"))
                           ?? doTipo.OrderBy(c => c.Id).First();
                await db.Financeiros
                    .Where(f => f.CategoriaFinanceiraId == null && f.Tipo == tipo && f.Categoria == antiga)
                    .ExecuteUpdateAsync(s => s.SetProperty(f => f.CategoriaFinanceiraId, alvo.Id), ct);
            }
        }
    }

    // ── Consulta ──────────────────────────────────────────────────────

    public IQueryable<Titulo> AplicarFiltros(IQueryable<Titulo> q, FiltroTitulos f)
    {
        var hoje = DataFinanceira.Hoje;
        q = q.Where(x => x.Tipo == f.Tipo);

        if (f.De != null || f.Ate != null)
        {
            var d = f.De is { } de ? DataFinanceira.Dia(de) : DateTime.MinValue.ToUniversalTime();
            var a = f.Ate is { } ate ? DataFinanceira.Dia(ate).AddDays(1) : DateTime.MaxValue.ToUniversalTime(); // inclusivo
            q = f.Base switch
            {
                "competencia" => q.Where(x => x.DataCompetencia >= d && x.DataCompetencia < a),
                // Realização: o título entra no período de cada pagamento/recebimento (inclusive parcial) que continua valendo
                "pagamento" => q.Where(x => x.Liquidacoes.Any(l => !l.Estornada && l.Data >= d && l.Data < a)),
                "emissao" => q.Where(x => x.DataEmissao >= d && x.DataEmissao < a),
                _ => q.Where(x => x.DataVencimento >= d && x.DataVencimento < a)
            };
        }

        q = f.Status switch
        {
            "pendentes" => q.Where(x => !x.Cancelado && !x.Pago),
            "aberto" => q.Where(x => !x.Cancelado && !x.Pago && x.DataVencimento >= hoje),
            "parcial" => q.Where(x => !x.Cancelado && !x.Pago && x.ValorPago > 0),
            "vencido" => q.Where(x => !x.Cancelado && !x.Pago && x.DataVencimento < hoje),
            "pago" => q.Where(x => !x.Cancelado && x.Pago),
            "cancelado" => q.Where(x => x.Cancelado),
            "todos" => q,
            _ => q.Where(x => !x.Cancelado)
        };

        if (f.ClienteId is { } cli) q = q.Where(x => x.ClienteId == cli);
        if (f.FornecedorId is { } forn) q = q.Where(x => x.FornecedorId == forn);
        if (f.CategoriaId is { } cat) q = q.Where(x => x.CategoriaFinanceiraId == cat || x.CategoriaFinanceira!.CategoriaPaiId == cat);
        if (f.CentroCustoId is { } cc) q = q.Where(x => x.CentroCustoId == cc);
        if (f.ContaBancariaId is { } conta) q = q.Where(x => x.ContaBancariaId == conta);
        if (f.OrcamentoId is { } orc) q = q.Where(x => x.OrcamentoId == orc);
        if (!string.IsNullOrWhiteSpace(f.Busca))
        {
            var b = f.Busca.Trim().ToLower();
            q = q.Where(x => x.Descricao.ToLower().Contains(b)
                             || (x.NumeroDocumento != null && x.NumeroDocumento.ToLower().Contains(b))
                             || (x.Cliente != null && x.Cliente.NomeEmpresa.ToLower().Contains(b))
                             || (x.Fornecedor != null && x.Fornecedor.Nome.ToLower().Contains(b)));
        }
        return q;
    }

    public async Task<PaginaTitulos> ListarAsync(FiltroTitulos f, CancellationToken ct = default)
    {
        f.PorPagina = Math.Clamp(f.PorPagina, 10, 100);
        f.Pagina = Math.Max(1, f.Pagina);
        var hoje = DataFinanceira.Hoje;

        var filtrada = AplicarFiltros(db.Financeiros.AsNoTracking(), f);

        // Totais calculados no banco sobre todo o filtro (não só a página)
        var totais = await filtrada
            .GroupBy(_ => 1)
            .Select(g => new
            {
                // Em aberto e vencido: só o que falta (descontadas as liquidações parciais)
                Aberto = g.Where(x => !x.Cancelado && !x.Pago).Sum(x => x.Valor - x.Desconto + x.Juros - x.ValorPago),
                Vencido = g.Where(x => !x.Cancelado && !x.Pago && x.DataVencimento < hoje).Sum(x => x.Valor - x.Desconto + x.Juros - x.ValorPago),
                QtdVencidos = g.Count(x => !x.Cancelado && !x.Pago && x.DataVencimento < hoje),
                Liquidado = g.Where(x => !x.Cancelado).Sum(x => x.ValorPago),
                Geral = g.Where(x => !x.Cancelado).Sum(x => x.Valor - x.Desconto + x.Juros),
                Qtd = g.Count()
            })
            .FirstOrDefaultAsync(ct);

        var desc = f.Ordem.EndsWith("_desc");
        IOrderedQueryable<Titulo> ordenada = f.Ordem.Replace("_desc", "") switch
        {
            "competencia" => desc ? filtrada.OrderByDescending(x => x.DataCompetencia) : filtrada.OrderBy(x => x.DataCompetencia),
            "valor" => desc ? filtrada.OrderByDescending(x => x.Valor - x.Desconto + x.Juros) : filtrada.OrderBy(x => x.Valor - x.Desconto + x.Juros),
            "descricao" => desc ? filtrada.OrderByDescending(x => x.Descricao) : filtrada.OrderBy(x => x.Descricao),
            "pagamento" => desc ? filtrada.OrderByDescending(x => x.DataPagamento) : filtrada.OrderBy(x => x.DataPagamento),
            _ => desc ? filtrada.OrderByDescending(x => x.DataVencimento) : filtrada.OrderBy(x => x.DataVencimento)
        };

        var total = totais?.Qtd ?? 0;
        var paginas = Math.Max(1, (int)Math.Ceiling(total / (double)f.PorPagina));
        if (f.Pagina > paginas) f.Pagina = paginas;

        var itens = await ordenada.ThenBy(x => x.Id)
            .Include(x => x.Cliente).Include(x => x.Fornecedor).Include(x => x.Responsavel)
            .Include(x => x.CategoriaFinanceira!).ThenInclude(c => c.CategoriaPai)
            .Include(x => x.CentroCusto).Include(x => x.ContaBancaria)
            .Skip((f.Pagina - 1) * f.PorPagina).Take(f.PorPagina)
            .ToListAsync(ct);

        var resumo = new ResumoTitulos(totais?.Aberto ?? 0, totais?.Vencido ?? 0, totais?.QtdVencidos ?? 0,
            totais?.Liquidado ?? 0, totais?.Geral ?? 0, total);
        return new PaginaTitulos(itens, total, f.Pagina, f.PorPagina, resumo);
    }

    public Task<Titulo?> ObterAsync(int id, CancellationToken ct = default) =>
        db.Financeiros
            .Include(x => x.Cliente).Include(x => x.Fornecedor).Include(x => x.Responsavel).Include(x => x.CriadoPor)
            .Include(x => x.CategoriaFinanceira!).ThenInclude(c => c.CategoriaPai)
            .Include(x => x.CentroCusto).Include(x => x.ContaBancaria).Include(x => x.Contrato)
            .Include(x => x.Historico.OrderByDescending(h => h.Quando))
            .Include(x => x.Anexos.OrderBy(a => a.CriadoEm))
            .Include(x => x.Liquidacoes.OrderBy(l => l.Data).ThenBy(l => l.Id)).ThenInclude(l => l.ContaBancaria)
            .Include(x => x.Recorrencia).Include(x => x.Orcamento)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id, ct);

    // ── Validação ─────────────────────────────────────────────────────

    private record Valores(decimal Valor, decimal Desconto, decimal Juros);

    private async Task<(Valores? v, List<string> erros)> ValidarAsync(LancamentoForm form, Titulo? atual, CancellationToken ct)
    {
        var erros = new List<string>();
        if (string.IsNullOrWhiteSpace(form.Descricao)) erros.Add("Informe a descrição.");
        else if (form.Descricao.Trim().Length > 300) erros.Add("A descrição pode ter no máximo 300 caracteres.");

        if (!Dinheiro.TryParse(form.Valor, out var valor) || valor <= 0) erros.Add("Informe um valor maior que zero.");
        decimal desconto = 0, juros = 0;
        if (!string.IsNullOrWhiteSpace(form.Desconto) && (!Dinheiro.TryParse(form.Desconto, out desconto) || desconto < 0)) erros.Add("Desconto inválido.");
        if (!string.IsNullOrWhiteSpace(form.Juros) && (!Dinheiro.TryParse(form.Juros, out juros) || juros < 0)) erros.Add("Juros inválidos.");
        if (valor > 0 && desconto > valor) erros.Add("O desconto não pode ser maior que o valor original.");
        if (valor > 999_999_999m) erros.Add("Valor acima do limite permitido.");

        if (form.DataVencimento == null) erros.Add("Informe a data de vencimento.");
        if (form.DataCompetencia == null) erros.Add("Informe a data de competência.");
        if (form.NumeroDocumento?.Length > 60) erros.Add("O número do documento pode ter no máximo 60 caracteres.");

        // Cadastros: precisam existir na agência (filtro global) e, quando novos ou trocados, estar ativos
        if (form.CategoriaFinanceiraId is not { } catId) erros.Add("Selecione a categoria financeira.");
        else
        {
            var cat = await db.CategoriasFinanceiras.AsNoTracking().FirstOrDefaultAsync(c => c.Id == catId, ct);
            if (cat == null) erros.Add("Categoria não encontrada.");
            else if (cat.Tipo != form.Tipo) erros.Add(form.Tipo == TipoFinanceiro.Entrada ? "Use uma categoria de receita." : "Use uma categoria de despesa.");
            else if (!cat.Ativa && atual?.CategoriaFinanceiraId != catId) erros.Add("A categoria selecionada está desativada.");
        }
        if (form.CentroCustoId is { } ccId)
        {
            var cc = await db.CentrosCusto.AsNoTracking().FirstOrDefaultAsync(c => c.Id == ccId, ct);
            if (cc == null) erros.Add("Centro de custo não encontrado.");
            else if (!cc.Ativo && atual?.CentroCustoId != ccId) erros.Add("O centro de custo selecionado está desativado.");
        }
        if (form.FornecedorId is { } fornId)
        {
            var forn = await db.Fornecedores.AsNoTracking().FirstOrDefaultAsync(c => c.Id == fornId, ct);
            if (forn == null) erros.Add("Fornecedor não encontrado.");
            else if (!forn.Ativo && atual?.FornecedorId != fornId) erros.Add("O fornecedor selecionado está desativado.");
        }
        if (form.ClienteId is { } cliId && !await db.Clientes.AnyAsync(c => c.Id == cliId, ct)) erros.Add("Cliente não encontrado.");
        if (form.ContratoId is { } ctrId)
        {
            var contrato = await db.Contratos.AsNoTracking().FirstOrDefaultAsync(c => c.Id == ctrId, ct);
            if (contrato == null) erros.Add("Contrato não encontrado.");
            else if (form.ClienteId != null && contrato.ClienteId != form.ClienteId) erros.Add("O contrato selecionado é de outro cliente.");
        }
        if (form.ContaBancariaId is { } contaId)
        {
            var conta = await db.ContasBancarias.AsNoTracking().FirstOrDefaultAsync(c => c.Id == contaId, ct);
            if (conta == null) erros.Add("Conta bancária não encontrada.");
            else if (!conta.Ativa && atual?.ContaBancariaId != contaId) erros.Add("A conta bancária selecionada está desativada.");
        }
        if (form.OrcamentoId is { } orcId)
        {
            var orc = await db.Orcamentos.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orcId, ct);
            if (orc == null) erros.Add("Projeto/campanha não encontrado.");
            else if (orc.Encerrado && atual?.OrcamentoId != orcId) erros.Add("O projeto/campanha selecionado está concluído ou cancelado.");
            else if (orc.ClienteId != null && form.ClienteId != null && orc.ClienteId != form.ClienteId) erros.Add("O projeto/campanha selecionado é de outro cliente.");
        }
        if (!string.IsNullOrEmpty(form.ResponsavelId)
            && !await db.Users.AnyAsync(u => u.Id == form.ResponsavelId && u.AgenciaId == tenant.AgenciaId, ct))
            erros.Add("Responsável não encontrado.");

        if (atual == null)
        {
            if (form.Modo == "fixo") form.Modo = "recorrente";
            if (form.Modo is not ("normal" or "parcelado" or "recorrente")) erros.Add("Modo de lançamento inválido.");
            if (form.Modo == "parcelado" && form.NumeroParcelas is < 2 or > 120) erros.Add("O parcelamento deve ter de 2 a 120 parcelas.");
            if (form.Modo == "recorrente" && !form.SemTermino && form.MesesFixa is < 2 or > 120) erros.Add("A recorrência deve ter de 2 a 120 lançamentos (ou marque \"sem término\").");
            if (form.Modo == "recorrente" && !RecorrenciaService.Intervalos.Contains(form.IntervaloMeses)) erros.Add("Frequência inválida.");
            if (form.Modo == "recorrente" && form.OrcamentoId != null) erros.Add("Lançamentos recorrentes ainda não podem ser vinculados a um projeto/campanha: vincule cada título gerado, se precisar.");
            if (form.Modo != "normal" && (desconto > 0 || juros > 0)) erros.Add("Desconto e juros são informados em cada parcela, depois de criadas.");
            if (form.JaPago)
            {
                if (form.Modo != "normal") erros.Add("Só é possível registrar como já liquidado um lançamento único.");
                if (form.DataPagamento == null) erros.Add("Informe a data do pagamento/recebimento.");
                else if (DataFinanceira.Dia(form.DataPagamento.Value) > DataFinanceira.Hoje) erros.Add("A data do pagamento/recebimento não pode ser futura.");
                if (form.ContaBancariaId == null) erros.Add("Informe a conta bancária usada no pagamento/recebimento.");
            }
        }

        return (erros.Count == 0 ? new Valores(valor, desconto, juros) : null, erros);
    }

    // ── Criação ───────────────────────────────────────────────────────

    public async Task<Resultado> CriarAsync(LancamentoForm form, Usuario? usuario, CancellationToken ct = default)
    {
        var (v, erros) = await ValidarAsync(form, null, ct);
        if (v == null) return Resultado.Falha(string.Join(" ", erros));

        var emissao = form.DataEmissao is { } e ? DataFinanceira.Dia(e) : (DateTime?)null;
        var competencia = DataFinanceira.Dia(form.DataCompetencia!.Value);
        var vencimento = DataFinanceira.Dia(form.DataVencimento!.Value);
        var agora = DateTime.UtcNow;

        Titulo Base() => new()
        {
            Tipo = form.Tipo,
            Descricao = form.Descricao.Trim(),
            Categoria = CategoriaFinanceiro.Outros,
            CategoriaFinanceiraId = form.CategoriaFinanceiraId,
            CentroCustoId = form.CentroCustoId,
            ClienteId = form.ClienteId,
            FornecedorId = form.FornecedorId,
            ContratoId = form.ContratoId,
            OrcamentoId = form.OrcamentoId,
            ContaBancariaId = form.ContaBancariaId,
            FormaPagamento = form.FormaPagamento,
            NumeroDocumento = Vazio(form.NumeroDocumento),
            ResponsavelId = Vazio(form.ResponsavelId),
            Observacoes = Vazio(form.Observacoes),
            DataEmissao = emissao,
            DataCompetencia = competencia,
            DataVencimento = vencimento,
            CriadoPorId = usuario?.Id,
            CriadoEm = agora,
            AtualizadoEm = agora,
        };

        var titulos = new List<Titulo>();
        if (form.Modo == "parcelado")
        {
            var n = form.NumeroParcelas;
            var grupo = Guid.NewGuid();
            var parcela = Math.Round(v.Valor / n, 2, MidpointRounding.AwayFromZero);
            for (var i = 1; i <= n; i++)
            {
                var t = Base();
                t.Descricao = $"{t.Descricao} ({i}/{n})";
                // A última parcela absorve a diferença de arredondamento: a soma é sempre o valor total
                t.Valor = i == n ? v.Valor - parcela * (n - 1) : parcela;
                t.DataVencimento = DataFinanceira.SomarMeses(vencimento, i - 1);
                // Uma compra/venda parcelada pertence economicamente a uma única competência
                t.Parcelado = true; t.NumeroParcelas = n; t.ParcelaAtual = i; t.GrupoParcelamentoId = grupo;
                titulos.Add(t);
            }
        }
        else if (form.Modo == "recorrente")
        {
            // Receita/despesa fixa vira uma recorrência: cada mês tem a sua competência e os títulos são gerados com antecedência
            var inicio = DataFinanceira.InicioMes(competencia.Year, competencia.Month);
            var meses = (vencimento.Year - competencia.Year) * 12 + vencimento.Month - competencia.Month;
            var rec = await recorrencias.SalvarAsync(new RecorrenciaForm
            {
                Tipo = form.Tipo, Descricao = form.Descricao, Valor = form.Valor, IntervaloMeses = form.IntervaloMeses,
                InicioCompetencia = inicio,
                FimCompetencia = form.SemTermino ? null : inicio.AddMonths((form.MesesFixa - 1) * form.IntervaloMeses),
                DiaVencimento = vencimento.Day, MesesAposCompetencia = Math.Clamp(meses, 0, 12),
                CategoriaFinanceiraId = form.CategoriaFinanceiraId, CentroCustoId = form.CentroCustoId, ClienteId = form.ClienteId,
                FornecedorId = form.FornecedorId, ContratoId = form.ContratoId, ContaBancariaId = form.ContaBancariaId,
                FormaPagamento = form.FormaPagamento, ResponsavelId = form.ResponsavelId, Observacoes = form.Observacoes
            }, usuario, ct);
            if (!rec.Ok) return Resultado.Falha(rec.Erro!);
            var gerados = await db.Financeiros.Where(f => f.RecorrenciaId == rec.Recorrencia!.Id).OrderBy(f => f.DataCompetencia).ToListAsync(ct);
            return new Resultado(true, null, gerados) { RecorrenciaId = rec.Recorrencia!.Id };
        }
        else
        {
            var t = Base();
            t.Valor = v.Valor; t.Desconto = v.Desconto; t.Juros = v.Juros;
            titulos.Add(t);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Financeiros.AddRange(titulos);
        await db.SaveChangesAsync(ct);
        foreach (var t in titulos)
            Historico(t, usuario, "Criado", $"{Dinheiro.Formatar(t.ValorTotal)} · competência {t.DataCompetencia:dd/MM/yyyy} · vencimento {t.DataVencimento:dd/MM/yyyy}");
        await db.SaveChangesAsync(ct);
        if (form.JaPago)
        {
            // Já liquidado: uma liquidação de verdade (com movimentação bancária), na mesma transação
            var t = titulos[0];
            var r = await liquidacoes.LiquidarAsync(new LiquidacaoService.Pedido(t.Id, form.DataPagamento!.Value, form.ContaBancariaId!.Value, form.FormaPagamento), usuario, ct);
            if (!r.Ok)
            {
                await tx.RollbackAsync(CancellationToken.None);
                db.ChangeTracker.Clear();
                return Resultado.Falha(r.Erro!);
            }
        }
        await tx.CommitAsync(ct);
        return new Resultado(true, null, titulos);
    }

    // ── Edição ────────────────────────────────────────────────────────

    public async Task<Resultado> AtualizarAsync(LancamentoForm form, Usuario? usuario, CancellationToken ct = default)
    {
        var t = await db.Financeiros.Include(x => x.CategoriaFinanceira).FirstOrDefaultAsync(x => x.Id == form.Id, ct);
        if (t == null) return Resultado.Falha("Lançamento não encontrado.");
        if (t.Cancelado) return Resultado.Falha("Lançamento cancelado não pode ser editado.");
        if (form.Versao != null && form.Versao != t.Versao)
            return Resultado.Falha("Este lançamento foi alterado por outra pessoa enquanto você editava. Abra-o de novo para ver a versão atual.");

        form.Tipo = t.Tipo; // o tipo nunca muda
        var (v, erros) = await ValidarAsync(form, t, ct);
        if (v == null) return Resultado.Falha(string.Join(" ", erros));

        var mudancas = new List<string>();
        void Mudar<T>(string campo, T antes, T depois, Action aplicar, Func<T, string>? fmt = null)
        {
            if (EqualityComparer<T>.Default.Equals(antes, depois)) return;
            fmt ??= x => x?.ToString() ?? "—";
            mudancas.Add($"{campo}: {fmt(antes)} → {fmt(depois)}");
            aplicar();
        }
        string D(DateTime? d) => d?.ToString("dd/MM/yyyy") ?? "—";

        var competencia = DataFinanceira.Dia(form.DataCompetencia!.Value);
        var vencimento = DataFinanceira.Dia(form.DataVencimento!.Value);
        var emissao = form.DataEmissao is { } e ? DataFinanceira.Dia(e) : (DateTime?)null;

        if (t.Pago || t.ValorPago > 0)
        {
            // Com pagamento/recebimento (total ou parcial): os campos que formam o valor realizado ficam travados
            if (v.Valor != t.Valor || v.Desconto != t.Desconto || v.Juros != t.Juros || vencimento != t.DataVencimento
                || form.ContaBancariaId != t.ContaBancariaId || form.FormaPagamento != t.FormaPagamento)
                return Resultado.Falha("Lançamento com pagamento/recebimento registrado: valor, desconto, juros, vencimento, conta e forma de pagamento não podem ser alterados. Estorne os pagamentos antes, se precisar corrigir.");
        }
        else
        {
            Mudar("Valor", t.Valor, v.Valor, () => t.Valor = v.Valor, Dinheiro.Formatar);
            Mudar("Desconto", t.Desconto, v.Desconto, () => t.Desconto = v.Desconto, Dinheiro.Formatar);
            Mudar("Juros", t.Juros, v.Juros, () => t.Juros = v.Juros, Dinheiro.Formatar);
            Mudar("Vencimento", t.DataVencimento, vencimento, () => t.DataVencimento = vencimento, d => D(d));
            Mudar("Conta bancária", t.ContaBancariaId, form.ContaBancariaId, () => t.ContaBancariaId = form.ContaBancariaId);
            Mudar("Forma de pagamento", t.FormaPagamento, form.FormaPagamento, () => t.FormaPagamento = form.FormaPagamento,
                f => f is { } x ? TextosFinanceiro.Forma(x) : "—");
        }

        Mudar("Descrição", t.Descricao, form.Descricao.Trim(), () => t.Descricao = form.Descricao.Trim());
        Mudar("Competência", t.DataCompetencia, competencia, () => t.DataCompetencia = competencia, d => D(d));
        Mudar("Emissão", t.DataEmissao, emissao, () => t.DataEmissao = emissao, D);
        Mudar("Categoria", t.CategoriaFinanceiraId, form.CategoriaFinanceiraId, () => t.CategoriaFinanceiraId = form.CategoriaFinanceiraId);
        Mudar("Centro de custo", t.CentroCustoId, form.CentroCustoId, () => t.CentroCustoId = form.CentroCustoId);
        Mudar("Cliente", t.ClienteId, form.ClienteId, () => t.ClienteId = form.ClienteId);
        Mudar("Fornecedor", t.FornecedorId, form.FornecedorId, () => t.FornecedorId = form.FornecedorId);
        Mudar("Contrato", t.ContratoId, form.ContratoId, () => t.ContratoId = form.ContratoId);
        Mudar("Projeto/campanha", t.OrcamentoId, form.OrcamentoId, () => t.OrcamentoId = form.OrcamentoId);
        Mudar("Nº documento", t.NumeroDocumento, Vazio(form.NumeroDocumento), () => t.NumeroDocumento = Vazio(form.NumeroDocumento));
        Mudar("Responsável", t.ResponsavelId, Vazio(form.ResponsavelId), () => t.ResponsavelId = Vazio(form.ResponsavelId));
        Mudar("Observações", t.Observacoes, Vazio(form.Observacoes), () => t.Observacoes = Vazio(form.Observacoes), _ => "(texto)");

        if (mudancas.Count == 0) return new Resultado(true, null, [t]);

        Historico(t, usuario, "Editado", string.Join("; ", mudancas));
        return await SalvarComVersaoAsync(t, ct);
    }

    // ── Cancelamento e exclusão (pagamentos e estornos ficam no LiquidacaoService) ──

    public async Task<Resultado> CancelarAsync(int id, string? motivo, Usuario? usuario, CancellationToken ct = default)
    {
        var t = await db.Financeiros.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t == null) return Resultado.Falha("Lançamento não encontrado.");
        if (t.Cancelado) return Resultado.Falha("Este lançamento já está cancelado.");
        if (t.Pago || t.ValorPago > 0) return Resultado.Falha("Lançamento com pagamento/recebimento registrado não pode ser cancelado. Estorne os pagamentos antes.");
        if (string.IsNullOrWhiteSpace(motivo)) return Resultado.Falha("Informe o motivo do cancelamento.");

        t.Cancelado = true;
        t.CanceladoEm = DateTime.UtcNow;
        t.CanceladoPorId = usuario?.Id;
        t.MotivoCancelamento = motivo.Trim().Length > 500 ? motivo.Trim()[..500] : motivo.Trim();
        Historico(t, usuario, "Cancelado", t.MotivoCancelamento);
        var r = await SalvarComVersaoAsync(t, ct);
        // Conta a pagar de comissões cancelada: as comissões voltam a ficar aprovadas, prontas para outro lançamento
        if (r.Ok) await ComissaoService.LiberarDoTituloAsync(db, id, ct);
        return r;
    }

    public async Task<Resultado> ReativarAsync(int id, Usuario? usuario, CancellationToken ct = default)
    {
        var t = await db.Financeiros.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t == null) return Resultado.Falha("Lançamento não encontrado.");
        if (!t.Cancelado) return Resultado.Falha("Este lançamento não está cancelado.");
        t.Cancelado = false;
        t.CanceladoEm = null; t.CanceladoPorId = null;
        Historico(t, usuario, "Reativado", $"Cancelamento anterior: {t.MotivoCancelamento}");
        t.MotivoCancelamento = null;
        return await SalvarComVersaoAsync(t, ct);
    }

    /// <summary>
    /// Exclusão física só para títulos que nunca foram liquidados (inclusive estornados).
    /// Os demais devem ser cancelados, para manter a rastreabilidade.
    /// </summary>
    public async Task<Resultado> ExcluirAsync(int id, CancellationToken ct = default)
    {
        var t = await db.Financeiros.Include(x => x.Anexos).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t == null) return Resultado.Falha("Lançamento não encontrado.");
        if (t.Pago || t.ValorPago > 0 || await db.LiquidacoesFinanceiras.AnyAsync(l => l.FinanceiroId == id, ct)
            || await db.HistoricosFinanceiros.AnyAsync(h => h.FinanceiroId == id && h.Acao == "Baixa", ct))
            return Resultado.Falha("Este lançamento já teve pagamento/recebimento e não pode ser excluído. Use \"Cancelar\".");
        if (t.RecorrenciaId != null)
            return Resultado.Falha("Lançamento gerado por recorrência não é excluído (seria gerado de novo). Use \"Cancelar\".");

        var chaves = t.Anexos.Select(a => a.ChaveArmazenamento).ToList();
        await ComissaoService.LiberarDoTituloAsync(db, id, ct);
        db.AnexosFinanceiros.RemoveRange(t.Anexos);
        db.Financeiros.Remove(t);
        await db.SaveChangesAsync(ct);
        foreach (var chave in chaves)
        {
            try { await arquivos.Armazenamento.ExcluirAsync(chave, ct); }
            catch (Exception ex) { logger.LogWarning(ex, "Falha ao apagar anexo financeiro {Chave}", chave); }
        }
        return new Resultado(true, null, [t]);
    }

    // ── Anexos ────────────────────────────────────────────────────────

    public static readonly string[] ExtensoesAnexo = [".pdf", ".png", ".jpg", ".jpeg", ".webp", ".xml", ".txt", ".csv", ".xlsx", ".xls", ".docx", ".doc", ".zip"];
    public const long TamanhoMaximoAnexo = 15L * 1024 * 1024;

    public async Task<Resultado> AnexarAsync(int id, IFormFile? arquivo, Usuario? usuario, CancellationToken ct = default)
    {
        var t = await db.Financeiros.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t == null || tenant.AgenciaId is not int agencia) return Resultado.Falha("Lançamento não encontrado.");
        if (arquivo == null) return Resultado.Falha("Selecione um arquivo.");

        var extensoes = ExtensoesAnexo.Where(e => e != ".xml").ToArray(); // o validador não reconhece XML
        var r = await arquivos.GravarAsync(arquivo, ext => $"agencies/{agencia}/finance/{DateTime.UtcNow:yyyy}/{DateTime.UtcNow:MM}/{Guid.NewGuid():N}{ext}",
            extensoes, TamanhoMaximoAnexo, ct);
        if (r.Arquivo is not { } g) return Resultado.Falha(r.Erro ?? "Arquivo inválido.");

        db.AnexosFinanceiros.Add(new AnexoFinanceiro
        {
            FinanceiroId = t.Id, NomeOriginal = g.NomeSeguro, ChaveArmazenamento = g.Chave, Provedor = g.Provedor,
            TipoMime = g.Mime, TamanhoBytes = g.Tamanho, HashSha256 = g.HashSha256, EnviadoPorId = usuario?.Id
        });
        Historico(t, usuario, "Anexo adicionado", g.NomeSeguro);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await arquivos.Armazenamento.ExcluirAsync(g.Chave, CancellationToken.None);
            throw;
        }
        return new Resultado(true, null, [t]);
    }

    public async Task<Resultado> RemoverAnexoAsync(int anexoId, Usuario? usuario, CancellationToken ct = default)
    {
        var a = await db.AnexosFinanceiros.Include(x => x.Financeiro).FirstOrDefaultAsync(x => x.Id == anexoId, ct);
        if (a?.Financeiro == null) return Resultado.Falha("Anexo não encontrado.");
        if (a.Financeiro.Pago || a.Financeiro.ValorPago > 0) return Resultado.Falha("Comprovantes de lançamentos com pagamento/recebimento não podem ser removidos.");
        db.AnexosFinanceiros.Remove(a);
        Historico(a.Financeiro, usuario, "Anexo removido", a.NomeOriginal);
        await db.SaveChangesAsync(ct);
        try { await arquivos.Armazenamento.ExcluirAsync(a.ChaveArmazenamento, ct); }
        catch (Exception ex) { logger.LogWarning(ex, "Falha ao apagar anexo financeiro {Chave}", a.ChaveArmazenamento); }
        return new Resultado(true, null, [a.Financeiro]);
    }

    // ── Apoio ─────────────────────────────────────────────────────────

    private void Historico(Titulo t, Usuario? usuario, string acao, string? detalhes) =>
        HistoricoTitulo.Registrar(db, t, usuario, acao, detalhes);

    private async Task<Resultado> SalvarComVersaoAsync(Titulo t, CancellationToken ct)
    {
        t.Versao = Guid.NewGuid();
        t.AtualizadoEm = DateTime.UtcNow;
        try
        {
            await db.SaveChangesAsync(ct);
            return new Resultado(true, null, [t]);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Resultado.Falha("Este lançamento foi alterado por outra operação ao mesmo tempo. Atualize a página e tente de novo.");
        }
    }

    private static string? Vazio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>Trilha de alterações de um título, compartilhada pelos serviços do financeiro.</summary>
public static class HistoricoTitulo
{
    public static void Registrar(ApplicationDbContext db, Titulo t, Usuario? usuario, string acao, string? detalhes)
    {
        var h = new HistoricoFinanceiro
        {
            Financeiro = t, Acao = acao, UsuarioId = usuario?.Id, UsuarioNome = usuario?.NomeCompleto,
            Detalhes = detalhes is { Length: > 4000 } ? detalhes[..4000] : detalhes, Quando = DateTime.UtcNow
        };
        if (t.Id > 0) h.FinanceiroId = t.Id;
        db.HistoricosFinanceiros.Add(h);
    }
}
