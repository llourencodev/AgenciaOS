using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Controllers;

/// <summary>Categorias financeiras (com subcategorias) e centros de custo.</summary>
[Authorize(Roles = "Admin,Equipe")]
[PermissaoFinanceira(PermissoesFinanceiras.Visualizar)]
public class CategoriasFinanceirasController(ApplicationDbContext db, FinanceiroService financeiro) : Controller
{
    public async Task<IActionResult> Index(string aba = "categorias", CancellationToken ct = default)
    {
        await financeiro.GarantirPadroesAsync(ct);
        ViewData["Aba"] = aba == "centros" ? "centros" : "categorias";
        ViewData["Categorias"] = await db.CategoriasFinanceiras.AsNoTracking().Include(c => c.CategoriaPai).OrderBy(c => c.Nome).ToListAsync(ct);
        ViewData["Centros"] = await db.CentrosCusto.AsNoTracking().OrderByDescending(c => c.Ativo).ThenBy(c => c.Nome).ToListAsync(ct);
        ViewData["UsoCategorias"] = await db.Financeiros.AsNoTracking().Where(f => f.CategoriaFinanceiraId != null)
            .GroupBy(f => f.CategoriaFinanceiraId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        ViewData["UsoCentros"] = await db.Financeiros.AsNoTracking().Where(f => f.CentroCustoId != null)
            .GroupBy(f => f.CentroCustoId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Configurar)]
    public async Task<IActionResult> SalvarCategoria(int id, string? nome, TipoFinanceiro tipo, GrupoDre grupoDre, int? categoriaPaiId, CancellationToken ct)
    {
        nome = (nome ?? "").Trim();
        var erros = new List<string>();
        if (nome.Length == 0) erros.Add("Informe o nome da categoria.");
        if (nome.Length > 100) erros.Add("Nome com no máximo 100 caracteres.");
        if (!Enum.IsDefined(tipo) || !Enum.IsDefined(grupoDre)) erros.Add("Tipo ou grupo da DRE inválido.");
        if (tipo == TipoFinanceiro.Entrada && grupoDre is not (GrupoDre.ReceitaBruta or GrupoDre.ResultadoFinanceiro))
            erros.Add("Categorias de receita ficam em \"Receita bruta\" ou \"Resultado financeiro\".");
        if (tipo == TipoFinanceiro.Saida && grupoDre == GrupoDre.ReceitaBruta)
            erros.Add("Categorias de despesa não podem ficar em \"Receita bruta\".");

        CategoriaFinanceira? c = null;
        if (id != 0)
        {
            c = await db.CategoriasFinanceiras.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c == null) return NotFound();
            if (c.Tipo != tipo) erros.Add("O tipo (receita/despesa) de uma categoria não muda depois de criada.");
        }
        if (categoriaPaiId is { } paiId)
        {
            var pai = await db.CategoriasFinanceiras.AsNoTracking().FirstOrDefaultAsync(x => x.Id == paiId, ct);
            if (pai == null) erros.Add("Categoria principal não encontrada.");
            else if (pai.Id == id) erros.Add("Uma categoria não pode ser subcategoria dela mesma.");
            else if (pai.CategoriaPaiId != null) erros.Add("Só são permitidos dois níveis (categoria e subcategoria).");
            else if (pai.Tipo != tipo) erros.Add("A subcategoria deve ser do mesmo tipo da categoria principal.");
            if (id != 0 && await db.CategoriasFinanceiras.AnyAsync(x => x.CategoriaPaiId == id, ct))
                erros.Add("Esta categoria tem subcategorias e não pode virar subcategoria.");
        }
        if (await db.CategoriasFinanceiras.AnyAsync(x => x.Id != id && x.Tipo == tipo && x.Nome.ToLower() == nome.ToLower(), ct))
            erros.Add("Já existe uma categoria com esse nome.");

        if (erros.Count > 0)
        {
            TempData["Erro"] = string.Join(" ", erros);
            return RedirectToAction(nameof(Index));
        }
        if (c == null) { c = new CategoriaFinanceira { Tipo = tipo }; db.CategoriasFinanceiras.Add(c); }
        c.Nome = nome; c.GrupoDre = grupoDre; c.CategoriaPaiId = categoriaPaiId;
        await db.SaveChangesAsync(ct);
        TempData["Sucesso"] = id == 0 ? "Categoria criada." : "Categoria atualizada.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Configurar)]
    public async Task<IActionResult> AtivarCategoria(int id, CancellationToken ct)
    {
        var c = await db.CategoriasFinanceiras.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound();
        c.Ativa = !c.Ativa;
        // Desativar a principal desativa as subcategorias junto
        if (!c.Ativa)
            foreach (var sub in await db.CategoriasFinanceiras.Where(x => x.CategoriaPaiId == id).ToListAsync(ct)) sub.Ativa = false;
        await db.SaveChangesAsync(ct);
        TempData["Sucesso"] = c.Ativa ? "Categoria reativada." : "Categoria desativada. Os lançamentos já classificados não mudam.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Configurar)]
    public async Task<IActionResult> SalvarCentro(int id, string? nome, string? codigo, string? descricao, CancellationToken ct)
    {
        nome = (nome ?? "").Trim();
        var erros = new List<string>();
        if (nome.Length == 0) erros.Add("Informe o nome do centro de custo.");
        if (nome.Length > 100 || codigo?.Trim().Length > 20 || descricao?.Trim().Length > 300) erros.Add("Algum campo passou do tamanho máximo.");
        if (await db.CentrosCusto.AnyAsync(x => x.Id != id && x.Nome.ToLower() == nome.ToLower(), ct)) erros.Add("Já existe um centro de custo com esse nome.");
        CentroCusto? c = null;
        if (id != 0)
        {
            c = await db.CentrosCusto.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c == null) return NotFound();
        }
        if (erros.Count > 0)
        {
            TempData["Erro"] = string.Join(" ", erros);
            return RedirectToAction(nameof(Index), new { aba = "centros" });
        }
        if (c == null) { c = new CentroCusto(); db.CentrosCusto.Add(c); }
        c.Nome = nome;
        c.Codigo = string.IsNullOrWhiteSpace(codigo) ? null : codigo.Trim();
        c.Descricao = string.IsNullOrWhiteSpace(descricao) ? null : descricao.Trim();
        await db.SaveChangesAsync(ct);
        TempData["Sucesso"] = id == 0 ? "Centro de custo criado." : "Centro de custo atualizado.";
        return RedirectToAction(nameof(Index), new { aba = "centros" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Configurar)]
    public async Task<IActionResult> AtivarCentro(int id, CancellationToken ct)
    {
        var c = await db.CentrosCusto.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound();
        c.Ativo = !c.Ativo;
        await db.SaveChangesAsync(ct);
        TempData["Sucesso"] = c.Ativo ? "Centro de custo reativado." : "Centro de custo desativado.";
        return RedirectToAction(nameof(Index), new { aba = "centros" });
    }
}
