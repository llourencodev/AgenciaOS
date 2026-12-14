using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using AgenciaOS.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Controllers;

/// <summary>DRE gerencial: por competência (padrão) ou por caixa, mês a mês, com filtros e detalhamento.</summary>
[Authorize(Roles = "Admin,Equipe")]
[PermissaoFinanceira(PermissoesFinanceiras.Relatorios)]
public class DreController(ApplicationDbContext db, IndicadoresService indicadores, FinanceiroService financeiro) : Controller
{
    public async Task<IActionResult> Index(FiltroDre filtro, CancellationToken ct)
    {
        await financeiro.GarantirPadroesAsync(ct);
        if (filtro.Ano == 0)
        {
            var hoje = DataFinanceira.Hoje;
            filtro.Ano = hoje.Year;
            filtro.MesInicio = 1;
            filtro.MesFim = 12;
        }
        var dre = await indicadores.DreAsync(filtro, ct);
        ViewData["Clientes"] = await db.Clientes.AsNoTracking().OrderBy(c => c.NomeEmpresa).ToListAsync(ct);
        ViewData["Centros"] = await db.CentrosCusto.AsNoTracking().OrderBy(c => c.Nome).ToListAsync(ct);
        ViewData["Orcamentos"] = await db.Orcamentos.AsNoTracking().OrderBy(o => o.Nome).ToListAsync(ct);
        return View(dre);
    }
}
