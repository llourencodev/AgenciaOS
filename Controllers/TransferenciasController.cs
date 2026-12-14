using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Controllers;

/// <summary>Transferências entre contas da agência. Mexem só no caixa (saldos), nunca na DRE.</summary>
[Authorize(Roles = "Admin,Equipe")]
[PermissaoFinanceira(PermissoesFinanceiras.Visualizar)]
public class TransferenciasController(ApplicationDbContext db, CaixaService caixa, UserManager<Usuario> userManager) : Controller
{
    public async Task<IActionResult> Index(DateTime? de, DateTime? ate, int? conta, bool estornadas = true, int pagina = 1, CancellationToken ct = default)
    {
        var hoje = DataFinanceira.Hoje;
        var ini = DataFinanceira.Dia(de ?? hoje.AddDays(-89));
        var fim = DataFinanceira.Dia(ate ?? hoje);
        var q = db.TransferenciasBancarias.AsNoTracking().Include(t => t.ContaOrigem).Include(t => t.ContaDestino)
            .Where(t => t.Data >= ini && t.Data <= fim)
            .Where(t => conta == null || t.ContaOrigemId == conta || t.ContaDestinoId == conta)
            .Where(t => estornadas || !t.Estornada);
        const int porPagina = 30;
        var total = await q.CountAsync(ct);
        var paginas = Math.Max(1, (int)Math.Ceiling(total / (double)porPagina));
        pagina = Math.Clamp(pagina, 1, paginas);
        ViewData["Total"] = total;
        ViewData["TotalValor"] = await q.Where(t => !t.Estornada).SumAsync(t => t.Valor, ct);
        ViewData["Pagina"] = pagina;
        ViewData["TotalPaginas"] = paginas;
        ViewData["De"] = ini; ViewData["Ate"] = fim; ViewData["Conta"] = conta; ViewData["Estornadas"] = estornadas;
        ViewData["Contas"] = await db.ContasBancarias.AsNoTracking().OrderBy(c => c.Nome).ToListAsync(ct);
        return View(await q.OrderByDescending(t => t.Data).ThenByDescending(t => t.Id).Skip((pagina - 1) * porPagina).Take(porPagina).ToListAsync(ct));
    }

    [HttpGet]
    [PermissaoFinanceira(PermissoesFinanceiras.Baixar)]
    public async Task<IActionResult> Nova(int? origem, CancellationToken ct)
    {
        ViewData["Saldos"] = await caixa.SaldosAsync(incluirInativas: false, ct);
        ViewData["Origem"] = origem;
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Baixar)]
    public async Task<IActionResult> Salvar(int contaOrigemId, int contaDestinoId, DateTime? data, string? valor, string? descricao, string? chave, CancellationToken ct)
    {
        CaixaService.Resultado r;
        if (!Dinheiro.TryParse(valor, out var v)) r = CaixaService.Resultado.Falha("Informe um valor válido.");
        else r = await caixa.TransferirAsync(contaOrigemId, contaDestinoId, data, v, descricao, chave, await userManager.GetUserAsync(User), ct);
        if (!r.Ok)
        {
            ViewData["Erro"] = r.Erro;
            ViewData["Saldos"] = await caixa.SaldosAsync(incluirInativas: false, ct);
            ViewData["Origem"] = contaOrigemId; ViewData["Destino"] = contaDestinoId;
            ViewData["Data"] = data; ViewData["Valor"] = valor; ViewData["Descricao"] = descricao; ViewData["Chave"] = chave;
            return View("Nova");
        }
        TempData["Sucesso"] = r.JaProcessado ? "Esta transferência já tinha sido registrada." : "Transferência registrada.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.CancelarEstornar)]
    public async Task<IActionResult> Estornar(int id, string? motivo, CancellationToken ct)
    {
        var r = await caixa.EstornarTransferenciaAsync(id, motivo, await userManager.GetUserAsync(User), ct);
        if (r.Ok) TempData["Sucesso"] = "Transferência estornada. Os saldos das duas contas voltaram ao que eram.";
        else TempData["Erro"] = r.Erro;
        return RedirectToAction(nameof(Index));
    }
}
