using AgenciaOS.Data;
using AgenciaOS.Models;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Services.Financeiro;

using Titulo = AgenciaOS.Models.Financeiro;

/// <summary>
/// Pagamentos e recebimentos (totais, parciais e em lote) e seus estornos.
/// Cada liquidação gera uma movimentação bancária na mesma transação; o título guarda o total já liquidado
/// (<see cref="Titulo.ValorPago"/>) e só fica "pago" quando ele cobre o valor total.
/// Duplicidade é barrada em três camadas: chave de idempotência (índice único), token de concorrência
/// do título e a checagem do saldo em aberto dentro da transação.
/// </summary>
public class LiquidacaoService(ApplicationDbContext db, ILogger<LiquidacaoService> logger)
{
    public record Pedido(
        int TituloId,
        DateTime Data,
        int ContaBancariaId,
        MeioPagamento? Forma = null,
        /// <summary>Dinheiro que entrou/saiu. Null = liquidar todo o saldo em aberto.</summary>
        decimal? ValorPago = null,
        decimal Juros = 0,
        decimal Desconto = 0,
        string? Observacao = null,
        string? Chave = null);

    public record Resultado(bool Ok, string? Erro = null, int Quantidade = 0, bool JaProcessado = false)
    {
        public static Resultado Falha(string erro) => new(false, erro);
    }

    // ── Liquidação de um título ───────────────────────────────────────

    public async Task<Resultado> LiquidarAsync(Pedido p, Usuario? usuario, CancellationToken ct = default)
    {
        var chave = Chave(p.Chave);
        if (await db.LiquidacoesFinanceiras.AnyAsync(l => l.ChaveIdempotencia == chave, ct))
            return new Resultado(true, null, 0, JaProcessado: true);

        // Dentro de uma transação do chamador (ex.: lançamento criado já pago), usa a dele
        await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync(ct) : null;
        var t = await db.Financeiros.FirstOrDefaultAsync(x => x.Id == p.TituloId, ct);
        if (t == null) return Resultado.Falha("Lançamento não encontrado.");
        var conta = await db.ContasBancarias.AsNoTracking().FirstOrDefaultAsync(c => c.Id == p.ContaBancariaId, ct);

        var erro = Preparar(t, conta, p with { Chave = chave }, usuario);
        if (erro != null) return Resultado.Falha(erro);
        return await GravarAsync(tx, 1, chave, ct);
    }

    /// <summary>
    /// Liquida o saldo em aberto de vários títulos de uma vez (mesma data, conta e forma).
    /// Tudo ou nada: se um título não puder ser liquidado, nenhum é.
    /// </summary>
    public async Task<Resultado> LiquidarLoteAsync(IReadOnlyCollection<int> ids, DateTime data, int contaBancariaId, MeioPagamento? forma,
        string? chaveLote, Usuario? usuario, CancellationToken ct = default)
    {
        var distintos = ids.Distinct().ToList();
        if (distintos.Count == 0) return Resultado.Falha("Selecione ao menos um lançamento.");
        if (distintos.Count > 200) return Resultado.Falha("Selecione no máximo 200 lançamentos por vez.");
        var lote = Chave(chaveLote);
        var chaves = distintos.ToDictionary(id => id, id => $"{lote}:{id}");
        var feitas = await db.LiquidacoesFinanceiras.Where(l => chaves.Values.Contains(l.ChaveIdempotencia)).CountAsync(ct);
        if (feitas > 0) return new Resultado(true, null, 0, JaProcessado: true);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var titulos = await db.Financeiros.Where(x => distintos.Contains(x.Id)).ToListAsync(ct);
        if (titulos.Count != distintos.Count) return Resultado.Falha("Algum lançamento selecionado não foi encontrado.");
        if (titulos.Select(x => x.Tipo).Distinct().Count() > 1) return Resultado.Falha("Selecione só contas a pagar ou só contas a receber.");
        var conta = await db.ContasBancarias.AsNoTracking().FirstOrDefaultAsync(c => c.Id == contaBancariaId, ct);

        foreach (var t in titulos.OrderBy(x => x.DataVencimento).ThenBy(x => x.Id))
        {
            var erro = Preparar(t, conta, new Pedido(t.Id, data, contaBancariaId, forma, Chave: chaves[t.Id]), usuario, lote: true);
            if (erro != null) return Resultado.Falha($"\"{t.Descricao}\": {erro} Nenhum lançamento foi liquidado.");
        }
        return await GravarAsync(tx, titulos.Count, lote + ":", ct);
    }

    /// <summary>Valida e prepara (sem gravar) a liquidação: entidade, movimentação e histórico.</summary>
    private string? Preparar(Titulo t, ContaBancaria? conta, Pedido p, Usuario? usuario, bool lote = false)
    {
        if (t.Cancelado) return "Lançamento cancelado não pode ser liquidado.";
        if (t.Pago || t.SaldoAberto <= 0) return "Este lançamento já está liquidado.";
        if (conta == null) return "Selecione a conta bancária.";
        if (!conta.Ativa) return "A conta bancária selecionada está desativada.";

        var data = DataFinanceira.Dia(p.Data);
        if (data > DataFinanceira.Hoje) return "A data do pagamento/recebimento não pode ser futura: registre quando o dinheiro de fato entrar ou sair.";
        if (data < conta.DataSaldoInicial)
            return $"A conta {conta.Nome} começa em {conta.DataSaldoInicial:dd/MM/yyyy} (data do saldo inicial). Use uma data a partir dela ou outra conta.";
        if (p.Juros < 0 || p.Desconto < 0) return "Juros e desconto não podem ser negativos.";
        if (p.ValorPago is < 0) return "Informe um valor maior que zero.";

        var saldo = t.SaldoAberto;
        // Principal = quanto abate do saldo. Juros aumentam o dinheiro movimentado; desconto reduz sem abater menos.
        var principal = p.ValorPago is { } pago ? pago - p.Juros + p.Desconto : saldo;
        principal = Math.Round(principal, 2, MidpointRounding.AwayFromZero);
        if (principal <= 0) return "O valor informado não abate nada do saldo (confira juros e desconto).";
        if (principal > saldo)
            return $"O valor abate {Dinheiro.Formatar(principal)}, mais que o saldo em aberto de {Dinheiro.Formatar(saldo)}. Lance a diferença como juros.";
        var movimentado = principal + p.Juros - p.Desconto;
        if (movimentado < 0) return "O desconto não pode ser maior que o valor liquidado.";

        var liq = new LiquidacaoFinanceira
        {
            Financeiro = t, FinanceiroId = t.Id, Data = data, ValorPrincipal = principal, Juros = p.Juros, Desconto = p.Desconto,
            ContaBancariaId = conta.Id, FormaPagamento = p.Forma ?? t.FormaPagamento,
            Observacao = string.IsNullOrWhiteSpace(p.Observacao) ? null : p.Observacao.Trim()[..Math.Min(500, p.Observacao.Trim().Length)],
            ChaveIdempotencia = p.Chave!, CriadoPorId = usuario?.Id, CriadoPorNome = usuario?.NomeCompleto
        };
        db.LiquidacoesFinanceiras.Add(liq);

        var recebe = t.Tipo == TipoFinanceiro.Entrada;
        if (movimentado > 0)
            db.MovimentacoesBancarias.Add(new MovimentacaoBancaria
            {
                ContaBancariaId = conta.Id, Data = data, Tipo = t.Tipo, Valor = movimentado, Origem = OrigemMovimentacao.Liquidacao,
                Liquidacao = liq, Descricao = Limitar($"{(recebe ? "Recebimento" : "Pagamento")}: {t.Descricao}", 400)
            });

        t.ValorPago += principal;
        var quitou = t.ValorPago >= t.ValorTotal;
        if (quitou)
        {
            t.Pago = true;
            t.DataPagamento = data;
        }
        t.ContaBancariaId ??= conta.Id;
        t.FormaPagamento ??= p.Forma;
        t.Versao = Guid.NewGuid();
        t.AtualizadoEm = DateTime.UtcNow;

        var verbo = recebe ? "Recebido" : "Pago";
        var extras = (p.Juros > 0 ? $" · juros/multa {Dinheiro.Formatar(p.Juros)}" : "") + (p.Desconto > 0 ? $" · desconto {Dinheiro.Formatar(p.Desconto)}" : "");
        var situacao = quitou ? (lote ? "quitado (baixa em lote)" : "quitado") : $"parcial, falta {Dinheiro.Formatar(t.ValorTotal - t.ValorPago)}";
        HistoricoTitulo.Registrar(db, t, usuario, "Baixa",
            $"{verbo} em {data:dd/MM/yyyy}: {Dinheiro.Formatar(movimentado)} na conta {conta.Nome}{extras} ({situacao})");
        return null;
    }

    private async Task<Resultado> GravarAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? tx, int quantidade, string chave, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);
            return new Resultado(true, null, quantidade);
        }
        catch (DbUpdateConcurrencyException)
        {
            if (tx != null) await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return Resultado.Falha("O lançamento foi alterado por outra operação ao mesmo tempo (talvez outra baixa). Atualize a página e confira o saldo.");
        }
        catch (DbUpdateException ex)
        {
            // Mesma chave enviada duas vezes ao mesmo tempo: o índice único barra a segunda
            if (tx == null) throw;
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            if (await db.LiquidacoesFinanceiras.AnyAsync(l => l.ChaveIdempotencia.StartsWith(chave), CancellationToken.None))
                return new Resultado(true, null, 0, JaProcessado: true);
            logger.LogError(ex, "Falha ao gravar liquidação");
            throw;
        }
    }

    // ── Estornos ──────────────────────────────────────────────────────

    /// <summary>
    /// Estorna uma liquidação: ela fica marcada (nunca apagada), o saldo em aberto volta e uma movimentação
    /// inversa, na mesma data, anula o efeito no caixa.
    /// </summary>
    public async Task<Resultado> EstornarAsync(int liquidacaoId, string? motivo, Usuario? usuario, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(motivo)) return Resultado.Falha("Informe o motivo do estorno.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var l = await db.LiquidacoesFinanceiras.Include(x => x.Financeiro).Include(x => x.ContaBancaria).FirstOrDefaultAsync(x => x.Id == liquidacaoId, ct);
        if (l?.Financeiro == null) return Resultado.Falha("Pagamento/recebimento não encontrado.");
        if (l.Estornada) return Resultado.Falha("Este pagamento/recebimento já foi estornado.");
        PrepararEstorno(l, motivo, usuario);
        await RecalcularDataPagamentoAsync(l.Financeiro, ct);
        return await GravarEstornoAsync(tx, 1, ct);
    }

    /// <summary>Estorna todas as liquidações ativas do título (o título volta a ficar todo em aberto).</summary>
    public async Task<Resultado> EstornarTodasAsync(int tituloId, string? motivo, Usuario? usuario, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(motivo)) return Resultado.Falha("Informe o motivo do estorno.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var t = await db.Financeiros.FirstOrDefaultAsync(x => x.Id == tituloId, ct);
        if (t == null) return Resultado.Falha("Lançamento não encontrado.");
        var ativas = await db.LiquidacoesFinanceiras.Include(x => x.ContaBancaria)
            .Where(x => x.FinanceiroId == tituloId && !x.Estornada).ToListAsync(ct);
        if (ativas.Count == 0) return Resultado.Falha("Este lançamento não tem pagamento/recebimento para estornar.");
        foreach (var l in ativas) { l.Financeiro = t; PrepararEstorno(l, motivo, usuario); }
        await RecalcularDataPagamentoAsync(t, ct);
        return await GravarEstornoAsync(tx, ativas.Count, ct);
    }

    private void PrepararEstorno(LiquidacaoFinanceira l, string motivo, Usuario? usuario)
    {
        var t = l.Financeiro!;
        var m = motivo.Trim();
        l.Estornada = true;
        l.EstornadaEm = DateTime.UtcNow;
        l.EstornadaPorId = usuario?.Id;
        l.MotivoEstorno = m.Length > 500 ? m[..500] : m;

        if (l.ValorMovimentado > 0)
            db.MovimentacoesBancarias.Add(new MovimentacaoBancaria
            {
                ContaBancariaId = l.ContaBancariaId, Data = l.Data,
                Tipo = t.Tipo == TipoFinanceiro.Entrada ? TipoFinanceiro.Saida : TipoFinanceiro.Entrada,
                Valor = l.ValorMovimentado, Origem = OrigemMovimentacao.EstornoLiquidacao, LiquidacaoId = l.Id,
                Descricao = Limitar($"Estorno: {t.Descricao}", 400)
            });

        t.ValorPago = Math.Max(0, t.ValorPago - l.ValorPrincipal);
        t.Pago = t.ValorPago >= t.ValorTotal && t.ValorPago > 0;
        t.Versao = Guid.NewGuid();
        t.AtualizadoEm = DateTime.UtcNow;
        HistoricoTitulo.Registrar(db, t, usuario, "Estorno da baixa",
            $"Desfeito o {(t.Tipo == TipoFinanceiro.Entrada ? "recebimento" : "pagamento")} de {l.Data:dd/MM/yyyy} " +
            $"({Dinheiro.Formatar(l.ValorMovimentado)}{(l.ContaBancaria != null ? ", conta " + l.ContaBancaria.Nome : "")}). Motivo: {l.MotivoEstorno}");
    }

    /// <summary>Data de pagamento do título quitado = data da última liquidação que continua valendo.</summary>
    private async Task RecalcularDataPagamentoAsync(Titulo t, CancellationToken ct)
    {
        if (!t.Pago) { t.DataPagamento = null; return; }
        var estornadas = db.ChangeTracker.Entries<LiquidacaoFinanceira>().Where(e => e.Entity.Estornada).Select(e => e.Entity.Id).ToList();
        t.DataPagamento = await db.LiquidacoesFinanceiras
            .Where(x => x.FinanceiroId == t.Id && !x.Estornada && !estornadas.Contains(x.Id))
            .MaxAsync(x => (DateTime?)x.Data, ct);
    }

    private async Task<Resultado> GravarEstornoAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, int quantidade, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new Resultado(true, null, quantidade);
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return Resultado.Falha("O lançamento foi alterado por outra operação ao mesmo tempo. Atualize a página e tente de novo.");
        }
    }

    /// <summary>Dinheiro movimentado pelas liquidações válidas no período [inicio, fim), por tipo de título (realização).</summary>
    public static IQueryable<decimal> RealizadoNoPeriodo(ApplicationDbContext db, DateTime inicio, DateTime fim, TipoFinanceiro tipo) =>
        db.LiquidacoesFinanceiras.Where(l => !l.Estornada && l.Data >= inicio && l.Data < fim && l.Financeiro!.Tipo == tipo)
            .Select(l => l.ValorPrincipal + l.Juros - l.Desconto);

    // ── Apoio ─────────────────────────────────────────────────────────

    /// <summary>Chave enviada pelo formulário; sem ela (chamada interna), uma nova a cada operação.</summary>
    private static string Chave(string? chave)
    {
        var c = (chave ?? "").Trim();
        return c.Length is >= 8 and <= 60 ? c : Guid.NewGuid().ToString("N");
    }

    private static string Limitar(string s, int max) => s.Length > max ? s[..max] : s;
}
