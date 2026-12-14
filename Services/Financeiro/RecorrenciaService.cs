using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Tenancy;
using AgenciaOS.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Services.Financeiro;

using Titulo = AgenciaOS.Models.Financeiro;

/// <summary>
/// Receitas e despesas recorrentes. Cada recorrência gera um título por competência, com até
/// <see cref="HorizonteMeses"/> meses de antecedência. A geração é idempotente: o índice único
/// (recorrência, competência) impede dois títulos para o mesmo mês, mesmo com duas gerações simultâneas.
/// Um título gerado e depois cancelado não é gerado de novo.
/// </summary>
public class RecorrenciaService(ApplicationDbContext db, ITenantContext tenant, ILogger<RecorrenciaService> logger)
{
    /// <summary>Gera títulos até a competência do mês atual + 2.</summary>
    public const int HorizonteMeses = 2;

    public record Resultado(bool Ok, string? Erro = null, RecorrenciaFinanceira? Recorrencia = null, int Gerados = 0)
    {
        public static Resultado Falha(string erro) => new(false, erro);
    }

    public record Projecao(int RecorrenciaId, string Descricao, TipoFinanceiro Tipo, DateTime Competencia, DateTime Vencimento, decimal Valor, int? ContaBancariaId);

    public static readonly int[] Intervalos = [1, 2, 3, 6, 12];

    // ── Datas ─────────────────────────────────────────────────────────

    public static DateTime LimiteGeracao => DataFinanceira.InicioMes(DataFinanceira.Hoje.Year, DataFinanceira.Hoje.Month).AddMonths(HorizonteMeses);

    /// <summary>Competências da recorrência (dia 1 de cada mês), da primeira até <paramref name="ate"/> (inclusive) ou o término.</summary>
    public static IEnumerable<DateTime> Competencias(RecorrenciaFinanceira r, DateTime ate)
    {
        var intervalo = Math.Max(1, r.IntervaloMeses);
        for (var k = 0; k < 2400; k++)
        {
            var c = r.InicioCompetencia.AddMonths(k * intervalo);
            if (c > ate || (r.FimCompetencia is { } fim && c > fim)) yield break;
            yield return DataFinanceira.Dia(c);
        }
    }

    public static DateTime Vencimento(RecorrenciaFinanceira r, DateTime competencia)
    {
        var mes = competencia.AddMonths(Math.Max(0, r.MesesAposCompetencia));
        var dia = Math.Clamp(r.DiaVencimento, 1, DateTime.DaysInMonth(mes.Year, mes.Month));
        return new DateTime(mes.Year, mes.Month, dia, 0, 0, 0, DateTimeKind.Utc);
    }

    public static string DescricaoTitulo(RecorrenciaFinanceira r, DateTime competencia) => $"{r.Descricao} ({competencia:MM/yyyy})";

    // ── Geração ───────────────────────────────────────────────────────

    /// <summary>Gera os títulos que faltam (de todas as recorrências ativas da agência ou de uma).</summary>
    public async Task<int> GerarAsync(int? recorrenciaId = null, Usuario? usuario = null, CancellationToken ct = default)
    {
        if (tenant.Modo != ModoTenant.Agencia) return 0;
        var limite = LimiteGeracao;
        var recs = await db.RecorrenciasFinanceiras.AsNoTracking()
            .Where(r => r.Ativa && (recorrenciaId == null || r.Id == recorrenciaId) && r.InicioCompetencia <= limite)
            .ToListAsync(ct);
        if (recs.Count == 0) return 0;
        var ids = recs.Select(r => r.Id).ToList();
        var existentes = (await db.Financeiros.AsNoTracking().Where(f => f.RecorrenciaId != null && ids.Contains(f.RecorrenciaId.Value))
                .Select(f => new { f.RecorrenciaId, f.DataCompetencia }).ToListAsync(ct))
            .Select(x => (x.RecorrenciaId!.Value, x.DataCompetencia)).ToHashSet();

        var novos = new List<Titulo>();
        var agora = DateTime.UtcNow;
        foreach (var r in recs)
            foreach (var c in Competencias(r, limite))
            {
                if (existentes.Contains((r.Id, c))) continue;
                novos.Add(new Titulo
                {
                    Tipo = r.Tipo, Descricao = DescricaoTitulo(r, c), Valor = r.Valor, Categoria = CategoriaFinanceiro.Outros,
                    CategoriaFinanceiraId = r.CategoriaFinanceiraId, CentroCustoId = r.CentroCustoId, ClienteId = r.ClienteId,
                    FornecedorId = r.FornecedorId, ContratoId = r.ContratoId, ContaBancariaId = r.ContaBancariaId, FormaPagamento = r.FormaPagamento,
                    ResponsavelId = r.ResponsavelId, Observacoes = r.Observacoes, DataCompetencia = c, DataVencimento = Vencimento(r, c),
                    RecorrenciaId = r.Id, CriadoPorId = usuario?.Id ?? r.CriadoPorId, CriadoEm = agora, AtualizadoEm = agora
                });
            }
        if (novos.Count == 0) return 0;

        foreach (var t in novos)
            HistoricoTitulo.Registrar(db, t, usuario, "Criado",
                $"Gerado pela recorrência · {Dinheiro.Formatar(t.ValorTotal)} · competência {t.DataCompetencia:MM/yyyy} · vencimento {t.DataVencimento:dd/MM/yyyy}");
        db.Financeiros.AddRange(novos);
        try
        {
            await db.SaveChangesAsync(ct);
            return novos.Count;
        }
        catch (DbUpdateException ex)
        {
            // Outra geração simultânea criou parte deles: desfaz esta e deixa a próxima completar o que faltar
            logger.LogInformation(ex, "Geração de recorrências concorrente; nada duplicado");
            db.ChangeTracker.Clear();
            return 0;
        }
    }

    /// <summary>Ocorrências futuras ainda não geradas, para o fluxo de caixa previsto (vencimento no período).</summary>
    public async Task<List<Projecao>> ProjecoesAsync(DateTime de, DateTime ate, CancellationToken ct = default)
    {
        var recs = await db.RecorrenciasFinanceiras.AsNoTracking().Where(r => r.Ativa && r.InicioCompetencia <= ate).ToListAsync(ct);
        if (recs.Count == 0) return [];
        var ids = recs.Select(r => r.Id).ToList();
        var existentes = (await db.Financeiros.AsNoTracking().Where(f => f.RecorrenciaId != null && ids.Contains(f.RecorrenciaId.Value))
                .Select(f => new { f.RecorrenciaId, f.DataCompetencia }).ToListAsync(ct))
            .Select(x => (x.RecorrenciaId!.Value, x.DataCompetencia)).ToHashSet();
        var lista = new List<Projecao>();
        foreach (var r in recs)
            foreach (var c in Competencias(r, ate))
            {
                if (existentes.Contains((r.Id, c))) continue;
                var v = Vencimento(r, c);
                if (v < de || v > ate) continue;
                lista.Add(new Projecao(r.Id, DescricaoTitulo(r, c), r.Tipo, c, v, r.Valor, r.ContaBancariaId));
            }
        return lista;
    }

    // ── Cadastro ──────────────────────────────────────────────────────

    public async Task<Resultado> SalvarAsync(RecorrenciaForm form, Usuario? usuario, CancellationToken ct = default)
    {
        RecorrenciaFinanceira? r = null;
        var temTitulos = false;
        if (form.Id != 0)
        {
            r = await db.RecorrenciasFinanceiras.FirstOrDefaultAsync(x => x.Id == form.Id, ct);
            if (r == null) return Resultado.Falha("Recorrência não encontrada.");
            form.Tipo = r.Tipo; // o tipo nunca muda
            temTitulos = await db.Financeiros.AnyAsync(f => f.RecorrenciaId == r.Id, ct);
        }

        var erros = new List<string>();
        if (string.IsNullOrWhiteSpace(form.Descricao)) erros.Add("Informe a descrição.");
        else if (form.Descricao.Trim().Length > 280) erros.Add("A descrição pode ter no máximo 280 caracteres.");
        if (!Dinheiro.TryParse(form.Valor, out var valor) || valor <= 0) erros.Add("Informe um valor maior que zero.");
        if (valor > 999_999_999m) erros.Add("Valor acima do limite permitido.");
        if (!Intervalos.Contains(form.IntervaloMeses)) erros.Add("Frequência inválida.");
        if (form.DiaVencimento is < 1 or > 31) erros.Add("O dia de vencimento deve ser de 1 a 31.");
        if (form.MesesAposCompetencia is < 0 or > 12) erros.Add("O vencimento pode ser de 0 a 12 meses depois da competência.");
        if (form.InicioCompetencia == null) erros.Add("Informe o mês da primeira competência.");
        var inicio = form.InicioCompetencia is { } i ? DataFinanceira.InicioMes(i.Year, i.Month) : DateTime.MinValue;
        var fim = form.FimCompetencia is { } f ? DataFinanceira.InicioMes(f.Year, f.Month) : (DateTime?)null;
        if (fim != null && form.InicioCompetencia != null && fim < inicio) erros.Add("O término não pode ser antes do início.");
        if (r != null && temTitulos && (r.InicioCompetencia != inicio || r.IntervaloMeses != form.IntervaloMeses))
            erros.Add("Esta recorrência já gerou lançamentos: o início e a frequência não podem mais mudar. Encerre-a e crie outra, se precisar.");
        if (form.Observacoes?.Length > 2000) erros.Add("Observações com no máximo 2000 caracteres.");

        if (form.CategoriaFinanceiraId is not { } catId) erros.Add("Selecione a categoria financeira.");
        else
        {
            var cat = await db.CategoriasFinanceiras.AsNoTracking().FirstOrDefaultAsync(c => c.Id == catId, ct);
            if (cat == null) erros.Add("Categoria não encontrada.");
            else if (cat.Tipo != form.Tipo) erros.Add(form.Tipo == TipoFinanceiro.Entrada ? "Use uma categoria de receita." : "Use uma categoria de despesa.");
            else if (!cat.Ativa && r?.CategoriaFinanceiraId != catId) erros.Add("A categoria selecionada está desativada.");
        }
        // Inativos continuam aceitos quando já estavam na recorrência em edição
        int? ccAtual = r?.CentroCustoId, foAtual = r?.FornecedorId, coAtual = r?.ContaBancariaId;
        if (form.CentroCustoId is { } cc && !await db.CentrosCusto.AnyAsync(c => c.Id == cc && (c.Ativo || ccAtual == cc), ct))
            erros.Add("Centro de custo não encontrado ou desativado.");
        if (form.FornecedorId is { } fo && !await db.Fornecedores.AnyAsync(c => c.Id == fo && (c.Ativo || foAtual == fo), ct))
            erros.Add("Fornecedor não encontrado ou desativado.");
        if (form.ContaBancariaId is { } co && !await db.ContasBancarias.AnyAsync(c => c.Id == co && (c.Ativa || coAtual == co), ct))
            erros.Add("Conta bancária não encontrada ou desativada.");
        if (form.ClienteId is { } cl && !await db.Clientes.AnyAsync(c => c.Id == cl, ct)) erros.Add("Cliente não encontrado.");
        if (form.ContratoId is { } ctr)
        {
            var contrato = await db.Contratos.AsNoTracking().FirstOrDefaultAsync(c => c.Id == ctr, ct);
            if (contrato == null) erros.Add("Contrato não encontrado.");
            else if (form.ClienteId != null && contrato.ClienteId != form.ClienteId) erros.Add("O contrato selecionado é de outro cliente.");
        }
        if (!string.IsNullOrEmpty(form.ResponsavelId)
            && !await db.Users.AnyAsync(u => u.Id == form.ResponsavelId && u.AgenciaId == tenant.AgenciaId, ct))
            erros.Add("Responsável não encontrado.");
        if (erros.Count > 0) return Resultado.Falha(string.Join(" ", erros));

        var nova = r == null;
        r ??= new RecorrenciaFinanceira { Tipo = form.Tipo, CriadoPorId = usuario?.Id };
        r.Descricao = form.Descricao.Trim(); r.Valor = valor; r.IntervaloMeses = form.IntervaloMeses;
        r.InicioCompetencia = inicio; r.FimCompetencia = fim; r.DiaVencimento = form.DiaVencimento; r.MesesAposCompetencia = form.MesesAposCompetencia;
        r.CategoriaFinanceiraId = form.CategoriaFinanceiraId; r.CentroCustoId = form.CentroCustoId; r.ClienteId = form.ClienteId;
        r.FornecedorId = form.FornecedorId; r.ContratoId = form.ContratoId; r.ContaBancariaId = form.ContaBancariaId;
        r.FormaPagamento = form.FormaPagamento; r.ResponsavelId = Vazio(form.ResponsavelId); r.Observacoes = Vazio(form.Observacoes);
        r.AtualizadoEm = DateTime.UtcNow;
        if (nova) db.RecorrenciasFinanceiras.Add(r);
        await db.SaveChangesAsync(ct);

        var gerados = r.Ativa ? await GerarAsync(r.Id, usuario, ct) : 0;
        return new Resultado(true, null, r, gerados);
    }

    /// <summary>Encerra a recorrência (não gera mais). Opcionalmente cancela os títulos futuros ainda sem pagamento.</summary>
    public async Task<Resultado> EncerrarAsync(int id, bool cancelarFuturos, Usuario? usuario, CancellationToken ct = default)
    {
        var r = await db.RecorrenciasFinanceiras.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return Resultado.Falha("Recorrência não encontrada.");
        if (!r.Ativa) return Resultado.Falha("Esta recorrência já está encerrada.");
        r.Ativa = false;
        r.EncerradaEm = DateTime.UtcNow;
        r.AtualizadoEm = DateTime.UtcNow;
        var cancelados = 0;
        if (cancelarFuturos)
        {
            var mesAtual = DataFinanceira.InicioMes(DataFinanceira.Hoje.Year, DataFinanceira.Hoje.Month);
            var futuros = await db.Financeiros
                .Where(f => f.RecorrenciaId == id && !f.Cancelado && f.ValorPago == 0 && !f.Pago && f.DataCompetencia > mesAtual)
                .ToListAsync(ct);
            foreach (var t in futuros)
            {
                t.Cancelado = true; t.CanceladoEm = DateTime.UtcNow; t.CanceladoPorId = usuario?.Id;
                t.MotivoCancelamento = "Recorrência encerrada"; t.Versao = Guid.NewGuid(); t.AtualizadoEm = DateTime.UtcNow;
                HistoricoTitulo.Registrar(db, t, usuario, "Cancelado", "Recorrência encerrada");
            }
            cancelados = futuros.Count;
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Resultado.Falha("Algum lançamento da recorrência foi alterado ao mesmo tempo. Tente de novo.");
        }
        return new Resultado(true, null, r, cancelados);
    }

    public async Task<Resultado> ReativarAsync(int id, Usuario? usuario, CancellationToken ct = default)
    {
        var r = await db.RecorrenciasFinanceiras.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return Resultado.Falha("Recorrência não encontrada.");
        if (r.Ativa) return Resultado.Falha("Esta recorrência já está ativa.");
        r.Ativa = true; r.EncerradaEm = null; r.AtualizadoEm = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return new Resultado(true, null, r, await GerarAsync(r.Id, usuario, ct));
    }

    private static string? Vazio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>Gera os títulos recorrentes de todas as agências periodicamente (além da geração ao abrir o financeiro).</summary>
public class RecorrenciasWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<RecorrenciasWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!config.GetValue("Financeiro:GerarRecorrenciasAutomaticamente", true)) return;
        try { await Task.Delay(TimeSpan.FromMinutes(2), ct); } catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            try
            {
                List<int> agencias;
                using (var escopo = scopes.CriarEscopoSistema())
                {
                    var db = escopo.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                    agencias = await db.RecorrenciasFinanceiras.Where(r => r.Ativa).Select(r => r.AgenciaId).Distinct().ToListAsync(ct);
                }
                var total = 0;
                foreach (var agencia in agencias)
                {
                    using var escopo = scopes.CreateScope();
                    escopo.ServiceProvider.GetRequiredService<TenantContext>().UsarAgencia(agencia);
                    total += await escopo.ServiceProvider.GetRequiredService<RecorrenciaService>().GerarAsync(ct: ct);
                }
                if (total > 0) logger.LogInformation("Recorrências: {N} lançamentos gerados", total);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogError(e, "Erro ao gerar recorrências financeiras"); }
            try { await Task.Delay(TimeSpan.FromHours(6), ct); } catch (OperationCanceledException) { break; }
        }
    }
}
