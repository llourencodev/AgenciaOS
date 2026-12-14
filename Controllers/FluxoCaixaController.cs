using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using AgenciaOS.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Controllers;

/// <summary>Fluxo de caixa realizado × previsto, por dia, semana ou mês, com o detalhamento de cada período.</summary>
[Authorize(Roles = "Admin,Equipe")]
[PermissaoFinanceira(PermissoesFinanceiras.Visualizar)]
public class FluxoCaixaController(ApplicationDbContext db, CaixaService caixa, FinanceiroService financeiro) : Controller
{
    public async Task<IActionResult> Index(FiltroFluxo filtro, CancellationToken ct)
    {
        await financeiro.GarantirPadroesAsync(ct); // gera recorrências pendentes antes de projetar
        var fluxo = await caixa.FluxoAsync(filtro, ct);
        ViewData["Contas"] = await db.ContasBancarias.AsNoTracking().OrderByDescending(c => c.Ativa).ThenBy(c => c.Nome).ToListAsync(ct);
        return View(fluxo);
    }

    public async Task<IActionResult> Detalhe(DateTime de, DateTime ate, int? contaBancariaId, CancellationToken ct)
    {
        ViewData["Conta"] = contaBancariaId is { } c ? await db.ContasBancarias.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c, ct) : null;
        return View(await caixa.DetalheAsync(de, ate, contaBancariaId, ct));
    }
}
