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

/// <summary>Orçamentos de projetos e campanhas: previsto por categoria x realizado pelos lançamentos vinculados.</summary>
[Authorize(Roles = "Admin,Equipe")]
[PermissaoFinanceira(PermissoesFinanceiras.Visualizar)]
public class OrcamentosController(ApplicationDbContext db, OrcamentoService orcamentos, FinanceiroService financeiro,
    UserManager<Usuario> userManager, ITenantContext tenant) : Controller
{
    public const int PorPagina = 25;

    public async Task<IActionResult> Index(string situacao = "ativos", TipoOrcamento? tipo = null, int? clienteId = null, string? busca = null,
        int pagina = 1, CancellationToken ct = default)
    {
        await financeiro.GarantirPadroesAsync(ct);
        var q = db.Orcamentos.AsNoTracking().Include(o => o.Cliente).Include(o => o.Itens).AsQueryable();
        q = situacao switch
        {
            "todos" => q,
            "encerrados" => q.Where(o => o.Status == StatusOrcamento.Concluido || o.Status == StatusOrcamento.Cancelado),
            _ when Enum.TryParse<StatusOrcamento>(situacao, out var st) => q.Where(o => o.Status == st),
            _ => q.Where(o => o.Status != StatusOrcamento.Concluido && o.Status != StatusOrcamento.Cancelado)
        };
        if (tipo != null) q = q.Where(o => o.Tipo == tipo);
        if (clienteId != null) q = q.Where(o => o.ClienteId == clienteId);
        if (!string.IsNullOrWhiteSpace(busca))
        {
            var b = busca.Trim().ToLower();
            q = q.Where(o => o.Nome.ToLower().Contains(b) || (o.Cliente != null && o.Cliente.NomeEmpresa.ToLower().Contains(b)));
        }
        var total = await q.CountAsync(ct);
        pagina = Math.Clamp(pagina, 1, Math.Max(1, (int)Math.Ceiling(total / (double)PorPagina)));
        var lista = await q.OrderByDescending(o => o.DataInicio).ThenByDescending(o => o.Id)
            .Skip((pagina - 1) * PorPagina).Take(PorPagina).AsSplitQuery().ToListAsync(ct);

        ViewData["Analise"] = await orcamentos.OrcadoRealizadoAsync(lista, ct);
        ViewData["Clientes"] = await db.Clientes.AsNoTracking().OrderBy(c => c.NomeEmpresa).ToListAsync(ct);
        ViewData["Situacao"] = situacao;
        ViewData["TipoSel"] = tipo;
        ViewData["ClienteId"] = clienteId;
        ViewData["Busca"] = busca;
        ViewData["Pagina"] = pagina;
        ViewData["Total"] = total;
        return View();
    }

    public async Task<IActionResult> Detalhes(int id, CancellationToken ct)
    {
        var o = await orcamentos.ObterAsync(id, ct);
        if (o == null) return NotFound();
        ViewData["Analise"] = (await orcamentos.OrcadoRealizadoAsync([o], ct))[0];
        ViewData["Titulos"] = await db.Financeiros.AsNoTracking().Include(f => f.CategoriaFinanceira)
            .Where(f => f.OrcamentoId == id).OrderByDescending(f => f.DataCompetencia).ThenByDescending(f => f.Id).Take(200).ToListAsync(ct);
        return View(o);
    }

    [HttpGet]
    [PermissaoFinanceira(PermissoesFinanceiras.Lancar)]
    public async Task<IActionResult> Form(int? id, CancellationToken ct)
    {
        await financeiro.GarantirPadroesAsync(ct);
        OrcamentoForm form;
        if (id is { } oid)
        {
            var o = await db.Orcamentos.AsNoTracking().Include(x => x.Itens).FirstOrDefaultAsync(x => x.Id == oid, ct);
            if (o == null) return NotFound();
            if (o.Encerrado)
            {
                TempData["Erro"] = "Projeto/campanha concluído ou cancelado não pode ser editado. Reabra-o antes.";
                return RedirectToAction(nameof(Detalhes), new { id = oid });
            }
            form = new OrcamentoForm
            {
                Id = o.Id, Versao = o.Versao, Nome = o.Nome, Tipo = o.Tipo, ClienteId = o.ClienteId, CentroCustoId = o.CentroCustoId,
                ContratoId = o.ContratoId, ResponsavelId = o.ResponsavelId, DataInicio = o.DataInicio, DataFim = o.DataFim, Observacoes = o.Observacoes,
                Itens = o.Itens.OrderBy(i => i.Tipo).ThenBy(i => i.Id).Select(i => new OrcamentoItemForm
                {
                    Tipo = i.Tipo, CategoriaFinanceiraId = i.CategoriaFinanceiraId, Descricao = i.Descricao, Valor = Dinheiro.Campo(i.ValorPrevisto)
                }).ToList()
            };
        }
        else form = new OrcamentoForm { DataInicio = DataFinanceira.Hoje };
        await ListasAsync(ct);
        return View(form);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Lancar)]
    public async Task<IActionResult> Salvar(OrcamentoForm form, [FromServices] AcessoFinanceiro acesso, CancellationToken ct)
    {
        // Editar um orçamento existente exige também a permissão de edição
        if (form.Id != 0 && !await acesso.PermiteAsync(User, PermissoesFinanceiras.Editar)) return Forbid();
        if (form.Id != 0 && !await db.Orcamentos.AnyAsync(o => o.Id == form.Id, ct)) return NotFound();
        var r = await orcamentos.SalvarAsync(form, await userManager.GetUserAsync(User), ct);
        if (!r.Ok)
        {
            TempData["Erro"] = r.Erro;
            await ListasAsync(ct);
            return View("Form", form);
        }
        TempData["Sucesso"] = form.Id == 0 ? "Projeto/campanha criado." : "Orçamento atualizado.";
        return RedirectToAction(nameof(Detalhes), new { id = r.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Editar)]
    public async Task<IActionResult> Situacao(int id, StatusOrcamento status, string? motivo, CancellationToken ct)
    {
        var r = await orcamentos.AlterarStatusAsync(id, status, motivo, await userManager.GetUserAsync(User), ct);
        if (r.Ok) TempData["Sucesso"] = $"Situação alterada para \"{TextosGestao.Status(status)}\".";
        else TempData["Erro"] = r.Erro;
        return RedirectToAction(nameof(Detalhes), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.CancelarEstornar)]
    public async Task<IActionResult> Excluir(int id, CancellationToken ct)
    {
        var r = await orcamentos.ExcluirAsync(id, ct);
        if (!r.Ok)
        {
            TempData["Erro"] = r.Erro;
            return RedirectToAction(nameof(Detalhes), new { id });
        }
        TempData["Sucesso"] = "Projeto/campanha excluído.";
        return RedirectToAction(nameof(Index));
    }

    private async Task ListasAsync(CancellationToken ct)
    {
        ViewData["Clientes"] = await db.Clientes.AsNoTracking().Where(c => c.Ativo).OrderBy(c => c.NomeEmpresa).ToListAsync(ct);
        ViewData["Centros"] = await db.CentrosCusto.AsNoTracking().Where(c => c.Ativo).OrderBy(c => c.Nome).ToListAsync(ct);
        ViewData["Contratos"] = await db.Contratos.AsNoTracking().Include(c => c.Cliente)
            .Where(c => c.Status != StatusContrato.Cancelado).OrderBy(c => c.Titulo).ToListAsync(ct);
        ViewData["Usuarios"] = await userManager.Users.DaAgencia(tenant).Where(u => u.Ativo).OrderBy(u => u.Nome).ToListAsync(ct);
        ViewData["Categorias"] = await db.CategoriasFinanceiras.AsNoTracking().Include(c => c.CategoriaPai).Where(c => c.Ativa).ToListAsync(ct);
    }
}
