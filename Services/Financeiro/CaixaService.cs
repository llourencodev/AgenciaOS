using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Services.Financeiro;

/// <summary>
/// Caixa da agência: saldos das contas (saldo inicial + movimentações), extrato, transferências e fluxo de caixa.
/// Realizado vem sempre das movimentações bancárias (data em que o dinheiro entrou/saiu);
/// previsto vem do saldo em aberto dos títulos, pela data de vencimento, e das recorrências ainda não geradas.
/// </summary>
public class CaixaService(ApplicationDbContext db, RecorrenciaService recorrencias, ILogger<CaixaService> logger)
{
    public record Resultado(bool Ok, string? Erro = null, int? Id = null, bool JaProcessado = false)
    {
        public static Resultado Falha(string erro) => new(false, erro);
    }

    // ── Saldos ────────────────────────────────────────────────────────

    /// <summary>Movimentações que contam no saldo: a partir da data do saldo inicial da conta.</summary>
    private IQueryable<MovimentacaoBancaria> Validas() =>
        db.MovimentacoesBancarias.AsNoTracking().Where(m => m.Data >= m.ContaBancaria!.DataSaldoInicial);

    public async Task<List<SaldoConta>> SaldosAsync(bool incluirInativas = true, CancellationToken ct = default)
    {
        var contas = await db.ContasBancarias.AsNoTracking()
            .Where(c => incluirInativas || c.Ativa)
            .OrderByDescending(c => c.Ativa).ThenBy(c => c.Nome).ToListAsync(ct);

        var mov = await Validas()
            .GroupBy(m => m.ContaBancariaId)
            .Select(g => new
            {
                Conta = g.Key,
                Entradas = g.Where(m => m.Tipo == TipoFinanceiro.Entrada).Sum(m => m.Valor),
                Saidas = g.Where(m => m.Tipo == TipoFinanceiro.Saida).Sum(m => m.Valor)
            })
            .ToDictionaryAsync(x => x.Conta, ct);

        return contas.Select(c => mov.TryGetValue(c.Id, out var m) ? new SaldoConta(c, m.Entradas, m.Saidas) : new SaldoConta(c, 0, 0)).ToList();
    }

    /// <summary>Saldo ao fim do dia informado (todas as contas, ou uma).</summary>
    public async Task<decimal> SaldoAoFimDoDiaAsync(DateTime dia, int? contaId = null, CancellationToken ct = default)
    {
        var d = DataFinanceira.Dia(dia);
        var iniciais = await db.ContasBancarias.AsNoTracking()
            .Where(c => (contaId == null || c.Id == contaId) && c.DataSaldoInicial <= d)
            .SumAsync(c => c.SaldoInicial, ct);
        var mov = await Validas().Where(m => (contaId == null || m.ContaBancariaId == contaId) && m.Data <= d)
            .SumAsync(m => m.Tipo == TipoFinanceiro.Entrada ? m.Valor : -m.Valor, ct);
        return iniciais + mov;
    }

    public async Task<bool> ContaTemMovimentoAsync(int contaId, CancellationToken ct = default) =>
        await db.MovimentacoesBancarias.AnyAsync(m => m.ContaBancariaId == contaId, ct);

    // ── Extrato ───────────────────────────────────────────────────────

    public async Task<ExtratoConta?> ExtratoAsync(int contaId, DateTime? de, DateTime? ate, int pagina, CancellationToken ct = default, int porPagina = 50)
    {
        var saldo = (await SaldosAsync(true, ct)).FirstOrDefault(s => s.Conta.Id == contaId);
        if (saldo == null) return null;
        var conta = saldo.Conta;
        var ini = DataFinanceira.Dia(de ?? DataFinanceira.Hoje.AddDays(-89));
        if (ini < conta.DataSaldoInicial) ini = conta.DataSaldoInicial;
        var fim = DataFinanceira.Dia(ate ?? DataFinanceira.Hoje);
        if (fim < ini) fim = ini;

        var q = Validas().Where(m => m.ContaBancariaId == contaId && m.Data >= ini && m.Data <= fim);
        porPagina = Math.Clamp(porPagina, 10, 20000);
        var total = await q.CountAsync(ct);
        var paginas = Math.Max(1, (int)Math.Ceiling(total / (double)porPagina));
        pagina = Math.Clamp(pagina, 1, paginas);

        var saldoAnterior = await SaldoAoFimDoDiaAsync(ini.AddDays(-1), contaId, ct);
        var entradas = await q.Where(m => m.Tipo == TipoFinanceiro.Entrada).SumAsync(m => m.Valor, ct);
        var saidas = await q.Where(m => m.Tipo == TipoFinanceiro.Saida).SumAsync(m => m.Valor, ct);

        // Mais recentes primeiro; o saldo de cada linha é o saldo logo depois dela
        var itens = await q.Include(m => m.Liquidacao!).ThenInclude(l => l.Financeiro)
            .Include(m => m.Transferencia!).ThenInclude(t => t.ContaOrigem)
            .Include(m => m.Transferencia!).ThenInclude(t => t.ContaDestino)
            .OrderByDescending(m => m.Data).ThenByDescending(m => m.Id)
            .Skip((pagina - 1) * porPagina).Take(porPagina).ToListAsync(ct);
        decimal saldoTopo;
        if (pagina == 1) saldoTopo = saldoAnterior + entradas - saidas;
        else
        {
            var primeiro = itens.FirstOrDefault();
            var depois = primeiro == null ? 0 : await q.Where(m => m.Data > primeiro.Data || (m.Data == primeiro.Data && m.Id > primeiro.Id))
                .SumAsync(m => m.Tipo == TipoFinanceiro.Entrada ? m.Valor : -m.Valor, ct);
            saldoTopo = saldoAnterior + entradas - saidas - depois;
        }
        var linhas = new List<LinhaExtrato>();
        var corrente = saldoTopo;
        foreach (var m in itens)
        {
            linhas.Add(new LinhaExtrato(m, corrente));
            corrente -= m.ValorComSinal;
        }
        return new ExtratoConta(saldo, ini, fim, saldoAnterior, entradas, saidas, linhas, pagina, paginas, total);
    }

    // ── Transferências ────────────────────────────────────────────────

    public async Task<Resultado> TransferirAsync(int origemId, int destinoId, DateTime? data, decimal valor, string? descricao, string? chave,
        Usuario? usuario, CancellationToken ct = default)
    {
        var k = (chave ?? "").Trim();
        if (k.Length is < 8 or > 60) k = Guid.NewGuid().ToString("N");
        var existente = await db.TransferenciasBancarias.Where(t => t.ChaveIdempotencia == k).Select(t => (int?)t.Id).FirstOrDefaultAsync(ct);
        if (existente != null) return new Resultado(true, null, existente, JaProcessado: true);

        if (origemId == destinoId) return Resultado.Falha("Escolha contas de origem e destino diferentes.");
        if (valor <= 0) return Resultado.Falha("Informe um valor maior que zero.");
        if (valor > 999_999_999m) return Resultado.Falha("Valor acima do limite permitido.");
        if (data == null) return Resultado.Falha("Informe a data da transferência.");
        var dia = DataFinanceira.Dia(data.Value);
        if (dia > DataFinanceira.Hoje) return Resultado.Falha("A data da transferência não pode ser futura.");
        var contas = await db.ContasBancarias.AsNoTracking().Where(c => c.Id == origemId || c.Id == destinoId).ToListAsync(ct);
        var origem = contas.FirstOrDefault(c => c.Id == origemId);
        var destino = contas.FirstOrDefault(c => c.Id == destinoId);
        if (origem == null || destino == null) return Resultado.Falha("Conta bancária não encontrada.");
        if (!origem.Ativa || !destino.Ativa) return Resultado.Falha("Não é possível transferir de ou para uma conta desativada.");
        foreach (var c in contas.Where(c => dia < c.DataSaldoInicial))
            return Resultado.Falha($"A conta {c.Nome} começa em {c.DataSaldoInicial:dd/MM/yyyy} (data do saldo inicial). Use uma data a partir dela.");
        var desc = string.IsNullOrWhiteSpace(descricao) ? null : descricao.Trim();
        if (desc?.Length > 300) return Resultado.Falha("A descrição pode ter no máximo 300 caracteres.");

        var t = new TransferenciaBancaria
        {
            ContaOrigemId = origemId, ContaDestinoId = destinoId, Data = dia, Valor = valor, Descricao = desc, ChaveIdempotencia = k,
            CriadoPorId = usuario?.Id, CriadoPorNome = usuario?.NomeCompleto
        };
        var texto = desc ?? $"{origem.Nome} → {destino.Nome}";
        db.TransferenciasBancarias.Add(t);
        db.MovimentacoesBancarias.Add(new MovimentacaoBancaria
        {
            ContaBancariaId = origemId, Data = dia, Tipo = TipoFinanceiro.Saida, Valor = valor, Origem = OrigemMovimentacao.Transferencia,
            Transferencia = t, Descricao = Limitar($"Transferência para {destino.Nome}: {texto}", 400)
        });
        db.MovimentacoesBancarias.Add(new MovimentacaoBancaria
        {
            ContaBancariaId = destinoId, Data = dia, Tipo = TipoFinanceiro.Entrada, Valor = valor, Origem = OrigemMovimentacao.Transferencia,
            Transferencia = t, Descricao = Limitar($"Transferência de {origem.Nome}: {texto}", 400)
        });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new Resultado(true, null, t.Id);
        }
        catch (DbUpdateException ex)
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            var id = await db.TransferenciasBancarias.Where(x => x.ChaveIdempotencia == k).Select(x => (int?)x.Id).FirstOrDefaultAsync(CancellationToken.None);
            if (id != null) return new Resultado(true, null, id, JaProcessado: true);
            logger.LogError(ex, "Falha ao gravar transferência");
            throw;
        }
    }

    /// <summary>Estorna a transferência: fica registrada como estornada e duas movimentações inversas anulam o efeito.</summary>
    public async Task<Resultado> EstornarTransferenciaAsync(int id, string? motivo, Usuario? usuario, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(motivo)) return Resultado.Falha("Informe o motivo do estorno.");
        var m = motivo.Trim();
        if (m.Length > 500) m = m[..500];
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var t = await db.TransferenciasBancarias.Include(x => x.ContaOrigem).Include(x => x.ContaDestino).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t == null) return Resultado.Falha("Transferência não encontrada.");
        // Atualização condicional: dois estornos ao mesmo tempo, só um passa
        var marcou = await db.TransferenciasBancarias.Where(x => x.Id == id && !x.Estornada)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estornada, true).SetProperty(x => x.EstornadaEm, DateTime.UtcNow)
                .SetProperty(x => x.MotivoEstorno, m).SetProperty(x => x.EstornadaPorId, usuario != null ? usuario.Id : null), ct);
        if (marcou == 0) return Resultado.Falha("Esta transferência já foi estornada.");

        db.MovimentacoesBancarias.Add(new MovimentacaoBancaria
        {
            ContaBancariaId = t.ContaOrigemId, Data = t.Data, Tipo = TipoFinanceiro.Entrada, Valor = t.Valor,
            Origem = OrigemMovimentacao.EstornoTransferencia, TransferenciaId = t.Id,
            Descricao = Limitar($"Estorno da transferência para {t.ContaDestino?.Nome}", 400)
        });
        db.MovimentacoesBancarias.Add(new MovimentacaoBancaria
        {
            ContaBancariaId = t.ContaDestinoId, Data = t.Data, Tipo = TipoFinanceiro.Saida, Valor = t.Valor,
            Origem = OrigemMovimentacao.EstornoTransferencia, TransferenciaId = t.Id,
            Descricao = Limitar($"Estorno da transferência de {t.ContaOrigem?.Nome}", 400)
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new Resultado(true, null, t.Id);
    }

    // ── Fluxo de caixa ────────────────────────────────────────────────

    /// <summary>
    /// Fluxo de caixa por dia, semana ou mês. Para cada período:
    /// realizado = movimentações (data do dinheiro); previsto = saldo em aberto dos títulos pelo vencimento
    /// (mais recorrências ainda não geradas). Transferências entre contas só aparecem quando o filtro é uma conta:
    /// no consolidado elas se anulam. Saldo projetado = saldo real de hoje + previsto daqui para frente
    /// (títulos vencidos e não pagos ficam fora da projeção e aparecem à parte).
    /// </summary>
    public async Task<FluxoCaixa> FluxoAsync(FiltroFluxo f, CancellationToken ct = default)
    {
        var hoje = DataFinanceira.Hoje;
        f.Agrupamento = f.Agrupamento is "dia" or "semana" ? f.Agrupamento : "mes";
        var de = DataFinanceira.Dia(f.De ?? (f.Agrupamento == "mes" ? DataFinanceira.InicioMes(hoje.Year, hoje.Month).AddMonths(-2) : hoje.AddDays(-14)));
        var ate = DataFinanceira.Dia(f.Ate ?? (f.Agrupamento == "mes" ? DataFinanceira.InicioMes(hoje.Year, hoje.Month).AddMonths(4).AddDays(-1) : hoje.AddDays(30)));
        if (ate < de) (de, ate) = (ate, de);
        var maxDias = f.Agrupamento switch { "dia" => 186, "semana" => 732, _ => 3660 };
        if ((ate - de).TotalDays > maxDias) ate = de.AddDays(maxDias);
        f.De = de; f.Ate = ate;
        var conta = f.ContaBancariaId;

        // Realizado (movimentações), agregado por dia e tipo no banco
        var movQ = Validas().Where(m => m.Data >= de && m.Data <= ate && (conta == null || m.ContaBancariaId == conta));
        if (conta == null) movQ = movQ.Where(m => m.Origem != OrigemMovimentacao.Transferencia && m.Origem != OrigemMovimentacao.EstornoTransferencia);
        var realizados = await movQ.GroupBy(m => new { m.Data, m.Tipo })
            .Select(g => new { g.Key.Data, g.Key.Tipo, Valor = g.Sum(m => m.Valor) }).ToListAsync(ct);

        // Previsto: saldo em aberto pelo vencimento (títulos com conta prevista diferente ficam fora quando há filtro de conta)
        var abertosQ = db.Financeiros.AsNoTracking()
            .Where(t => !t.Cancelado && !t.Pago && t.DataVencimento >= de && t.DataVencimento <= ate)
            .Where(t => conta == null || t.ContaBancariaId == conta);
        var previstos = await abertosQ.GroupBy(t => new { t.DataVencimento, t.Tipo })
            .Select(g => new { Data = g.Key.DataVencimento, g.Key.Tipo, Valor = g.Sum(t => t.Valor - t.Desconto + t.Juros - t.ValorPago) })
            .ToListAsync(ct);
        var projecoes = (await recorrencias.ProjecoesAsync(de, ate, ct))
            .Where(p => conta == null || p.ContaBancariaId == conta).ToList();

        var vencidos = await db.Financeiros.AsNoTracking()
            .Where(t => !t.Cancelado && !t.Pago && t.DataVencimento < hoje && (conta == null || t.ContaBancariaId == conta))
            .GroupBy(t => t.Tipo)
            .Select(g => new { Tipo = g.Key, Valor = g.Sum(t => t.Valor - t.Desconto + t.Juros - t.ValorPago), Qtd = g.Count() })
            .ToListAsync(ct);

        var saldoInicial = await SaldoAoFimDoDiaAsync(de.AddDays(-1), conta, ct);
        var saldoHoje = await SaldoAoFimDoDiaAsync(hoje, conta, ct);
        // Saldos iniciais de contas abertas dentro do período entram no dia do saldo inicial
        var aberturas = await db.ContasBancarias.AsNoTracking()
            .Where(c => (conta == null || c.Id == conta) && c.DataSaldoInicial >= de && c.DataSaldoInicial <= ate)
            .Select(c => new { c.DataSaldoInicial, c.SaldoInicial }).ToListAsync(ct);

        var linhas = new List<LinhaFluxo>();
        var saldoReal = saldoInicial;
        var saldoProj = saldoHoje;
        foreach (var (ini, fim, rotulo) in Periodos(de, ate, f.Agrupamento))
        {
            decimal Soma<T>(IEnumerable<T> xs, Func<T, DateTime> data, Func<T, decimal> valor, Func<T, bool> filtro) =>
                xs.Where(x => data(x) >= ini && data(x) <= fim && filtro(x)).Sum(valor);

            var er = Soma(realizados, x => x.Data, x => x.Valor, x => x.Tipo == TipoFinanceiro.Entrada);
            var sr = Soma(realizados, x => x.Data, x => x.Valor, x => x.Tipo == TipoFinanceiro.Saida);
            var ep = Soma(previstos, x => x.Data, x => x.Valor, x => x.Tipo == TipoFinanceiro.Entrada)
                     + Soma(projecoes, x => x.Vencimento, x => x.Valor, x => x.Tipo == TipoFinanceiro.Entrada);
            var sp = Soma(previstos, x => x.Data, x => x.Valor, x => x.Tipo == TipoFinanceiro.Saida)
                     + Soma(projecoes, x => x.Vencimento, x => x.Valor, x => x.Tipo == TipoFinanceiro.Saida);
            var abertura = Soma(aberturas, x => x.DataSaldoInicial, x => x.SaldoInicial, _ => true);

            saldoReal += abertura + er - sr;
            // Projeção: só o previsto com vencimento de hoje em diante
            var epFuturo = Soma(previstos, x => x.Data, x => x.Valor, x => x.Tipo == TipoFinanceiro.Entrada && x.Data >= hoje)
                           + Soma(projecoes, x => x.Vencimento, x => x.Valor, x => x.Tipo == TipoFinanceiro.Entrada && x.Vencimento >= hoje);
            var spFuturo = Soma(previstos, x => x.Data, x => x.Valor, x => x.Tipo == TipoFinanceiro.Saida && x.Data >= hoje)
                           + Soma(projecoes, x => x.Vencimento, x => x.Valor, x => x.Tipo == TipoFinanceiro.Saida && x.Vencimento >= hoje);
            var futuro = fim >= hoje;
            if (futuro) saldoProj += epFuturo - spFuturo;

            linhas.Add(new LinhaFluxo(ini, fim, rotulo, er, sr, ep, sp,
                ini <= hoje ? saldoReal : null,
                futuro ? saldoProj : saldoReal,
                ini <= hoje && hoje <= fim));
        }

        var vr = vencidos.FirstOrDefault(v => v.Tipo == TipoFinanceiro.Entrada);
        var vp = vencidos.FirstOrDefault(v => v.Tipo == TipoFinanceiro.Saida);
        return new FluxoCaixa(f, linhas, saldoInicial, saldoHoje, vr?.Valor ?? 0, vr?.Qtd ?? 0, vp?.Valor ?? 0, vp?.Qtd ?? 0);
    }

    /// <summary>O que compõe um período do fluxo: movimentações realizadas e títulos/recorrências previstos.</summary>
    public async Task<DetalheFluxo> DetalheAsync(DateTime de, DateTime ate, int? conta, CancellationToken ct = default)
    {
        de = DataFinanceira.Dia(de); ate = DataFinanceira.Dia(ate);
        if ((ate - de).TotalDays > 400) ate = de.AddDays(400);
        var movQ = Validas().Where(m => m.Data >= de && m.Data <= ate && (conta == null || m.ContaBancariaId == conta));
        if (conta == null) movQ = movQ.Where(m => m.Origem != OrigemMovimentacao.Transferencia && m.Origem != OrigemMovimentacao.EstornoTransferencia);
        var movs = await movQ.Include(m => m.ContaBancaria).Include(m => m.Liquidacao)
            .OrderBy(m => m.Data).ThenBy(m => m.Id).Take(500).ToListAsync(ct);
        var titulos = await db.Financeiros.AsNoTracking().Include(t => t.Cliente).Include(t => t.Fornecedor)
            .Where(t => !t.Cancelado && !t.Pago && t.DataVencimento >= de && t.DataVencimento <= ate && (conta == null || t.ContaBancariaId == conta))
            .OrderBy(t => t.DataVencimento).ThenBy(t => t.Id).Take(500).ToListAsync(ct);
        var projecoes = (await recorrencias.ProjecoesAsync(de, ate, ct)).Where(p => conta == null || p.ContaBancariaId == conta).ToList();
        return new DetalheFluxo(de, ate, movs, titulos, projecoes);
    }

    private static IEnumerable<(DateTime Ini, DateTime Fim, string Rotulo)> Periodos(DateTime de, DateTime ate, string agrupamento)
    {
        var cultura = DataFinanceira.PtBr;
        if (agrupamento == "dia")
        {
            for (var d = de; d <= ate; d = d.AddDays(1)) yield return (d, d, d.ToString("ddd dd/MM", cultura));
        }
        else if (agrupamento == "semana")
        {
            // Semanas de segunda a domingo, cortadas nas pontas do período
            var ini = de;
            while (ini <= ate)
            {
                var domingo = ini.AddDays((7 - (int)ini.DayOfWeek) % 7);
                var fim = domingo > ate ? ate : domingo;
                yield return (ini, fim, $"{ini:dd/MM} a {fim:dd/MM}");
                ini = fim.AddDays(1);
            }
        }
        else
        {
            var ini = de;
            while (ini <= ate)
            {
                var fimMes = DataFinanceira.InicioMes(ini.Year, ini.Month).AddMonths(1).AddDays(-1);
                var fim = fimMes > ate ? ate : fimMes;
                var nome = ini.ToString("MMM/yyyy", cultura);
                yield return (ini, fim, char.ToUpper(nome[0]) + nome[1..]);
                ini = fim.AddDays(1);
            }
        }
    }

    private static string Limitar(string s, int max) => s.Length > max ? s[..max] : s;
}
