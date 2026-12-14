using System.Text.Encodings.Web;
using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Armazenamento;
using AgenciaOS.Services.Email;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Services.Suporte;

/// <summary>
/// Chamados de suporte: gravação com imagem opcional e avisos.
/// - Ao abrir: e-mail para a equipe da plataforma (SuperAdmin).
/// - Ao responder/mudar status: notificação no sino para quem abriu.
/// </summary>
public class SuporteService(ApplicationDbContext db, ServicoArquivos arquivos, UserManager<Usuario> userManager,
    IEnviadorEmail email, EmailOptions emailOpt, ILogger<SuporteService> logger)
{
    /// <summary>Prints costumam ter poucos MB; 5 MB evita anexos enormes no armazenamento.</summary>
    public const long TamanhoMaximoImagem = 5L * 1024 * 1024;

    public record Resultado(Chamado? Chamado, string? Erro);

    /// <summary>Grava o chamado na agência atual (o DbContext carimba e protege o AgenciaId).</summary>
    public async Task<Resultado> AbrirAsync(Chamado dados, Usuario autor, IFormFile? imagem, string urlBase, CancellationToken ct = default)
    {
        if (autor.AgenciaId is not int agenciaId) return new(null, "Usuário sem agência.");

        var chamado = new Chamado
        {
            Titulo = dados.Titulo.Trim(),
            Situacao = dados.Situacao.Trim(),
            Tipo = Enum.IsDefined(dados.Tipo) ? dados.Tipo : TipoChamado.Melhoria,
            Status = StatusChamado.Aberto,
            AutorId = autor.Id,
        };

        if (imagem is { Length: > 0 })
        {
            var r = await arquivos.GravarAsync(imagem, ext => ChavesArmazenamento.Suporte(agenciaId, ext),
                ValidadorArquivos.ExtensoesImagemSuporte, TamanhoMaximoImagem, ct);
            if (r.Arquivo is not { } g) return new(null, r.Erro);
            chamado.ImagemChave = g.Chave;
            chamado.ImagemNome = g.NomeSeguro;
            chamado.ImagemMime = g.Mime;
            chamado.ImagemTamanho = g.Tamanho;
        }

        db.Chamados.Add(chamado);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            if (chamado.ImagemChave is { } chave)
                await arquivos.Armazenamento.ExcluirAsync(chave, CancellationToken.None); // não deixa objeto órfão
            throw;
        }

        await AvisarPlataformaAsync(chamado, autor, urlBase, ct);
        return new(chamado, null);
    }

    /// <summary>Melhor esforço: falha no e-mail não impede a abertura do chamado.</summary>
    private async Task AvisarPlataformaAsync(Chamado c, Usuario autor, string urlBase, CancellationToken ct)
    {
        try
        {
            var agencia = await db.Agencias.AsNoTracking().Where(a => a.Id == c.AgenciaId)
                .Select(a => string.IsNullOrWhiteSpace(a.NomeFantasia) ? a.Nome : a.NomeFantasia).FirstOrDefaultAsync(ct) ?? "agência";
            var destinatarios = (await userManager.GetUsersInRoleAsync("SuperAdmin"))
                .Where(u => u.Ativo && !string.IsNullOrWhiteSpace(u.Email)).Select(u => u.Email!).Distinct().ToList();
            if (destinatarios.Count == 0) return;

            static string H(string s) => HtmlEncoder.Default.Encode(s);
            var resumo = c.Situacao.Length > 400 ? c.Situacao[..400] + "…" : c.Situacao;
            var link = $"{(emailOpt.UrlBase ?? urlBase).TrimEnd('/')}/Plataforma/Chamado/{c.Id}";
            foreach (var para in destinatarios)
                await email.EnviarAsync(TemplatesEmail.Montar(para,
                    $"Novo chamado de suporte #{c.Id}: {c.Titulo}",
                    $"Novo chamado: {c.Tipo.Nome()}",
                    $"<strong>{H(autor.NomeCompleto)}</strong> ({H(agencia)}) abriu o chamado <strong>#{c.Id} · {H(c.Titulo)}</strong>.<br><br>{H(resumo).Replace("\n", "<br>")}"
                        + (c.TemImagem ? "<br><br><em>Com imagem anexada.</em>" : ""),
                    "Abrir chamado", link,
                    rodape: "Aviso automático do suporte do Midia+.", categoria: "suporte-novo"), ct);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Chamado {Id} aberto, mas o aviso por e-mail à plataforma falhou", c.Id);
        }
    }

    /// <summary>Chamada pela plataforma (modo Sistema). Avisa o autor pelo sino quando algo mudou.</summary>
    public async Task<bool> AtualizarAsync(Chamado c, StatusChamado status, string? resposta, CancellationToken ct = default)
    {
        resposta = string.IsNullOrWhiteSpace(resposta) ? null : resposta.Trim();
        if (resposta?.Length > 4000) resposta = resposta[..4000];
        var mudouStatus = c.Status != status;
        var mudouResposta = c.Resposta != resposta;
        if (!mudouStatus && !mudouResposta) return false;

        c.Status = status;
        c.Resposta = resposta;
        c.AtualizadoEm = DateTime.UtcNow;

        if (c.AutorId != null)
            db.Notificacoes.Add(new Notificacao
            {
                UsuarioId = c.AutorId,
                Titulo = mudouStatus ? $"Chamado #{c.Id}: {status.Nome()}" : $"Chamado #{c.Id} respondido",
                Mensagem = c.Titulo.Length > 120 ? c.Titulo[..120] + "…" : c.Titulo,
                Tipo = status == StatusChamado.Concluido ? TipoNotificacao.AprovacaoConcluida : TipoNotificacao.Geral,
                Url = $"/Suporte/Detalhes/{c.Id}"
            });

        await db.SaveChangesAsync(ct);
        return true;
    }
}
