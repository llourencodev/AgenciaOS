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

/// <summary>Receitas e despesas recorrentes (mensalidades, assinaturas, aluguel...).</summary>
[Authorize(Roles = "Admin,Equipe")]
[PermissaoFinanceira(PermissoesFinanceiras.Visualizar)]
public class RecorrenciasController(ApplicationDbContext db, RecorrenciaService recorrencias, FinanceiroService financeiro,
    UserManager<Usuario> userManager, ITenantContext tenant) : Controller
{
    public async Task<IActionResult> Index(TipoFinanceiro? tipo, string situacao = "ativas", CancellationToken ct = default)
    {
        await financeiro.GarantirPadroesAsync(ct);
        var q = db.RecorrenciasFinanceiras.AsNoTracking()
            .Include(r => r.Cliente).Include(r => r.Fornecedor).Include(r => r.CategoriaFinanceira).Include(r => r.ContaBancaria)
            .Where(r => tipo == null || r.Tipo == tipo)
            .Where(r => situacao == "todas" || (situacao == "encerradas" ? !r.Ativa : r.Ativa));
        var lista = await q.OrderBy(r => r.Tipo).ThenBy(r => r.Descricao).Take(500).ToListAsync(ct);

        // Próximo vencimento em aberto de cada recorrência (títulos já gerados)
        var ids = lista.Select(r => r.Id).ToList();
        ViewData["Proximos"] = await db.Financeiros.AsNoTracking()
            .Where(f => f.RecorrenciaId != null && ids.Contains(f.RecorrenciaId.Value) && !f.Cancelado && !f.Pago)
            .GroupBy(f => f.RecorrenciaId!.Value)
            .Select(g => new { Id = g.Key, Data = g.Min(f => f.DataVencimento) })
            .ToDictionaryAsync(x => x.Id, x => x.Data, ct);
        var ativas = await db.RecorrenciasFinanceiras.AsNoTracking().Where(r => r.Ativa && r.IntervaloMeses == 1).ToListAsync(ct);
        ViewData["MensalReceber"] = ativas.Where(r => r.Tipo == TipoFinanceiro.Entrada).Sum(r => r.Valor);
        ViewData["MensalPagar"] = ativas.Where(r => r.Tipo == TipoFinanceiro.Saida).Sum(r => r.Valor);
        ViewData["Tipo"] = tipo;
        ViewData["Situacao"] = situacao;
        return View(lista);
    }

    public async Task<IActionResult> Detalhes(int id, CancellationToken ct)
    {
        var r = await db.RecorrenciasFinanceiras.AsNoTracking()
            .Include(x => x.Cliente).Include(x => x.Fornecedor).Include(x => x.CategoriaFinanceira!).ThenInclude(c => c.CategoriaPai)
            .Include(x => x.CentroCusto).Include(x => x.ContaBancaria).Include(x => x.Contrato)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return NotFound();
        ViewData["Titulos"] = await db.Financeiros.AsNoTracking().Where(f => f.RecorrenciaId == id)
            .OrderByDescending(f => f.DataCompetencia).Take(60).ToListAsync(ct);
        var hoje = DataFinanceira.Hoje;
        ViewData["Proximas"] = r.Ativa
            ? (await recorrencias.ProjecoesAsync(hoje, hoje.AddMonths(12), ct)).Where(p => p.RecorrenciaId == id).Take(6).ToList()
            : new List<RecorrenciaService.Projecao>();
        return View(r);
    }

    [HttpGet]
    [PermissaoFinanceira(PermissoesFinanceiras.Lancar)]
    public async Task<IActionResult> Form(int? id, TipoFinanceiro tipo = TipoFinanceiro.Entrada, CancellationToken ct = default)
    {
        await financeiro.GarantirPadroesAsync(ct);
        RecorrenciaForm form;
        RecorrenciaFinanceira? atual = null;
        if (id is { } rid)
        {
            atual = await db.RecorrenciasFinanceiras.AsNoTracking().FirstOrDefaultAsync(x => x.Id == rid, ct);
            if (atual == null) return NotFound();
            form = new RecorrenciaForm
            {
                Id = atual.Id, Tipo = atual.Tipo, Descricao = atual.Descricao, Valor = Dinheiro.Campo(atual.Valor), IntervaloMeses = atual.IntervaloMeses,
                InicioCompetencia = atual.InicioCompetencia, FimCompetencia = atual.FimCompetencia, DiaVencimento = atual.DiaVencimento,
                MesesAposCompetencia = atual.MesesAposCompetencia, CategoriaFinanceiraId = atual.CategoriaFinanceiraId, CentroCustoId = atual.CentroCustoId,
                ClienteId = atual.ClienteId, FornecedorId = atual.FornecedorId, ContratoId = atual.ContratoId, ContaBancariaId = atual.ContaBancariaId,
                FormaPagamento = atual.FormaPagamento, ResponsavelId = atual.ResponsavelId, Observacoes = atual.Observacoes
            };
            ViewData["TemTitulos"] = await db.Financeiros.AnyAsync(f => f.RecorrenciaId == rid, ct);
        }
        else
        {
            var hoje = DataFinanceira.Hoje;
            form = new RecorrenciaForm { Tipo = tipo, InicioCompetencia = DataFinanceira.InicioMes(hoje.Year, hoje.Month), DiaVencimento = Math.Min(hoje.Day, 28) };
        }
        await CarregarListasAsync(form.Tipo, atual, ct);
        return View(form);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Lancar)]
    public async Task<IActionResult> Salvar(RecorrenciaForm form, CancellationToken ct)
    {
        // Editar uma recorrência exige também a permissão de editar lançamentos
        if (form.Id != 0 && !(await HttpContext.RequestServices.GetRequiredService<AcessoFinanceiro>().PermissoesAsync(User)).Contains(PermissoesFinanceiras.Editar))
            return Forbid();
        var r = await recorrencias.SalvarAsync(form, await userManager.GetUserAsync(User), ct);
        if (!r.Ok)
        {
            ViewData["Erro"] = r.Erro;
            var atual = form.Id == 0 ? null : await db.RecorrenciasFinanceiras.AsNoTracking().FirstOrDefaultAsync(x => x.Id == form.Id, ct);
            if (form.Id != 0 && atual == null) return NotFound();
            if (atual != null)
            {
                form.Tipo = atual.Tipo;
                ViewData["TemTitulos"] = await db.Financeiros.AnyAsync(f => f.RecorrenciaId == atual.Id, ct);
            }
            await CarregarListasAsync(form.Tipo, atual, ct);
            return View("Form", form);
        }
        TempData["Sucesso"] = (form.Id == 0 ? "Recorrência criada." : "Recorrência atualizada. As mudanças valem para os próximos lançamentos gerados.")
                              + (r.Gerados > 0 ? $" {r.Gerados} lançamento(s) gerado(s)." : "");
        return RedirectToAction(nameof(Detalhes), new { id = r.Recorrencia!.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.CancelarEstornar)]
    public async Task<IActionResult> Encerrar(int id, bool cancelarFuturos, CancellationToken ct)
    {
        var r = await recorrencias.EncerrarAsync(id, cancelarFuturos, await userManager.GetUserAsync(User), ct);
        if (r.Ok) TempData["Sucesso"] = "Recorrência encerrada: não gera mais lançamentos." + (r.Gerados > 0 ? $" {r.Gerados} lançamento(s) futuro(s) cancelado(s)." : "");
        else TempData["Erro"] = r.Erro;
        return RedirectToAction(nameof(Detalhes), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Lancar)]
    public async Task<IActionResult> Reativar(int id, CancellationToken ct)
    {
        var r = await recorrencias.ReativarAsync(id, await userManager.GetUserAsync(User), ct);
        if (r.Ok) TempData["Sucesso"] = "Recorrência reativada." + (r.Gerados > 0 ? $" {r.Gerados} lançamento(s) gerado(s)." : "");
        else TempData["Erro"] = r.Erro;
        return RedirectToAction(nameof(Detalhes), new { id });
    }

    private async Task CarregarListasAsync(TipoFinanceiro tipo, RecorrenciaFinanceira? atual, CancellationToken ct)
    {
        int? catAtual = atual?.CategoriaFinanceiraId, ccAtual = atual?.CentroCustoId, fornAtual = atual?.FornecedorId,
             cliAtual = atual?.ClienteId, ctrAtual = atual?.ContratoId, contaAtual = atual?.ContaBancariaId;
        ViewData["Categorias"] = await db.CategoriasFinanceiras.AsNoTracking().Include(c => c.CategoriaPai)
            .Where(c => c.Tipo == tipo && (c.Ativa || c.Id == catAtual)).ToListAsync(ct);
        ViewData["Centros"] = await db.CentrosCusto.AsNoTracking().Where(c => c.Ativo || c.Id == ccAtual).OrderBy(c => c.Nome).ToListAsync(ct);
        ViewData["Fornecedores"] = await db.Fornecedores.AsNoTracking().Where(c => c.Ativo || c.Id == fornAtual).OrderBy(c => c.Nome).ToListAsync(ct);
        ViewData["Clientes"] = await db.Clientes.AsNoTracking().Where(c => c.Ativo || c.Id == cliAtual).OrderBy(c => c.NomeEmpresa).ToListAsync(ct);
        ViewData["Contratos"] = await db.Contratos.AsNoTracking().Where(c => c.Status != StatusContrato.Cancelado || c.Id == ctrAtual).OrderBy(c => c.Titulo).ToListAsync(ct);
        ViewData["Contas"] = await db.ContasBancarias.AsNoTracking().Where(c => c.Ativa || c.Id == contaAtual).OrderBy(c => c.Nome).ToListAsync(ct);
        ViewData["Usuarios"] = await userManager.Users.DaAgencia(tenant).Where(u => u.Ativo).OrderBy(u => u.Nome).ToListAsync(ct);
    }
}
