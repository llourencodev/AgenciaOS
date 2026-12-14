using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using AgenciaOS.Services.Tenancy;
using AgenciaOS.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Controllers;

/// <summary>Comissões sobre recebimentos: regras, apuração, aprovação e pagamento (vira conta a pagar).</summary>
[Authorize(Roles = "Admin,Equipe")]
[PermissaoFinanceira(PermissoesFinanceiras.Visualizar)]
public class ComissoesController(ApplicationDbContext db, ComissaoService comissoes, FinanceiroService financeiro,
    UserManager<Usuario> userManager, ITenantContext tenant) : Controller
{
    public const int PorPagina = 50;

    public async Task<IActionResult> Index(string status = "abertas", string? usuarioId = null, DateTime? de = null, DateTime? ate = null,
        int pagina = 1, CancellationToken ct = default)
    {
        await financeiro.GarantirPadroesAsync(ct);
        await comissoes.ApurarAsync(ct);

        var q = db.Comissoes.AsNoTracking()
            .Include(c => c.Usuario).Include(c => c.Regra).Include(c => c.Financeiro!).ThenInclude(f => f.Cliente)
            .AsQueryable();
        q = status switch
        {
            "todas" => q,
            "abertas" => q.Where(c => c.Status == StatusComissao.Pendente || c.Status == StatusComissao.Aprovada),
            _ when Enum.TryParse<StatusComissao>(status, out var st) => q.Where(c => c.Status == st),
            _ => q
        };
        if (!string.IsNullOrEmpty(usuarioId)) q = q.Where(c => c.UsuarioId == usuarioId);
        if (de is { } d) { var x = DataFinanceira.Dia(d); q = q.Where(c => c.DataReferencia >= x); }
        if (ate is { } a) { var x = DataFinanceira.Dia(a).AddDays(1); q = q.Where(c => c.DataReferencia < x); }

        var totais = await q.GroupBy(c => c.Status).Select(g => new { Status = g.Key, Total = g.Sum(c => c.Valor), Qtd = g.Count() }).ToListAsync(ct);
        var total = totais.Sum(t => t.Qtd);
        pagina = Math.Clamp(pagina, 1, Math.Max(1, (int)Math.Ceiling(total / (double)PorPagina)));
        var lista = await q.OrderByDescending(c => c.DataReferencia).ThenByDescending(c => c.Id)
            .Skip((pagina - 1) * PorPagina).Take(PorPagina).ToListAsync(ct);

        ViewData["Totais"] = totais.ToDictionary(t => t.Status, t => (t.Total, t.Qtd));
        ViewData["Usuarios"] = await Colaboradores().ToListAsync(ct);
        ViewData["Contas"] = await db.ContasBancarias.AsNoTracking().Where(c => c.Ativa).OrderBy(c => c.Nome).ToListAsync(ct);
        ViewData["Status"] = status;
        ViewData["UsuarioId"] = usuarioId;
        ViewData["De"] = de;
        ViewData["Ate"] = ate;
        ViewData["Pagina"] = pagina;
        ViewData["Total"] = total;
        ViewData["TemRegras"] = await db.RegrasComissao.AnyAsync(ct);
        return View(lista);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.AprovarPagamentos)]
    public async Task<IActionResult> Aprovar(int[] ids, string? returnUrl, CancellationToken ct)
    {
        var r = await comissoes.AprovarAsync(ids, await userManager.GetUserAsync(User), ct);
        Avisar(r, $"{r.Quantidade} comissão(ões) aprovada(s).");
        return Voltar(returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.CancelarEstornar)]
    public async Task<IActionResult> Cancelar(int[] ids, string? motivo, string? returnUrl, CancellationToken ct)
    {
        var r = await comissoes.CancelarAsync(ids, motivo, ct);
        Avisar(r, $"{r.Quantidade} comissão(ões) cancelada(s).");
        return Voltar(returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Lancar)]
    public async Task<IActionResult> Lancar(int[] ids, DateTime? vencimento, DateTime? competencia, int? contaBancariaId, CancellationToken ct)
    {
        var r = await comissoes.LancarPagamentoAsync(ids, vencimento, competencia, contaBancariaId, await userManager.GetUserAsync(User), ct);
        if (!r.Ok)
        {
            TempData["Erro"] = r.Erro;
            return RedirectToAction(nameof(Index));
        }
        TempData["Sucesso"] = $"Conta a pagar criada com {r.Quantidade} comissão(ões). Registre o pagamento nela quando pagar.";
        return RedirectToAction("Detalhes", "Financeiro", new { id = r.Id });
    }

    // ── Regras ────────────────────────────────────────────────────────

    public async Task<IActionResult> Regras(CancellationToken ct)
    {
        var lista = await db.RegrasComissao.AsNoTracking()
            .Include(r => r.Usuario).Include(r => r.Cliente).Include(r => r.Contrato).Include(r => r.CategoriaFinanceira).Include(r => r.Orcamento)
            .OrderByDescending(r => r.Ativa).ThenBy(r => r.Nome).Take(500).ToListAsync(ct);
        ViewData["Totais"] = await db.Comissoes.AsNoTracking().Where(c => c.Status != StatusComissao.Cancelada)
            .GroupBy(c => c.RegraComissaoId).Select(g => new { g.Key, Total = g.Sum(c => c.Valor) })
            .ToDictionaryAsync(x => x.Key, x => x.Total, ct);
        return View(lista);
    }

    [HttpGet]
    [PermissaoFinanceira(PermissoesFinanceiras.Configurar)]
    public async Task<IActionResult> Regra(int? id, CancellationToken ct)
    {
        await financeiro.GarantirPadroesAsync(ct);
        var form = new RegraComissaoForm { DataInicio = DataFinanceira.InicioMes(DataFinanceira.Hoje.Year, DataFinanceira.Hoje.Month) };
        if (id is { } rid)
        {
            var r = await db.RegrasComissao.AsNoTracking().FirstOrDefaultAsync(x => x.Id == rid, ct);
            if (r == null) return NotFound();
            form = new RegraComissaoForm
            {
                Id = r.Id, Nome = r.Nome, UsuarioId = r.UsuarioId, Percentual = r.Percentual.ToString("0.####", DataFinanceira.PtBr),
                ClienteId = r.ClienteId, ContratoId = r.ContratoId, CategoriaFinanceiraId = r.CategoriaFinanceiraId, OrcamentoId = r.OrcamentoId,
                DataInicio = r.DataInicio, DataFim = r.DataFim
            };
        }
        await ListasAsync(ct);
        return View(form);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Configurar)]
    public async Task<IActionResult> SalvarRegra(RegraComissaoForm form, CancellationToken ct)
    {
        if (form.Id != 0 && !await db.RegrasComissao.AnyAsync(r => r.Id == form.Id, ct)) return NotFound();
        var r = await comissoes.SalvarRegraAsync(form, await userManager.GetUserAsync(User), ct);
        if (!r.Ok)
        {
            TempData["Erro"] = r.Erro;
            await ListasAsync(ct);
            return View("Regra", form);
        }
        TempData["Sucesso"] = form.Id == 0
            ? "Regra criada. As comissões dos recebimentos que ela cobre já foram apuradas."
            : "Regra atualizada. Comissões já apuradas mantêm o percentual da época; a mudança vale para os próximos recebimentos.";
        await comissoes.ApurarAsync(ct);
        return RedirectToAction(nameof(Regras));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Configurar)]
    public async Task<IActionResult> AlternarRegra(int id, CancellationToken ct)
    {
        var r = await comissoes.AlternarRegraAsync(id, ct);
        if (r.Ok) TempData["Sucesso"] = "Regra atualizada.";
        else TempData["Erro"] = r.Erro;
        return RedirectToAction(nameof(Regras));
    }

    private IQueryable<Usuario> Colaboradores() =>
        userManager.Users.DaAgencia(tenant).Where(u => u.Ativo && (u.Tipo == TipoUsuario.Admin || u.Tipo == TipoUsuario.Equipe)).OrderBy(u => u.Nome);

    private async Task ListasAsync(CancellationToken ct)
    {
        ViewData["Usuarios"] = await Colaboradores().ToListAsync(ct);
        ViewData["Clientes"] = await db.Clientes.AsNoTracking().Where(c => c.Ativo).OrderBy(c => c.NomeEmpresa).ToListAsync(ct);
        ViewData["Contratos"] = await db.Contratos.AsNoTracking().Include(c => c.Cliente)
            .Where(c => c.Status != StatusContrato.Cancelado).OrderBy(c => c.Titulo).ToListAsync(ct);
        ViewData["Categorias"] = await db.CategoriasFinanceiras.AsNoTracking().Include(c => c.CategoriaPai)
            .Where(c => c.Ativa && c.Tipo == TipoFinanceiro.Entrada).ToListAsync(ct);
        ViewData["Orcamentos"] = await db.Orcamentos.AsNoTracking().Where(o => o.Status != StatusOrcamento.Cancelado).OrderBy(o => o.Nome).ToListAsync(ct);
    }

    private void Avisar(ComissaoService.Resultado r, string sucesso)
    {
        if (r.Ok) TempData["Sucesso"] = sucesso;
        else TempData["Erro"] = r.Erro;
    }

    private IActionResult Voltar(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
}
