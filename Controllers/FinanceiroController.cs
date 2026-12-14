using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Armazenamento;
using AgenciaOS.Services.Financeiro;
using AgenciaOS.Services.Tenancy;
using AgenciaOS.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Controllers;

[Authorize(Roles = "Admin,Equipe")]
[PermissaoFinanceira(PermissoesFinanceiras.Visualizar)]
public class FinanceiroController(ApplicationDbContext db, UserManager<Usuario> userManager, ITenantContext tenant,
    FinanceiroService financeiro, LiquidacaoService liquidacoes, CaixaService caixa,
    ServicoArquivos arquivos, ArmazenamentoOptions opcoesArmazenamento,
    Services.Plataforma.AuditoriaService auditoria, ILogger<FinanceiroController> logger) : Controller
{
    // ── Visão geral (indicadores completos chegam na Etapa 4) ─────────

    public async Task<IActionResult> Index(int? mes, int? ano, CancellationToken ct)
    {
        await financeiro.GarantirPadroesAsync(ct);
        var hoje = DataFinanceira.Hoje;
        var m = mes is >= 1 and <= 12 ? mes.Value : hoje.Month;
        var a = ano is >= 2000 and <= 2100 ? ano.Value : hoje.Year;
        var inicio = DataFinanceira.InicioMes(a, m);
        var fim = inicio.AddMonths(1);

        var ativos = db.Financeiros.Where(f => !f.Cancelado);
        // Realizado: cada pagamento/recebimento (inclusive parcial) pela data em que o dinheiro entrou/saiu
        var receita = await LiquidacaoService.RealizadoNoPeriodo(db, inicio, fim, TipoFinanceiro.Entrada).SumAsync(ct);
        var despesa = await LiquidacaoService.RealizadoNoPeriodo(db, inicio, fim, TipoFinanceiro.Saida).SumAsync(ct);
        // Em aberto: o que falta, pela data de vencimento (previsão)
        var abertos = ativos.Where(f => !f.Pago && f.DataVencimento >= inicio && f.DataVencimento < fim);

        ViewData["Mes"] = m;
        ViewData["Ano"] = a;
        ViewData["Receita"] = receita;
        ViewData["Despesa"] = despesa;
        ViewData["Lucro"] = receita - despesa;
        ViewData["AReceber"] = await abertos.Where(f => f.Tipo == TipoFinanceiro.Entrada).SumAsync(f => f.Valor - f.Desconto + f.Juros - f.ValorPago, ct);
        ViewData["APagar"] = await abertos.Where(f => f.Tipo == TipoFinanceiro.Saida).SumAsync(f => f.Valor - f.Desconto + f.Juros - f.ValorPago, ct);
        ViewData["Saldos"] = await caixa.SaldosAsync(incluirInativas: false, ct);
        return View();
    }

    // ── Contas a pagar / a receber ────────────────────────────────────

    public Task<IActionResult> ContasReceber(FiltroTitulos filtro, int? mes, int? ano, bool? vencidas, CancellationToken ct) =>
        Listar(TipoFinanceiro.Entrada, filtro, mes, ano, vencidas, ct);

    public Task<IActionResult> ContasPagar(FiltroTitulos filtro, int? mes, int? ano, bool? vencidas, CancellationToken ct) =>
        Listar(TipoFinanceiro.Saida, filtro, mes, ano, vencidas, ct);

    private async Task<IActionResult> Listar(TipoFinanceiro tipo, FiltroTitulos filtro, int? mes, int? ano, bool? vencidas, CancellationToken ct)
    {
        await financeiro.GarantirPadroesAsync(ct);
        filtro.Tipo = tipo;
        if (vencidas == true) filtro.Status = "vencido";
        if (filtro.De == null && filtro.Ate == null)
        {
            // Padrão (e links antigos com mes/ano): o mês inteiro
            var hoje = DataFinanceira.Hoje;
            var inicio = DataFinanceira.InicioMes(ano is >= 2000 and <= 2100 ? ano.Value : hoje.Year, mes is >= 1 and <= 12 ? mes.Value : hoje.Month);
            filtro.De = inicio;
            filtro.Ate = inicio.AddMonths(1).AddDays(-1);
        }

        var pagina = await financeiro.ListarAsync(filtro, ct);
        await CarregarListasAsync(tipo, null, ct);
        ViewData["Filtro"] = filtro;
        return View("Titulos", pagina);
    }

    public async Task<IActionResult> Detalhes(int id, CancellationToken ct)
    {
        var t = await financeiro.ObterAsync(id, ct);
        if (t == null) return NotFound();
        ViewData["Contas"] = await db.ContasBancarias.Where(c => c.Ativa).OrderBy(c => c.Nome).ToListAsync(ct);
        if (t.GrupoParcelamentoId is { } grupo)
            ViewData["Serie"] = await db.Financeiros.AsNoTracking().Where(f => f.GrupoParcelamentoId == grupo)
                .OrderBy(f => f.DataVencimento).ThenBy(f => f.ParcelaAtual).Take(150).ToListAsync(ct);
        else if (t.RecorrenciaId is { } rec)
            ViewData["Serie"] = await db.Financeiros.AsNoTracking().Where(f => f.RecorrenciaId == rec)
                .OrderByDescending(f => f.DataCompetencia).Take(24).ToListAsync(ct);
        return View(t);
    }

    [HttpGet]
    [PermissaoFinanceira(PermissoesFinanceiras.Lancar)]
    public async Task<IActionResult> Novo(TipoFinanceiro tipo = TipoFinanceiro.Entrada, CancellationToken ct = default)
    {
        await financeiro.GarantirPadroesAsync(ct);
        var hoje = DataFinanceira.Hoje;
        var form = new LancamentoForm { Tipo = tipo, DataEmissao = hoje, DataCompetencia = hoje, DataVencimento = hoje, DataPagamento = hoje };
        await CarregarListasAsync(tipo, null, ct);
        return View("Lancamento", form);
    }

    [HttpGet]
    [PermissaoFinanceira(PermissoesFinanceiras.Editar)]
    public async Task<IActionResult> Editar(int id, CancellationToken ct)
    {
        var t = await db.Financeiros.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id, ct);
        if (t == null) return NotFound();
        if (t.Cancelado)
        {
            TempData["Erro"] = "Lançamento cancelado não pode ser editado.";
            return RedirectToAction(nameof(Detalhes), new { id });
        }
        var form = new LancamentoForm
        {
            Id = t.Id, Versao = t.Versao, Tipo = t.Tipo, Descricao = t.Descricao,
            Valor = Dinheiro.Campo(t.Valor), Desconto = Dinheiro.Campo(t.Desconto), Juros = Dinheiro.Campo(t.Juros),
            DataEmissao = t.DataEmissao, DataCompetencia = t.DataCompetencia, DataVencimento = t.DataVencimento,
            CategoriaFinanceiraId = t.CategoriaFinanceiraId, CentroCustoId = t.CentroCustoId, ClienteId = t.ClienteId,
            FornecedorId = t.FornecedorId, ContratoId = t.ContratoId, ContaBancariaId = t.ContaBancariaId,
            FormaPagamento = t.FormaPagamento, NumeroDocumento = t.NumeroDocumento, ResponsavelId = t.ResponsavelId,
            Observacoes = t.Observacoes
        };
        ViewData["Pago"] = t.Pago || t.ValorPago > 0;
        await CarregarListasAsync(t.Tipo, t, ct);
        return View("Lancamento", form);
    }

    [HttpGet]
    public IActionResult Create() => RedirectToAction(nameof(Novo));

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Lancar)]
    public async Task<IActionResult> Criar(LancamentoForm form, CancellationToken ct)
    {
        form.Id = 0;
        var usuario = await userManager.GetUserAsync(User);
        var r = await financeiro.CriarAsync(form, usuario, ct);
        if (!r.Ok)
        {
            ViewData["Erro"] = r.Erro;
            await CarregarListasAsync(form.Tipo, null, ct);
            return View("Lancamento", form);
        }
        var n = r.Titulos!.Count;
        if (r.RecorrenciaId is { } recId)
        {
            TempData["Sucesso"] = $"Recorrência criada. {n} lançamento{(n == 1 ? "" : "s")} já gerado{(n == 1 ? "" : "s")}; os próximos são gerados automaticamente, {RecorrenciaService.HorizonteMeses} meses antes.";
            return RedirectToAction("Detalhes", "Recorrencias", new { id = recId });
        }
        TempData["Sucesso"] = n > 1 ? $"{n} lançamentos criados." : "Lançamento criado.";
        return n == 1 ? RedirectToAction(nameof(Detalhes), new { id = r.Titulos[0].Id }) : RedirectToLista(form.Tipo);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Editar)]
    public async Task<IActionResult> Atualizar(LancamentoForm form, CancellationToken ct)
    {
        var usuario = await userManager.GetUserAsync(User);
        var r = await financeiro.AtualizarAsync(form, usuario, ct);
        if (!r.Ok)
        {
            var atual = await db.Financeiros.AsNoTracking().FirstOrDefaultAsync(f => f.Id == form.Id, ct);
            if (atual == null) return NotFound();
            ViewData["Erro"] = r.Erro;
            ViewData["Pago"] = atual.Pago || atual.ValorPago > 0;
            form.Tipo = atual.Tipo;
            await CarregarListasAsync(atual.Tipo, atual, ct);
            return View("Lancamento", form);
        }
        TempData["Sucesso"] = "Lançamento atualizado.";
        return RedirectToAction(nameof(Detalhes), new { id = form.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Baixar)]
    public async Task<IActionResult> Baixar(int id, DateTime? data, int? contaBancariaId, MeioPagamento? forma, string? valor, string? juros,
        string? desconto, string? observacao, string? chave, string? returnUrl, CancellationToken ct)
    {
        LiquidacaoService.Resultado r;
        decimal? pago = null; decimal j = 0, d = 0;
        if (contaBancariaId is not { } conta) r = LiquidacaoService.Resultado.Falha("Selecione a conta bancária.");
        else if (!string.IsNullOrWhiteSpace(valor) && !Dinheiro.TryParse(valor, out var vp)) r = LiquidacaoService.Resultado.Falha("Valor inválido.");
        else if (!string.IsNullOrWhiteSpace(juros) && !Dinheiro.TryParse(juros, out j)) r = LiquidacaoService.Resultado.Falha("Juros inválidos.");
        else if (!string.IsNullOrWhiteSpace(desconto) && !Dinheiro.TryParse(desconto, out d)) r = LiquidacaoService.Resultado.Falha("Desconto inválido.");
        else
        {
            if (!string.IsNullOrWhiteSpace(valor) && Dinheiro.TryParse(valor, out var v)) pago = v;
            r = await liquidacoes.LiquidarAsync(new LiquidacaoService.Pedido(id, data ?? DataFinanceira.Hoje, conta, forma, pago, j, d, observacao, chave),
                await userManager.GetUserAsync(User), ct);
        }
        if (r.Ok) TempData["Sucesso"] = r.JaProcessado ? "Este pagamento/recebimento já tinha sido registrado." : "Baixa registrada.";
        else TempData["Erro"] = r.Erro;
        return Voltar(returnUrl, id);
    }

    /// <summary>Baixa em lote: liquida o saldo de todos os títulos selecionados (tudo ou nada).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Baixar)]
    public async Task<IActionResult> BaixarLote(int[]? ids, DateTime? data, int? contaBancariaId, MeioPagamento? forma, string? chave, string? returnUrl, CancellationToken ct)
    {
        var r = contaBancariaId is not { } conta
            ? LiquidacaoService.Resultado.Falha("Selecione a conta bancária.")
            : await liquidacoes.LiquidarLoteAsync(ids ?? [], data ?? DataFinanceira.Hoje, conta, forma, chave, await userManager.GetUserAsync(User), ct);
        if (r.Ok) TempData["Sucesso"] = r.JaProcessado ? "Esta baixa em lote já tinha sido registrada." : $"{r.Quantidade} lançamento{(r.Quantidade == 1 ? "" : "s")} liquidado{(r.Quantidade == 1 ? "" : "s")}.";
        else TempData["Erro"] = r.Erro;
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(ContasReceber));
    }

    /// <summary>Estorna todos os pagamentos/recebimentos do título.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.CancelarEstornar)]
    public async Task<IActionResult> EstornarBaixa(int id, string? motivo, string? returnUrl, CancellationToken ct)
    {
        var r = await liquidacoes.EstornarTodasAsync(id, motivo, await userManager.GetUserAsync(User), ct);
        if (r.Ok) TempData["Sucesso"] = "Baixa estornada. O lançamento voltou a ficar em aberto.";
        else TempData["Erro"] = r.Erro;
        return Voltar(returnUrl, id);
    }

    /// <summary>Estorna um pagamento/recebimento específico (ex.: uma parcela de um pagamento parcial).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.CancelarEstornar)]
    public async Task<IActionResult> EstornarLiquidacao(int id, string? motivo, CancellationToken ct)
    {
        var tituloId = await db.LiquidacoesFinanceiras.Where(l => l.Id == id).Select(l => (int?)l.FinanceiroId).FirstOrDefaultAsync(ct);
        if (tituloId == null) return NotFound();
        var r = await liquidacoes.EstornarAsync(id, motivo, await userManager.GetUserAsync(User), ct);
        if (r.Ok) TempData["Sucesso"] = "Pagamento/recebimento estornado. O valor voltou para o saldo em aberto.";
        else TempData["Erro"] = r.Erro;
        return RedirectToAction(nameof(Detalhes), new { id = tituloId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.CancelarEstornar)]
    public async Task<IActionResult> Cancelar(int id, string? motivo, string? returnUrl, CancellationToken ct)
    {
        Avisar(await financeiro.CancelarAsync(id, motivo, await userManager.GetUserAsync(User), ct), "Lançamento cancelado.");
        return Voltar(returnUrl, id);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.CancelarEstornar)]
    public async Task<IActionResult> Reativar(int id, string? returnUrl, CancellationToken ct)
    {
        Avisar(await financeiro.ReativarAsync(id, await userManager.GetUserAsync(User), ct), "Lançamento reativado.");
        return Voltar(returnUrl, id);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.CancelarEstornar)]
    public async Task<IActionResult> Excluir(int id, CancellationToken ct)
    {
        var r = await financeiro.ExcluirAsync(id, ct);
        if (!r.Ok)
        {
            TempData["Erro"] = r.Erro;
            return RedirectToAction(nameof(Detalhes), new { id });
        }
        var t = r.Titulos![0];
        await auditoria.RegistrarAsync("financeiro.excluir", tenant.AgenciaId, "Financeiro", id.ToString(),
            new { t.Descricao, t.Valor, Tipo = t.Tipo.ToString(), Vencimento = t.DataVencimento }, ct);
        TempData["Sucesso"] = "Lançamento excluído.";
        return RedirectToLista(t.Tipo);
    }

    // ── Anexos ────────────────────────────────────────────────────────

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Editar)]
    [RequestSizeLimit(FinanceiroService.TamanhoMaximoAnexo + 1024 * 1024)]
    public async Task<IActionResult> Anexar(int id, IFormFile? arquivo, CancellationToken ct)
    {
        Avisar(await financeiro.AnexarAsync(id, arquivo, await userManager.GetUserAsync(User), ct), "Anexo enviado.");
        return RedirectToAction(nameof(Detalhes), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> Anexo(int id, CancellationToken ct)
    {
        var a = await db.AnexosFinanceiros.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct); // filtro global: só da agência
        if (a == null) return NotFound();

        var inline = ValidadorArquivos.PodeExibirNoNavegador(a.TipoMime);
        var nome = ValidadorArquivos.NomeSeguro(a.NomeOriginal);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'; img-src 'self'; style-src 'unsafe-inline'";

        var url = arquivos.Armazenamento.GerarUrlTemporaria(a.ChaveArmazenamento, opcoesArmazenamento.ExpiracaoUrl, nome, a.TipoMime, inline);
        if (url != null) return Redirect(url);
        var stream = await arquivos.Armazenamento.AbrirAsync(a.ChaveArmazenamento, ct);
        if (stream == null)
        {
            logger.LogError("Anexo financeiro {Id} ausente no armazenamento ({Chave})", a.Id, a.ChaveArmazenamento);
            return NotFound();
        }
        Response.Headers.ContentDisposition = ValidadorArquivos.ContentDisposition(nome, inline);
        return File(stream, a.TipoMime);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Editar)]
    public async Task<IActionResult> RemoverAnexo(int id, CancellationToken ct)
    {
        var financeiroId = await db.AnexosFinanceiros.Where(a => a.Id == id).Select(a => (int?)a.FinanceiroId).FirstOrDefaultAsync(ct);
        if (financeiroId == null) return NotFound();
        Avisar(await financeiro.RemoverAnexoAsync(id, await userManager.GetUserAsync(User), ct), "Anexo removido.");
        return RedirectToAction(nameof(Detalhes), new { id = financeiroId });
    }

    // ── Relatório anual (os relatórios completos chegam na Etapa 5) ──

    [PermissaoFinanceira(PermissoesFinanceiras.Relatorios)]
    public async Task<IActionResult> Relatorio(int? ano, CancellationToken ct)
    {
        await financeiro.GarantirPadroesAsync(ct);
        ano ??= DataFinanceira.Hoje.Year;
        var inicio = DataFinanceira.InicioMes(ano.Value, 1);
        var fim = inicio.AddYears(1);

        // Realizado: cada pagamento/recebimento (inclusive parcial) pela data dele. Pendente: o que falta, pelo vencimento.
        var realizados = await db.LiquidacoesFinanceiras.AsNoTracking()
            .Where(l => !l.Estornada && l.Data >= inicio && l.Data < fim)
            .Select(l => new
            {
                l.Data, l.Financeiro!.Tipo, ValorTotal = l.ValorPrincipal + l.Juros - l.Desconto,
                Cliente = l.Financeiro.Cliente != null ? l.Financeiro.Cliente.NomeEmpresa : null,
                Categoria = l.Financeiro.CategoriaFinanceira != null ? l.Financeiro.CategoriaFinanceira.Nome : null
            })
            .ToListAsync(ct);
        var pendentes = await db.Financeiros.AsNoTracking()
            .Where(f => !f.Cancelado && !f.Pago && f.DataVencimento >= inicio && f.DataVencimento < fim)
            .Select(f => new { f.DataVencimento, Valor = f.Valor - f.Desconto + f.Juros - f.ValorPago })
            .ToListAsync(ct);

        var cultura = DataFinanceira.PtBr;
        var porMes = Enumerable.Range(1, 12).Select(m => new
        {
            Mes = m,
            NomeMes = new DateTime(ano.Value, m, 1).ToString("MMM", cultura),
            Receita = realizados.Where(f => f.Data.Month == m && f.Tipo == TipoFinanceiro.Entrada).Sum(f => f.ValorTotal),
            Despesa = realizados.Where(f => f.Data.Month == m && f.Tipo == TipoFinanceiro.Saida).Sum(f => f.ValorTotal),
            Pendente = pendentes.Where(f => f.DataVencimento.Month == m).Sum(f => f.Valor),
        }).ToList();

        var porCliente = realizados
            .Where(f => f.Cliente != null && f.Tipo == TipoFinanceiro.Entrada)
            .GroupBy(f => f.Cliente!)
            .Select(g => new { Cliente = g.Key, Total = g.Sum(f => f.ValorTotal) })
            .OrderByDescending(g => g.Total)
            .Take(10)
            .ToList();

        var porCategoria = realizados
            .GroupBy(f => new { Nome = f.Categoria ?? "Sem categoria", f.Tipo })
            .Select(g => new { Categoria = g.Key.Nome, Total = g.Sum(f => f.ValorTotal), Tipo = g.Key.Tipo })
            .OrderByDescending(g => g.Total)
            .ToList();

        var totalReceita = realizados.Where(f => f.Tipo == TipoFinanceiro.Entrada).Sum(f => f.ValorTotal);
        var totalDespesa = realizados.Where(f => f.Tipo == TipoFinanceiro.Saida).Sum(f => f.ValorTotal);
        ViewData["Ano"] = ano;
        ViewData["PorMes"] = porMes;
        ViewData["PorCliente"] = porCliente;
        ViewData["PorCategoria"] = porCategoria;
        ViewData["TotalReceita"] = totalReceita;
        ViewData["TotalDespesa"] = totalDespesa;
        ViewData["TotalLucro"] = totalReceita - totalDespesa;
        return View();
    }

    // ── Apoio ─────────────────────────────────────────────────────────

    private async Task CarregarListasAsync(TipoFinanceiro tipo, Models.Financeiro? atual, CancellationToken ct)
    {
        // Inativos só aparecem quando já estão no lançamento em edição
        int? catAtual = atual?.CategoriaFinanceiraId, ccAtual = atual?.CentroCustoId, fornAtual = atual?.FornecedorId,
             cliAtual = atual?.ClienteId, ctrAtual = atual?.ContratoId, contaAtual = atual?.ContaBancariaId;
        ViewData["Categorias"] = await db.CategoriasFinanceiras.AsNoTracking().Include(c => c.CategoriaPai)
            .Where(c => c.Tipo == tipo && (c.Ativa || c.Id == catAtual))
            .ToListAsync(ct);
        ViewData["Centros"] = await db.CentrosCusto.AsNoTracking()
            .Where(c => c.Ativo || c.Id == ccAtual).OrderBy(c => c.Nome).ToListAsync(ct);
        ViewData["Fornecedores"] = await db.Fornecedores.AsNoTracking()
            .Where(c => c.Ativo || c.Id == fornAtual).OrderBy(c => c.Nome).ToListAsync(ct);
        ViewData["Clientes"] = await db.Clientes.AsNoTracking()
            .Where(c => c.Ativo || c.Id == cliAtual).OrderBy(c => c.NomeEmpresa).ToListAsync(ct);
        ViewData["Contratos"] = await db.Contratos.AsNoTracking()
            .Where(c => c.Status != StatusContrato.Cancelado || c.Id == ctrAtual).OrderBy(c => c.Titulo).ToListAsync(ct);
        ViewData["Contas"] = await db.ContasBancarias.AsNoTracking()
            .Where(c => c.Ativa || c.Id == contaAtual).OrderBy(c => c.Nome).ToListAsync(ct);
        ViewData["Usuarios"] = await userManager.Users.DaAgencia(tenant).Where(u => u.Ativo).OrderBy(u => u.Nome).ToListAsync(ct);
    }

    private void Avisar(FinanceiroService.Resultado r, string sucesso)
    {
        if (r.Ok) TempData["Sucesso"] = sucesso;
        else TempData["Erro"] = r.Erro;
    }

    private IActionResult Voltar(string? returnUrl, int id) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Detalhes), new { id });

    private IActionResult RedirectToLista(TipoFinanceiro tipo) =>
        RedirectToAction(tipo == TipoFinanceiro.Entrada ? nameof(ContasReceber) : nameof(ContasPagar));
}
