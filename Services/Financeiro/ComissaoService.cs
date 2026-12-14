using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Tenancy;
using AgenciaOS.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Services.Financeiro;

using Titulo = AgenciaOS.Models.Financeiro;

/// <summary>
/// Comissões sobre recebimentos. A apuração lê as liquidações de contas a receber e grava uma comissão por
/// (regra, recebimento); o índice único garante que apurar de novo, ou duas apurações simultâneas, não duplicam.
/// Base de cálculo: valor recebido do principal (sem juros e já descontado o desconto concedido).
/// </summary>
public class ComissaoService(ApplicationDbContext db, ITenantContext tenant, ILogger<ComissaoService> logger)
{
    public record Resultado(bool Ok, string? Erro = null, int Quantidade = 0, int? Id = null)
    {
        public static Resultado Falha(string erro) => new(false, erro);
    }

    public const string NomeCategoria = "Comissões";
    public const string MotivoEstorno = "Recebimento estornado";

    // ── Apuração ──────────────────────────────────────────────────────

    /// <summary>Grava as comissões que faltam e trata os recebimentos estornados. Idempotente.</summary>
    public async Task<int> ApurarAsync(CancellationToken ct = default)
    {
        if (tenant.Modo != ModoTenant.Agencia) return 0;
        var novas = 0;

        var regras = await db.RegrasComissao.AsNoTracking().Where(r => r.Ativa).ToListAsync(ct);
        foreach (var r in regras)
        {
            var regraId = r.Id;
            var inicio = r.DataInicio;
            var q = db.LiquidacoesFinanceiras.AsNoTracking()
                .Where(l => !l.Estornada && l.Financeiro!.Tipo == TipoFinanceiro.Entrada && !l.Financeiro.Cancelado && l.Data >= inicio)
                .Where(l => !db.Comissoes.Any(c => c.RegraComissaoId == regraId && c.LiquidacaoId == l.Id && !c.Ajuste));
            if (r.DataFim is { } fim)
            {
                var limite = fim.AddDays(1);
                q = q.Where(l => l.Data < limite);
            }
            if (r.ClienteId is { } cli) q = q.Where(l => l.Financeiro!.ClienteId == cli);
            if (r.ContratoId is { } ctr) q = q.Where(l => l.Financeiro!.ContratoId == ctr);
            if (r.OrcamentoId is { } orc) q = q.Where(l => l.Financeiro!.OrcamentoId == orc);
            if (r.CategoriaFinanceiraId is { } cat)
                q = q.Where(l => l.Financeiro!.CategoriaFinanceiraId == cat || l.Financeiro.CategoriaFinanceira!.CategoriaPaiId == cat);

            var recebimentos = await q.OrderBy(l => l.Id)
                .Select(l => new { l.Id, l.FinanceiroId, l.Data, Base = l.ValorPrincipal - l.Desconto })
                .Take(5000).ToListAsync(ct);
            foreach (var l in recebimentos)
            {
                var valor = Math.Round(l.Base * r.Percentual / 100m, 2, MidpointRounding.AwayFromZero);
                if (valor <= 0) continue;
                db.Comissoes.Add(new Comissao
                {
                    RegraComissaoId = r.Id, UsuarioId = r.UsuarioId, LiquidacaoId = l.Id, FinanceiroId = l.FinanceiroId,
                    DataReferencia = l.Data, ValorBase = l.Base, Percentual = r.Percentual, Valor = valor
                });
                novas++;
            }
        }
        if (!await GravarAsync(ct)) return 0;

        // Recebimentos estornados: cancela o que ainda não foi lançado; o que já virou conta a pagar ganha um ajuste negativo
        var estornadas = await db.Comissoes.Include(c => c.Liquidacao)
            .Where(c => !c.Ajuste && c.Status != StatusComissao.Cancelada && c.Liquidacao!.Estornada)
            .ToListAsync(ct);
        foreach (var c in estornadas)
        {
            if (c.Status == StatusComissao.Lancada)
            {
                var temAjuste = await db.Comissoes.AnyAsync(a => a.RegraComissaoId == c.RegraComissaoId && a.LiquidacaoId == c.LiquidacaoId && a.Ajuste, ct);
                if (temAjuste) continue;
                db.Comissoes.Add(new Comissao
                {
                    RegraComissaoId = c.RegraComissaoId, UsuarioId = c.UsuarioId, LiquidacaoId = c.LiquidacaoId, FinanceiroId = c.FinanceiroId,
                    DataReferencia = c.Liquidacao!.EstornadaEm is { } em ? DataFinanceira.Dia(em) : DataFinanceira.Hoje,
                    ValorBase = -c.ValorBase, Percentual = c.Percentual, Valor = -c.Valor, Ajuste = true
                });
            }
            else
            {
                c.Status = StatusComissao.Cancelada;
                c.CanceladaEm = DateTime.UtcNow;
                c.MotivoCancelamento = MotivoEstorno;
            }
        }
        if (!await GravarAsync(ct)) return novas;
        // Ajuste ainda não lançado cuja comissão original acabou cancelada (a conta a pagar dela foi cancelada): não há o que descontar
        var ajustesSemOrigem = await db.Comissoes
            .Where(a => a.Ajuste && (a.Status == StatusComissao.Pendente || a.Status == StatusComissao.Aprovada)
                        && db.Comissoes.Any(o => !o.Ajuste && o.RegraComissaoId == a.RegraComissaoId && o.LiquidacaoId == a.LiquidacaoId && o.Status == StatusComissao.Cancelada))
            .ToListAsync(ct);
        foreach (var a in ajustesSemOrigem)
        {
            a.Status = StatusComissao.Cancelada;
            a.CanceladaEm = DateTime.UtcNow;
            a.MotivoCancelamento = "Comissão original cancelada";
        }
        await GravarAsync(ct);
        return novas;
    }

    private async Task<bool> GravarAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex)
        {
            // Outra apuração simultânea gravou primeiro (índice único): a próxima abertura completa o que faltar
            logger.LogInformation(ex, "Apuração de comissões concorrente");
            db.ChangeTracker.Clear();
            return false;
        }
    }

    // ── Aprovação, cancelamento e pagamento ───────────────────────────

    public async Task<Resultado> AprovarAsync(int[] ids, Usuario? usuario, CancellationToken ct = default)
    {
        if (ids is not { Length: > 0 }) return Resultado.Falha("Selecione ao menos uma comissão.");
        var agora = DateTime.UtcNow;
        var uid = usuario?.Id;
        var n = await db.Comissoes.Where(c => ids.Contains(c.Id) && c.Status == StatusComissao.Pendente)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, StatusComissao.Aprovada)
                .SetProperty(c => c.AprovadaEm, agora).SetProperty(c => c.AprovadaPorId, uid), ct);
        return n == 0 ? Resultado.Falha("Nenhuma das comissões selecionadas estava pendente.") : new Resultado(true, null, n);
    }

    public async Task<Resultado> CancelarAsync(int[] ids, string? motivo, CancellationToken ct = default)
    {
        if (ids is not { Length: > 0 }) return Resultado.Falha("Selecione ao menos uma comissão.");
        if (string.IsNullOrWhiteSpace(motivo)) return Resultado.Falha("Informe o motivo do cancelamento.");
        var m = motivo.Trim().Length > 500 ? motivo.Trim()[..500] : motivo.Trim();
        var agora = DateTime.UtcNow;
        var n = await db.Comissoes.Where(c => ids.Contains(c.Id) && (c.Status == StatusComissao.Pendente || c.Status == StatusComissao.Aprovada))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, StatusComissao.Cancelada)
                .SetProperty(c => c.CanceladaEm, agora).SetProperty(c => c.MotivoCancelamento, m), ct);
        return n == 0 ? Resultado.Falha("Comissão já lançada não pode ser cancelada: cancele a conta a pagar gerada.") : new Resultado(true, null, n);
    }

    /// <summary>
    /// Gera uma conta a pagar com as comissões aprovadas selecionadas (de um mesmo colaborador) e marca-as como lançadas,
    /// tudo na mesma transação. Ajustes negativos entram descontando.
    /// </summary>
    public async Task<Resultado> LancarPagamentoAsync(int[] ids, DateTime? vencimento, DateTime? competencia, int? contaBancariaId,
        Usuario? usuario, CancellationToken ct = default)
    {
        if (ids is not { Length: > 0 }) return Resultado.Falha("Selecione ao menos uma comissão aprovada.");
        if (vencimento == null) return Resultado.Falha("Informe o vencimento do pagamento.");
        var lista = await db.Comissoes.Include(c => c.Usuario).Where(c => ids.Contains(c.Id)).ToListAsync(ct);
        if (lista.Count != ids.Distinct().Count() || lista.Any(c => c.Status != StatusComissao.Aprovada))
            return Resultado.Falha("Só comissões aprovadas (e ainda não lançadas) podem ser pagas.");
        if (lista.Select(c => c.UsuarioId).Distinct().Count() > 1)
            return Resultado.Falha("Selecione comissões de um único colaborador por pagamento.");
        var total = lista.Sum(c => c.Valor);
        if (total <= 0) return Resultado.Falha("O total selecionado precisa ser maior que zero (os ajustes de estorno descontam do valor).");
        if (contaBancariaId is { } contaId && !await db.ContasBancarias.AnyAsync(c => c.Id == contaId && c.Ativa, ct))
            return Resultado.Falha("Conta bancária não encontrada ou desativada.");

        var categoria = await CategoriaComissoesAsync(ct);
        var beneficiario = lista[0].Usuario;
        var venc = DataFinanceira.Dia(vencimento.Value);
        var comp = DataFinanceira.Dia(competencia ?? DataFinanceira.Hoje);
        var agora = DateTime.UtcNow;
        var periodo = $"{lista.Min(c => c.DataReferencia):dd/MM/yyyy} a {lista.Max(c => c.DataReferencia):dd/MM/yyyy}";

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var titulo = new Titulo
        {
            Tipo = TipoFinanceiro.Saida, Descricao = $"Comissões · {beneficiario?.NomeCompleto ?? "colaborador"}",
            Categoria = CategoriaFinanceiro.Outros, CategoriaFinanceiraId = categoria, Valor = total,
            DataCompetencia = comp, DataVencimento = venc, DataEmissao = DataFinanceira.Hoje,
            ContaBancariaId = contaBancariaId, ResponsavelId = lista[0].UsuarioId, CriadoPorId = usuario?.Id,
            Observacoes = $"{lista.Count} comissão(ões) de recebimentos entre {periodo}.", CriadoEm = agora, AtualizadoEm = agora
        };
        db.Financeiros.Add(titulo);
        await db.SaveChangesAsync(ct);
        HistoricoTitulo.Registrar(db, titulo, usuario, "Criado", $"{Dinheiro.Formatar(total)} · pagamento de {lista.Count} comissão(ões) · vencimento {venc:dd/MM/yyyy}");
        await db.SaveChangesAsync(ct);

        // Condicional: se outra requisição lançou alguma delas no meio tempo, nada é gravado
        var marcadas = await db.Comissoes.Where(c => ids.Contains(c.Id) && c.Status == StatusComissao.Aprovada)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, StatusComissao.Lancada).SetProperty(c => c.TituloPagamentoId, titulo.Id), ct);
        if (marcadas != lista.Count)
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return Resultado.Falha("Algumas comissões foram alteradas por outra operação ao mesmo tempo. Atualize a página e tente de novo.");
        }
        await tx.CommitAsync(ct);
        return new Resultado(true, null, lista.Count, titulo.Id);
    }

    /// <summary>Quando a conta a pagar das comissões é cancelada ou excluída, elas voltam a "Aprovada".</summary>
    public static Task<int> LiberarDoTituloAsync(ApplicationDbContext db, int tituloId, CancellationToken ct) =>
        db.Comissoes.Where(c => c.TituloPagamentoId == tituloId && c.Status == StatusComissao.Lancada)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, StatusComissao.Aprovada).SetProperty(c => c.TituloPagamentoId, (int?)null), ct);

    private async Task<int> CategoriaComissoesAsync(CancellationToken ct)
    {
        var id = await db.CategoriasFinanceiras.Where(c => c.Tipo == TipoFinanceiro.Saida && c.Nome == NomeCategoria)
            .Select(c => (int?)c.Id).FirstOrDefaultAsync(ct);
        if (id != null) return id.Value;
        var cat = new CategoriaFinanceira { Nome = NomeCategoria, Tipo = TipoFinanceiro.Saida, GrupoDre = GrupoDre.DespesasComerciais };
        db.CategoriasFinanceiras.Add(cat);
        await db.SaveChangesAsync(ct);
        return cat.Id;
    }

    // ── Regras ────────────────────────────────────────────────────────

    public async Task<Resultado> SalvarRegraAsync(RegraComissaoForm f, Usuario? usuario, CancellationToken ct = default)
    {
        var erros = new List<string>();
        if (string.IsNullOrWhiteSpace(f.Nome)) erros.Add("Informe o nome da regra.");
        else if (f.Nome.Trim().Length > 200) erros.Add("O nome pode ter no máximo 200 caracteres.");
        if (!Dinheiro.TryParse(f.Percentual, out var pct) || pct <= 0 || pct > 100) erros.Add("Informe um percentual entre 0 e 100.");
        if (f.DataInicio == null) erros.Add("Informe a partir de quando a regra vale.");
        if (f.DataInicio != null && f.DataFim != null && f.DataFim < f.DataInicio) erros.Add("O término não pode ser antes do início.");
        if (string.IsNullOrEmpty(f.UsuarioId)
            || !await db.Users.AnyAsync(u => u.Id == f.UsuarioId && u.AgenciaId == tenant.AgenciaId && u.Ativo
                                             && (u.Tipo == TipoUsuario.Admin || u.Tipo == TipoUsuario.Equipe), ct))
            erros.Add("Selecione um colaborador ativo da agência.");
        if (f.ClienteId is { } cli && !await db.Clientes.AnyAsync(c => c.Id == cli, ct)) erros.Add("Cliente não encontrado.");
        if (f.ContratoId is { } ctr && !await db.Contratos.AnyAsync(c => c.Id == ctr, ct)) erros.Add("Contrato não encontrado.");
        if (f.OrcamentoId is { } orc && !await db.Orcamentos.AnyAsync(c => c.Id == orc, ct)) erros.Add("Projeto/campanha não encontrado.");
        if (f.CategoriaFinanceiraId is { } cat && !await db.CategoriasFinanceiras.AnyAsync(c => c.Id == cat && c.Tipo == TipoFinanceiro.Entrada, ct))
            erros.Add("Use uma categoria de receita.");
        if (erros.Count > 0) return Resultado.Falha(string.Join(" ", erros));

        RegraComissao r;
        if (f.Id == 0)
        {
            r = new RegraComissao { CriadoPorId = usuario?.Id };
            db.RegrasComissao.Add(r);
        }
        else
        {
            r = await db.RegrasComissao.FirstOrDefaultAsync(x => x.Id == f.Id, ct) ?? throw new KeyNotFoundException();
        }
        r.Nome = f.Nome.Trim();
        r.UsuarioId = f.UsuarioId!;
        r.Percentual = Math.Round(pct, 4);
        r.ClienteId = f.ClienteId; r.ContratoId = f.ContratoId; r.OrcamentoId = f.OrcamentoId; r.CategoriaFinanceiraId = f.CategoriaFinanceiraId;
        r.DataInicio = DataFinanceira.Dia(f.DataInicio!.Value);
        r.DataFim = f.DataFim is { } fim ? DataFinanceira.Dia(fim) : null;
        await db.SaveChangesAsync(ct);
        return new Resultado(true, null, 1, r.Id);
    }

    public async Task<Resultado> AlternarRegraAsync(int id, CancellationToken ct = default)
    {
        var r = await db.RegrasComissao.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return Resultado.Falha("Regra não encontrada.");
        r.Ativa = !r.Ativa;
        await db.SaveChangesAsync(ct);
        return new Resultado(true, null, 1, r.Id);
    }
}
