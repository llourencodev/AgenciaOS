using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Controllers;

/// <summary>Cadastro de fornecedores (usado nas contas a pagar). Faz parte do módulo Financeiro.</summary>
[Authorize(Roles = "Admin,Equipe")]
[PermissaoFinanceira(PermissoesFinanceiras.Visualizar)]
public class FornecedoresController(ApplicationDbContext db) : Controller
{
    public async Task<IActionResult> Index(string? busca, string situacao = "ativos", int pagina = 1, CancellationToken ct = default)
    {
        var q = db.Fornecedores.AsNoTracking();
        if (situacao == "ativos") q = q.Where(f => f.Ativo);
        else if (situacao == "inativos") q = q.Where(f => !f.Ativo);
        if (!string.IsNullOrWhiteSpace(busca))
        {
            var b = busca.Trim().ToLower();
            q = q.Where(f => f.Nome.ToLower().Contains(b) || (f.Documento != null && f.Documento.Contains(b)) || (f.Email != null && f.Email.ToLower().Contains(b)));
        }
        const int porPagina = 25;
        var total = await q.CountAsync(ct);
        pagina = Math.Clamp(pagina, 1, Math.Max(1, (int)Math.Ceiling(total / (double)porPagina)));
        var itens = await q.OrderBy(f => f.Nome).Skip((pagina - 1) * porPagina).Take(porPagina).ToListAsync(ct);

        // Total em aberto e pago por fornecedor (só da página)
        var ids = itens.Select(f => f.Id).ToList();
        ViewData["Totais"] = await db.Financeiros.AsNoTracking()
            .Where(f => f.FornecedorId != null && ids.Contains(f.FornecedorId.Value) && !f.Cancelado)
            .GroupBy(f => f.FornecedorId!.Value)
            .Select(g => new { Id = g.Key, Aberto = g.Where(f => !f.Pago).Sum(f => f.Valor - f.Desconto + f.Juros), Pago = g.Where(f => f.Pago).Sum(f => f.Valor - f.Desconto + f.Juros) })
            .ToDictionaryAsync(x => x.Id, x => (x.Aberto, x.Pago), ct);

        ViewData["Busca"] = busca;
        ViewData["Situacao"] = situacao;
        ViewData["Pagina"] = pagina;
        ViewData["TotalPaginas"] = Math.Max(1, (int)Math.Ceiling(total / (double)porPagina));
        ViewData["Total"] = total;
        return View(itens);
    }

    [HttpGet]
    [PermissaoFinanceira(PermissoesFinanceiras.Lancar)]
    public async Task<IActionResult> Form(int? id, CancellationToken ct)
    {
        if (id == null) return View(new Fornecedor());
        var f = await db.Fornecedores.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return f == null ? NotFound() : View(f);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Lancar)]
    public async Task<IActionResult> Salvar(int id, string? nome, string? documento, string? email, string? telefone, string? contato,
        string? chavePix, string? observacoes, CancellationToken ct)
    {
        var dados = new Fornecedor
        {
            Id = id, Nome = (nome ?? "").Trim(), Documento = Limpo(documento), Email = Limpo(email), Telefone = Limpo(telefone),
            Contato = Limpo(contato), ChavePix = Limpo(chavePix), Observacoes = Limpo(observacoes)
        };
        var erros = Validar(dados);
        if (erros.Count > 0)
        {
            ViewData["Erro"] = string.Join(" ", erros);
            return View("Form", dados);
        }

        Fornecedor f;
        if (id == 0)
        {
            f = new Fornecedor();
            db.Fornecedores.Add(f);
        }
        else
        {
            var existente = await db.Fornecedores.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (existente == null) return NotFound();
            f = existente;
        }
        f.Nome = dados.Nome; f.Documento = dados.Documento; f.Email = dados.Email; f.Telefone = dados.Telefone;
        f.Contato = dados.Contato; f.ChavePix = dados.ChavePix; f.Observacoes = dados.Observacoes;
        await db.SaveChangesAsync(ct);
        TempData["Sucesso"] = id == 0 ? "Fornecedor cadastrado." : "Fornecedor atualizado.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Lancar)]
    public async Task<IActionResult> Ativar(int id, CancellationToken ct)
    {
        var f = await db.Fornecedores.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (f == null) return NotFound();
        f.Ativo = !f.Ativo;
        await db.SaveChangesAsync(ct);
        TempData["Sucesso"] = f.Ativo ? "Fornecedor reativado." : "Fornecedor desativado. Os lançamentos dele continuam no histórico.";
        return RedirectToAction(nameof(Index));
    }

    internal static List<string> Validar(Fornecedor f)
    {
        var erros = new List<string>();
        if (string.IsNullOrWhiteSpace(f.Nome)) erros.Add("Informe o nome do fornecedor.");
        else if (f.Nome.Length > 150) erros.Add("Nome com no máximo 150 caracteres.");
        if (f.Documento != null)
        {
            var dig = new string(f.Documento.Where(char.IsDigit).ToArray());
            if (dig.Length is not (11 or 14)) erros.Add("CPF/CNPJ deve ter 11 ou 14 dígitos.");
        }
        if (f.Email != null && (f.Email.Length > 256 || !f.Email.Contains('@'))) erros.Add("E-mail inválido.");
        if (f.Telefone?.Length > 30) erros.Add("Telefone muito longo.");
        if (f.Contato?.Length > 100) erros.Add("Contato muito longo.");
        if (f.ChavePix?.Length > 150) erros.Add("Chave PIX muito longa.");
        if (f.Observacoes?.Length > 1000) erros.Add("Observações com no máximo 1000 caracteres.");
        return erros;
    }

    private static string? Limpo(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
