using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Armazenamento;
using AgenciaOS.Services.Suporte;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Controllers;

/// <summary>
/// Suporte: qualquer usuário da agência abre chamados (melhoria, erro, dúvida) para a equipe Midia+.
/// Cada um vê os próprios chamados; o administrador da agência vê todos os da agência.
/// A agência já é filtrada pelo DbContext; o status é atualizado só pela plataforma.
/// </summary>
[Authorize]
public class SuporteController(ApplicationDbContext db, UserManager<Usuario> userManager, SuporteService suporte,
    ServicoArquivos arquivos, ArmazenamentoOptions opcoes, ILogger<SuporteController> logger) : Controller
{
    private IQueryable<Chamado> Visiveis(Usuario u) =>
        User.IsInRole("Admin") ? db.Chamados : db.Chamados.Where(c => c.AutorId == u.Id);

    public async Task<IActionResult> Index(StatusChamado? status, CancellationToken ct)
    {
        var u = await userManager.GetUserAsync(User);
        if (u == null) return Challenge();

        var query = Visiveis(u).Include(c => c.Autor).AsQueryable();
        if (status.HasValue) query = query.Where(c => c.Status == status);

        ViewData["Status"] = status;
        ViewData["VeTodos"] = User.IsInRole("Admin");
        return View(await query.OrderByDescending(c => c.CriadoEm).Take(200).ToListAsync(ct));
    }

    [HttpGet]
    public IActionResult Novo(TipoChamado? tipo) => View(new Chamado { Tipo = tipo ?? TipoChamado.Melhoria });

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(6L * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 6L * 1024 * 1024)]
    public async Task<IActionResult> Novo([Bind(nameof(Chamado.Titulo), nameof(Chamado.Situacao), nameof(Chamado.Tipo))] Chamado dados,
        IFormFile? imagem, CancellationToken ct)
    {
        var u = await userManager.GetUserAsync(User);
        if (u == null) return Challenge();

        foreach (var k in new[] { nameof(Chamado.Autor) }) ModelState.Remove(k);
        if (!ModelState.IsValid) return View(dados);

        var r = await suporte.AbrirAsync(dados, u, imagem, $"{Request.Scheme}://{Request.Host}", ct);
        if (r.Chamado is not { } c)
        {
            ModelState.AddModelError("imagem", r.Erro ?? "Não foi possível enviar a imagem.");
            return View(dados);
        }

        TempData["Sucesso"] = $"Chamado #{c.Id} enviado! Você será avisado quando houver retorno.";
        return RedirectToAction(nameof(Detalhes), new { id = c.Id });
    }

    public async Task<IActionResult> Detalhes(int id, CancellationToken ct)
    {
        var u = await userManager.GetUserAsync(User);
        if (u == null) return Challenge();
        var c = await Visiveis(u).Include(x => x.Autor).FirstOrDefaultAsync(x => x.Id == id, ct);
        return c == null ? NotFound() : View(c);
    }

    /// <summary>Imagem do chamado: só para quem enxerga o chamado, sempre pela aplicação (nunca link público).</summary>
    [HttpGet]
    public async Task<IActionResult> Imagem(int id, CancellationToken ct)
    {
        var u = await userManager.GetUserAsync(User);
        if (u == null) return Challenge();
        var c = await Visiveis(u).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c?.ImagemChave == null) return NotFound();
        return await EntregarImagemAsync(this, c, arquivos, opcoes, logger, ct);
    }

    /// <summary>Compartilhado com o painel da plataforma.</summary>
    internal static async Task<IActionResult> EntregarImagemAsync(Controller ctrl, Chamado c, ServicoArquivos arquivos,
        ArmazenamentoOptions opcoes, ILogger logger, CancellationToken ct)
    {
        var mime = c.ImagemMime ?? "application/octet-stream";
        var inline = ValidadorArquivos.PodeExibirNoNavegador(mime);
        var nome = ValidadorArquivos.NomeSeguro(c.ImagemNome);
        var resp = ctrl.Response;
        resp.Headers.CacheControl = "private, no-store";
        resp.Headers.XContentTypeOptions = "nosniff";
        resp.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'; img-src 'self'";

        var url = arquivos.Armazenamento.GerarUrlTemporaria(c.ImagemChave!, opcoes.ExpiracaoUrl, nome, mime, inline);
        if (url != null) return ctrl.Redirect(url);

        var stream = await arquivos.Armazenamento.AbrirAsync(c.ImagemChave!, ct);
        if (stream == null)
        {
            logger.LogError("Chamado {Id} sem imagem no armazenamento ({Chave})", c.Id, c.ImagemChave);
            return ctrl.NotFound();
        }
        resp.Headers.ContentDisposition = ValidadorArquivos.ContentDisposition(nome, inline);
        return ctrl.File(stream, mime);
    }
}
