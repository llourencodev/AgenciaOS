using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Tenancy;
using AgenciaOS.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Services.Financeiro;

/// <summary>
/// Orçamentos de projetos e campanhas. O previsto vem dos itens; o realizado vem dos títulos vinculados
/// (por competência, excluídos os cancelados) e das comissões sobre os recebimentos desses títulos.
/// </summary>
public class OrcamentoService(ApplicationDbContext db, ITenantContext tenant)
{
    public record Resultado(bool Ok, string? Erro = null, int? Id = null)
    {
        public static Resultado Falha(string erro) => new(false, erro);
    }

    public const int MaxItens = 60;

    // ── Orçado x realizado ────────────────────────────────────────────

    public async Task<List<OrcadoRealizado>> OrcadoRealizadoAsync(IReadOnlyCollection<Orcamento> orcamentos, CancellationToken ct = default)
    {
        if (orcamentos.Count == 0) return [];
        var ids = orcamentos.Select(o => o.Id).ToList();

        var realizado = await db.Financeiros.AsNoTracking()
            .Where(f => f.OrcamentoId != null && ids.Contains(f.OrcamentoId.Value) && !f.Cancelado)
            .GroupBy(f => new { f.OrcamentoId, f.Tipo, f.CategoriaFinanceiraId })
            .Select(g => new
            {
                g.Key.OrcamentoId, g.Key.Tipo, g.Key.CategoriaFinanceiraId,
                Valor = g.Sum(f => f.Valor - f.Desconto + f.Juros),
                Liquidado = g.Sum(f => f.ValorPago)
            })
            .ToListAsync(ct);

        var comissoes = await db.Comissoes.AsNoTracking()
            .Where(c => c.Status != StatusComissao.Cancelada && c.Financeiro!.OrcamentoId != null && ids.Contains(c.Financeiro.OrcamentoId.Value))
            .GroupBy(c => c.Financeiro!.OrcamentoId)
            .Select(g => new { OrcamentoId = g.Key, Valor = g.Sum(c => c.Valor) })
            .ToListAsync(ct);

        var catIds = realizado.Where(r => r.CategoriaFinanceiraId != null).Select(r => r.CategoriaFinanceiraId!.Value)
            .Concat(orcamentos.SelectMany(o => o.Itens).Select(i => i.CategoriaFinanceiraId)).Distinct().ToList();
        var categorias = await db.CategoriasFinanceiras.AsNoTracking().Include(c => c.CategoriaPai)
            .Where(c => catIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.NomeCompleto, ct);
        string Nome(int? id) => id is { } x && categorias.TryGetValue(x, out var n) ? n : "Sem categoria";

        var lista = new List<OrcadoRealizado>();
        foreach (var o in orcamentos)
        {
            var linhas = new List<LinhaOrcado>();
            var reais = realizado.Where(r => r.OrcamentoId == o.Id).ToList();
            // Itens previstos (vários itens na mesma categoria são somados numa linha)
            foreach (var g in o.Itens.GroupBy(i => new { i.Tipo, i.CategoriaFinanceiraId }).OrderBy(g => g.Key.Tipo))
            {
                var real = reais.Where(r => r.Tipo == g.Key.Tipo && r.CategoriaFinanceiraId == g.Key.CategoriaFinanceiraId).ToList();
                var desc = string.Join(" · ", g.Select(i => i.Descricao).Where(d => !string.IsNullOrWhiteSpace(d)));
                linhas.Add(new LinhaOrcado(g.Key.Tipo, g.Key.CategoriaFinanceiraId, Nome(g.Key.CategoriaFinanceiraId), desc.Length > 0 ? desc : null,
                    g.Sum(i => i.ValorPrevisto), real.Sum(r => r.Valor), real.Sum(r => r.Liquidado)));
            }
            // Lançado sem estar previsto
            foreach (var r in reais.Where(r => !o.Itens.Any(i => i.Tipo == r.Tipo && i.CategoriaFinanceiraId == r.CategoriaFinanceiraId)))
                linhas.Add(new LinhaOrcado(r.Tipo, r.CategoriaFinanceiraId, Nome(r.CategoriaFinanceiraId), null, 0, r.Valor, r.Liquidado));

            lista.Add(new OrcadoRealizado(o, linhas.OrderBy(l => l.Tipo).ThenBy(l => l.NaoOrcado).ThenBy(l => l.Categoria).ToList(),
                comissoes.FirstOrDefault(c => c.OrcamentoId == o.Id)?.Valor ?? 0));
        }
        return lista;
    }

    public Task<Orcamento?> ObterAsync(int id, CancellationToken ct = default) =>
        db.Orcamentos.AsNoTracking()
            .Include(o => o.Cliente).Include(o => o.CentroCusto).Include(o => o.Contrato).Include(o => o.Responsavel)
            .Include(o => o.Itens).ThenInclude(i => i.CategoriaFinanceira)
            .Include(o => o.Historico.OrderByDescending(h => h.Quando))
            .AsSplitQuery()
            .FirstOrDefaultAsync(o => o.Id == id, ct);

    // ── Gravação ──────────────────────────────────────────────────────

    public async Task<Resultado> SalvarAsync(OrcamentoForm f, Usuario? usuario, CancellationToken ct = default)
    {
        var erros = new List<string>();
        if (string.IsNullOrWhiteSpace(f.Nome)) erros.Add("Informe o nome do projeto/campanha.");
        else if (f.Nome.Trim().Length > 200) erros.Add("O nome pode ter no máximo 200 caracteres.");
        if (f.DataInicio == null) erros.Add("Informe a data de início.");
        if (f.DataInicio != null && f.DataFim != null && f.DataFim < f.DataInicio) erros.Add("O término não pode ser antes do início.");
        if (!Enum.IsDefined(f.Tipo)) erros.Add("Tipo inválido.");
        if (f.ClienteId is { } cli && !await db.Clientes.AnyAsync(c => c.Id == cli, ct)) erros.Add("Cliente não encontrado.");
        if (f.CentroCustoId is { } cc && !await db.CentrosCusto.AnyAsync(c => c.Id == cc, ct)) erros.Add("Centro de custo não encontrado.");
        if (f.ContratoId is { } ctr)
        {
            var contrato = await db.Contratos.AsNoTracking().FirstOrDefaultAsync(c => c.Id == ctr, ct);
            if (contrato == null) erros.Add("Contrato não encontrado.");
            else if (f.ClienteId != null && contrato.ClienteId != f.ClienteId) erros.Add("O contrato selecionado é de outro cliente.");
        }
        if (!string.IsNullOrEmpty(f.ResponsavelId) && !await db.Users.AnyAsync(u => u.Id == f.ResponsavelId && u.AgenciaId == tenant.AgenciaId, ct))
            erros.Add("Responsável não encontrado.");

        // Itens: linhas totalmente vazias são ignoradas
        var itens = new List<OrcamentoItem>();
        var preenchidos = (f.Itens ?? []).Where(i => i.CategoriaFinanceiraId != null || !string.IsNullOrWhiteSpace(i.Valor) || !string.IsNullOrWhiteSpace(i.Descricao)).ToList();
        if (preenchidos.Count > MaxItens) erros.Add($"O orçamento pode ter no máximo {MaxItens} itens.");
        var catIds = preenchidos.Where(i => i.CategoriaFinanceiraId != null).Select(i => i.CategoriaFinanceiraId!.Value).Distinct().ToList();
        var cats = await db.CategoriasFinanceiras.AsNoTracking().Where(c => catIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var n = 0;
        foreach (var i in preenchidos)
        {
            n++;
            if (i.CategoriaFinanceiraId is not { } cid || !cats.TryGetValue(cid, out var cat)) { erros.Add($"Item {n}: selecione a categoria."); continue; }
            if (cat.Tipo != i.Tipo) { erros.Add($"Item {n}: a categoria \"{cat.Nome}\" é de {(cat.Tipo == TipoFinanceiro.Entrada ? "receita" : "despesa")}."); continue; }
            if (!Dinheiro.TryParse(i.Valor, out var v) || v <= 0 || v > 999_999_999m) { erros.Add($"Item {n}: informe um valor maior que zero."); continue; }
            var desc = string.IsNullOrWhiteSpace(i.Descricao) ? null : i.Descricao.Trim();
            if (desc?.Length > 200) desc = desc[..200];
            itens.Add(new OrcamentoItem { Tipo = i.Tipo, CategoriaFinanceiraId = cid, Descricao = desc, ValorPrevisto = v });
        }
        if (erros.Count > 0) return Resultado.Falha(string.Join(" ", erros));

        Orcamento o;
        string acao;
        if (f.Id == 0)
        {
            o = new Orcamento { CriadoPorId = usuario?.Id };
            db.Orcamentos.Add(o);
            acao = "Criado";
        }
        else
        {
            o = await db.Orcamentos.Include(x => x.Itens).FirstOrDefaultAsync(x => x.Id == f.Id, ct) ?? throw new KeyNotFoundException();
            if (o.Encerrado) return Resultado.Falha("Projeto/campanha concluído ou cancelado não pode ser editado. Reabra-o antes.");
            if (f.Versao != null && f.Versao != o.Versao)
                return Resultado.Falha("Este orçamento foi alterado por outra pessoa enquanto você editava. Abra-o de novo para ver a versão atual.");
            if (o.ClienteId != f.ClienteId && f.ClienteId != null
                && await db.Financeiros.AnyAsync(t => t.OrcamentoId == o.Id && t.ClienteId != null && t.ClienteId != f.ClienteId, ct))
                return Resultado.Falha("Há lançamentos deste projeto/campanha de outro cliente: o cliente não pode ser trocado.");
            db.OrcamentoItens.RemoveRange(o.Itens);
            acao = "Editado";
        }
        var antes = f.Id == 0 ? 0 : o.Itens.Sum(i => i.Tipo == TipoFinanceiro.Entrada ? i.ValorPrevisto : 0);
        var custoAntes = f.Id == 0 ? 0 : o.Itens.Sum(i => i.Tipo == TipoFinanceiro.Saida ? i.ValorPrevisto : 0);

        o.Nome = f.Nome.Trim();
        o.Tipo = f.Tipo;
        o.ClienteId = f.ClienteId; o.CentroCustoId = f.CentroCustoId; o.ContratoId = f.ContratoId;
        o.ResponsavelId = string.IsNullOrEmpty(f.ResponsavelId) ? null : f.ResponsavelId;
        o.DataInicio = DataFinanceira.Dia(f.DataInicio!.Value);
        o.DataFim = f.DataFim is { } fim ? DataFinanceira.Dia(fim) : null;
        o.Observacoes = string.IsNullOrWhiteSpace(f.Observacoes) ? null : f.Observacoes.Trim()[..Math.Min(2000, f.Observacoes.Trim().Length)];
        o.Itens = itens;
        o.AtualizadoEm = DateTime.UtcNow;
        o.Versao = Guid.NewGuid();

        var receita = itens.Where(i => i.Tipo == TipoFinanceiro.Entrada).Sum(i => i.ValorPrevisto);
        var custo = itens.Where(i => i.Tipo == TipoFinanceiro.Saida).Sum(i => i.ValorPrevisto);
        var detalhe = acao == "Criado"
            ? $"Receita prevista {Dinheiro.Formatar(receita)} · custo previsto {Dinheiro.Formatar(custo)}"
            : $"Receita prevista {Dinheiro.Formatar(antes)} → {Dinheiro.Formatar(receita)} · custo previsto {Dinheiro.Formatar(custoAntes)} → {Dinheiro.Formatar(custo)}";
        o.Historico.Add(new HistoricoOrcamento { Acao = acao, Detalhes = detalhe, UsuarioId = usuario?.Id, UsuarioNome = usuario?.NomeCompleto });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Resultado.Falha("Este orçamento foi alterado por outra operação ao mesmo tempo. Atualize a página e tente de novo.");
        }
        return new Resultado(true, null, o.Id);
    }

    public static readonly StatusOrcamento[] Fluxo = [StatusOrcamento.Rascunho, StatusOrcamento.Aprovado, StatusOrcamento.EmAndamento, StatusOrcamento.Concluido, StatusOrcamento.Cancelado];

    public async Task<Resultado> AlterarStatusAsync(int id, StatusOrcamento novo, string? motivo, Usuario? usuario, CancellationToken ct = default)
    {
        var o = await db.Orcamentos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (o == null) return Resultado.Falha("Projeto/campanha não encontrado.");
        if (!Enum.IsDefined(novo)) return Resultado.Falha("Situação inválida.");
        if (o.Status == novo) return new Resultado(true, null, o.Id);
        if (novo == StatusOrcamento.Cancelado && string.IsNullOrWhiteSpace(motivo)) return Resultado.Falha("Informe o motivo do cancelamento.");
        var detalhe = $"{TextosGestao.Status(o.Status)} → {TextosGestao.Status(novo)}";
        if (!string.IsNullOrWhiteSpace(motivo)) detalhe += $". Motivo: {motivo.Trim()[..Math.Min(500, motivo.Trim().Length)]}";
        o.Status = novo;
        o.AtualizadoEm = DateTime.UtcNow;
        o.Versao = Guid.NewGuid();
        db.HistoricosOrcamento.Add(new HistoricoOrcamento { OrcamentoId = o.Id, Acao = "Situação", Detalhes = detalhe, UsuarioId = usuario?.Id, UsuarioNome = usuario?.NomeCompleto });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Resultado.Falha("Este orçamento foi alterado por outra operação ao mesmo tempo. Atualize a página e tente de novo.");
        }
        return new Resultado(true, null, o.Id);
    }

    /// <summary>Exclusão física só sem nenhum lançamento nem regra de comissão vinculados; senão, cancelar.</summary>
    public async Task<Resultado> ExcluirAsync(int id, CancellationToken ct = default)
    {
        var o = await db.Orcamentos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (o == null) return Resultado.Falha("Projeto/campanha não encontrado.");
        if (await db.Financeiros.AnyAsync(f => f.OrcamentoId == id, ct) || await db.RegrasComissao.AnyAsync(r => r.OrcamentoId == id, ct))
            return Resultado.Falha("Há lançamentos ou regras de comissão vinculados a este projeto/campanha: ele não pode ser excluído. Use \"Cancelar\".");
        db.Orcamentos.Remove(o);
        await db.SaveChangesAsync(ct);
        return new Resultado(true);
    }
}
