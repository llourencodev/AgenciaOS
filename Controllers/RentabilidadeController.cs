using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AgenciaOS.Controllers;

/// <summary>Rentabilidade por cliente (no período, por competência) e por projeto/campanha (vida inteira).</summary>
[Authorize(Roles = "Admin,Equipe")]
[PermissaoFinanceira(PermissoesFinanceiras.Relatorios)]
public class RentabilidadeController(IndicadoresService indicadores, ComissaoService comissoes, FinanceiroService financeiro) : Controller
{
    public async Task<IActionResult> Index(string visao = "clientes", DateTime? de = null, DateTime? ate = null, bool cancelados = false,
        CancellationToken ct = default)
    {
        await financeiro.GarantirPadroesAsync(ct);
        await comissoes.ApurarAsync(ct);
        if (visao == "orcamentos")
        {
            ViewData["Cancelados"] = cancelados;
            return View(await indicadores.PorOrcamentoAsync(cancelados, ct));
        }
        var hoje = DataFinanceira.Hoje;
        var inicio = de ?? DataFinanceira.InicioMes(hoje.Year, 1);
        var fim = ate ?? hoje;
        if (fim < inicio) (inicio, fim) = (fim, inicio);
        if ((fim.Year - inicio.Year) * 12 + fim.Month - inicio.Month > 35) inicio = DataFinanceira.InicioMes(fim.Year, fim.Month).AddMonths(-35);
        return View(await indicadores.PorClienteAsync(inicio, fim, ct));
    }
}
