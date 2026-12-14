using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using AgenciaOS.Services.Plataforma;
using AgenciaOS.Services.Tenancy;
using AgenciaOS.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Controllers;

/// <summary>
/// Central de relatórios financeiros: telas com filtros e exportação em Excel (.xlsx) e PDF
/// dos relatórios novos e das telas de gestão (DRE, fluxo, rentabilidade, comissões, extrato).
/// Tudo exige a permissão "Relatórios".
/// </summary>
[Authorize(Roles = "Admin,Equipe")]
[PermissaoFinanceira(PermissoesFinanceiras.Relatorios)]
public class RelatoriosFinanceirosController(ApplicationDbContext db, RelatoriosFinanceirosService relatorios, FinanceiroService financeiro,
    ComissaoService comissoes, IntegridadeFinanceiraService integridade, AuditoriaService auditoria, ITenantContext tenant,
    UserManager<Usuario> userManager) : Controller
{
    public const int PorPagina = 100;

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        await CarregarListasAsync(ct);
        return View();
    }

    // ── Relatórios com tela própria ───────────────────────────────────

    public async Task<IActionResult> Titulos(FiltroTitulos filtro, string? formato, int? mes, int? ano, bool? vencidas, int pagina = 1,
        CancellationToken ct = default)
    {
        await financeiro.GarantirPadroesAsync(ct);
        if (vencidas == true) filtro.Status = "vencido";
        if (filtro.De == null && filtro.Ate == null)
        {
            // Mesmo padrão da tela de contas: o mês inteiro (ou o mês/ano dos links antigos)
            var hoje = DataFinanceira.Hoje;
            filtro.De = DataFinanceira.InicioMes(ano is >= 2000 and <= 2100 ? ano.Value : hoje.Year, mes is >= 1 and <= 12 ? mes.Value : hoje.Month);
            filtro.Ate = filtro.De.Value.AddMonths(1).AddDays(-1);
        }
        var t = await relatorios.TitulosAsync(filtro, ct);
        if (Exportar(formato)) return await ArquivoAsync(t, formato!, ct);
        await CarregarListasAsync(ct);
        ViewData["Filtro"] = filtro;
        ViewData["Pagina"] = pagina;
        return View(t);
    }

    public async Task<IActionResult> Liquidacoes(RelatoriosFinanceirosService.FiltroLiquidacoes filtro, string? formato, int pagina = 1,
        CancellationToken ct = default)
    {
        var t = await relatorios.LiquidacoesAsync(filtro, ct);
        if (Exportar(formato)) return await ArquivoAsync(t, formato!, ct);
        await CarregarListasAsync(ct);
        ViewData["Filtro"] = filtro;
        ViewData["Pagina"] = pagina;
        return View(t);
    }

    public async Task<IActionResult> Inadimplencia(TipoFinanceiro tipo = TipoFinanceiro.Entrada, int? clienteId = null, string? faixa = null,
        string? formato = null, int pagina = 1, CancellationToken ct = default)
    {
        await financeiro.GarantirPadroesAsync(ct);
        var t = await relatorios.InadimplenciaAsync(tipo, clienteId, faixa, ct);
        if (Exportar(formato)) return await ArquivoAsync(t, formato!, ct);
        await CarregarListasAsync(ct);
        ViewData["Tipo"] = tipo;
        ViewData["ClienteId"] = clienteId;
        ViewData["Faixa"] = faixa;
        ViewData["Pagina"] = pagina;
        return View(t);
    }

    // ── Exportação das telas de gestão (mesmos filtros da tela) ──────

    public async Task<IActionResult> Dre(FiltroDre filtro, string? formato, CancellationToken ct)
    {
        if (!Exportar(formato)) return RedirectToAction("Index", "Dre", filtro);
        await financeiro.GarantirPadroesAsync(ct);
        if (filtro.Ano == 0) { filtro.Ano = DataFinanceira.Hoje.Year; filtro.MesInicio = 1; filtro.MesFim = 12; }
        return await ArquivoAsync(await relatorios.DreAsync(filtro, ct), formato!, ct);
    }

    public async Task<IActionResult> Fluxo(FiltroFluxo filtro, string? formato, CancellationToken ct)
    {
        if (!Exportar(formato)) return RedirectToAction("Index", "FluxoCaixa", filtro);
        await financeiro.GarantirPadroesAsync(ct);
        return await ArquivoAsync(await relatorios.FluxoAsync(filtro, ct), formato!, ct);
    }

    public async Task<IActionResult> Rentabilidade(string visao = "clientes", DateTime? de = null, DateTime? ate = null, bool cancelados = false,
        string? formato = null, CancellationToken ct = default)
    {
        if (!Exportar(formato)) return RedirectToAction("Index", "Rentabilidade", new { visao, de, ate, cancelados });
        await financeiro.GarantirPadroesAsync(ct);
        await comissoes.ApurarAsync(ct);
        return await ArquivoAsync(await relatorios.RentabilidadeAsync(visao, de, ate, cancelados, ct), formato!, ct);
    }

    public async Task<IActionResult> Comissoes(string status = "abertas", string? usuarioId = null, DateTime? de = null, DateTime? ate = null,
        string? formato = null, CancellationToken ct = default)
    {
        if (!Exportar(formato)) return RedirectToAction("Index", "Comissoes", new { status, usuarioId, de, ate });
        await financeiro.GarantirPadroesAsync(ct);
        await comissoes.ApurarAsync(ct);
        return await ArquivoAsync(await relatorios.ComissoesAsync(status, usuarioId, de, ate, ct), formato!, ct);
    }

    public async Task<IActionResult> Extrato(int id, DateTime? de, DateTime? ate, string? formato, CancellationToken ct)
    {
        if (!Exportar(formato)) return RedirectToAction("Detalhes", "ContasBancarias", new { id, de, ate });
        var t = await relatorios.ExtratoAsync(id, de, ate, ct);
        return t == null ? NotFound() : await ArquivoAsync(t, formato!, ct);
    }

    // ── Integridade ───────────────────────────────────────────────────

    public async Task<IActionResult> Integridade(CancellationToken ct) => View(await integridade.VerificarAsync(ct));

    // ── Apoio ─────────────────────────────────────────────────────────

    private static bool Exportar(string? formato) => formato is "xlsx" or "pdf";

    private async Task<IActionResult> ArquivoAsync(TabelaRelatorio t, string formato, CancellationToken ct)
    {
        var agencia = await relatorios.NomeAgenciaAsync(ct);
        var excel = formato == "xlsx";
        var bytes = excel ? ExportadorRelatorios.Excel(t, agencia) : ExportadorRelatorios.Pdf(t, agencia);
        await auditoria.RegistrarAsync("financeiro.relatorio.exportar", tenant.AgenciaId, "Relatorio", t.Titulo,
            new { formato, linhas = t.Linhas.Count, usuario = userManager.GetUserId(User) }, ct);
        return File(bytes, excel ? ExportadorRelatorios.MimeExcel : ExportadorRelatorios.MimePdf, ExportadorRelatorios.NomeArquivo(t, formato));
    }

    private async Task CarregarListasAsync(CancellationToken ct)
    {
        ViewData["Clientes"] = await db.Clientes.AsNoTracking().OrderBy(c => c.NomeEmpresa).ToListAsync(ct);
        ViewData["Fornecedores"] = await db.Fornecedores.AsNoTracking().OrderBy(c => c.Nome).ToListAsync(ct);
        ViewData["Contas"] = await db.ContasBancarias.AsNoTracking().OrderByDescending(c => c.Ativa).ThenBy(c => c.Nome).ToListAsync(ct);
        ViewData["Categorias"] = await db.CategoriasFinanceiras.AsNoTracking().Include(c => c.CategoriaPai)
            .OrderBy(c => c.Tipo).ThenBy(c => c.Nome).ToListAsync(ct);
        ViewData["Centros"] = await db.CentrosCusto.AsNoTracking().OrderBy(c => c.Nome).ToListAsync(ct);
        ViewData["Orcamentos"] = await db.Orcamentos.AsNoTracking().OrderBy(o => o.Nome).ToListAsync(ct);
    }
}
