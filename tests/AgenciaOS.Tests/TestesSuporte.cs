using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using AgenciaOS.Models;
using AgenciaOS.Services.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AgenciaOS.Tests;

/// <summary>Guia de Suporte: abertura com imagem, isolamento entre usuários/agências e atualização pela plataforma.</summary>
[Collection("http")]
[Trait("Categoria", "Integracao")]
public class TestesSuporte(AppMultiTenant app)
{
    private static readonly byte[] Png =
        Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static async Task<HttpResponseMessage> AbrirAsync(Navegador nav, string titulo, byte[]? imagem = null, string nomeImagem = "print.png")
    {
        var token = await nav.TokenAsync("/Suporte/Novo");
        using var form = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
            { new StringContent(titulo), "Titulo" },
            { new StringContent("Seria bom poder filtrar as tarefas por responsável."), "Situacao" },
            { new StringContent("Melhoria"), "Tipo" },
        };
        if (imagem != null)
        {
            var arq = new ByteArrayContent(imagem);
            arq.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(arq, "imagem", nomeImagem);
        }
        return await nav.Http.PostAsync("/Suporte/Novo", form);
    }

    private static int IdDe(HttpResponseMessage r) =>
        int.Parse(Regex.Match(r.Headers.Location!.OriginalString, @"/Suporte/Detalhes/(\d+)").Groups[1].Value);

    [Fact]
    public async Task Cliente_abre_chamado_com_imagem_e_plataforma_e_avisada()
    {
        var emails = app.Services.GetRequiredService<EnviadorEmailMemoria>();
        var cliente = await app.LoginAsync("clientea@alpha.test");

        var r = await AbrirAsync(cliente, "Filtro por responsável", Png);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var id = IdDe(r);

        var detalhes = WebUtility.HtmlDecode(await (await cliente.GetAsync($"/Suporte/Detalhes/{id}")).Content.ReadAsStringAsync());
        Assert.Contains("Filtro por responsável", detalhes);
        var img = await cliente.GetAsync($"/Suporte/Imagem/{id}");
        Assert.Equal(HttpStatusCode.OK, img.StatusCode);
        Assert.Equal("image/png", img.Content.Headers.ContentType?.MediaType);

        Assert.Contains(emails.Enviadas, m => m.Para == AppMultiTenant.SuperEmail && m.Assunto.Contains($"#{id}"));

        using var db = app.BancoSistema(out var escopo);
        using (escopo)
        {
            var c = await db.Chamados.SingleAsync(x => x.Id == id);
            Assert.Equal(app.AgenciaAlpha, c.AgenciaId);
            Assert.Equal(StatusChamado.Aberto, c.Status);
            Assert.StartsWith($"agencies/{app.AgenciaAlpha}/support/", c.ImagemChave);
        }
    }

    [Fact]
    public async Task Imagem_falsa_ou_svg_e_recusada()
    {
        var cliente = await app.LoginAsync("clientea@alpha.test");

        var falsa = await AbrirAsync(cliente, "Imagem falsa", "MZ isto é um executável"u8.ToArray(), "print.png");
        Assert.Equal(HttpStatusCode.OK, falsa.StatusCode); // volta ao formulário com erro
        var svg = await AbrirAsync(cliente, "SVG", "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8.ToArray(), "x.svg");
        Assert.Equal(HttpStatusCode.OK, svg.StatusCode);

        using var db = app.BancoSistema(out var escopo);
        using (escopo)
            Assert.False(await db.Chamados.AnyAsync(c => c.Titulo == "Imagem falsa" || c.Titulo == "SVG"));
    }

    [Fact]
    public async Task Chamado_so_e_visto_pelo_autor_admin_da_agencia_e_plataforma()
    {
        var cliente = await app.LoginAsync("clientea@alpha.test");
        var id = IdDe(await AbrirAsync(cliente, "Chamado privado do cliente A", Png));

        var outroCliente = await app.LoginAsync("clientea2@alpha.test");
        Assert.Equal(HttpStatusCode.NotFound, (await outroCliente.GetAsync($"/Suporte/Detalhes/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outroCliente.GetAsync($"/Suporte/Imagem/{id}")).StatusCode);
        Assert.DoesNotContain("Chamado privado do cliente A", await (await outroCliente.GetAsync("/Suporte")).Content.ReadAsStringAsync());

        var adminBeta = await app.LoginAsync("admin@beta.test");
        Assert.Equal(HttpStatusCode.NotFound, (await adminBeta.GetAsync($"/Suporte/Detalhes/{id}")).StatusCode);

        var adminAlpha = await app.LoginAsync("admin@alpha.test");
        Assert.Contains("Chamado privado do cliente A", await (await adminAlpha.GetAsync("/Suporte")).Content.ReadAsStringAsync());

        // Usuário de agência não entra no painel da plataforma
        var painel = await adminAlpha.GetAsync($"/Plataforma/Chamado/{id}");
        Assert.NotEqual(HttpStatusCode.OK, painel.StatusCode);
    }

    [Fact]
    public async Task Plataforma_atualiza_status_e_autor_e_notificado()
    {
        var cliente = await app.LoginAsync("clientea@alpha.test");
        var id = IdDe(await AbrirAsync(cliente, "Chamado para responder"));

        var super = await app.LoginAsync(AppMultiTenant.SuperEmail);
        Assert.Contains("Chamado para responder", await (await super.GetAsync("/Plataforma/Chamados")).Content.ReadAsStringAsync());
        var r = await super.PostFormAsync($"/Plataforma/AtualizarChamado/{id}", $"/Plataforma/Chamado/{id}",
            new() { ["status"] = "Concluido", ["resposta"] = "Entrou na próxima versão!" });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);

        var detalhes = WebUtility.HtmlDecode(await (await cliente.GetAsync($"/Suporte/Detalhes/{id}")).Content.ReadAsStringAsync());
        Assert.Contains("Entrou na próxima versão!", detalhes);
        Assert.Contains("Concluído", detalhes);

        using var db = app.BancoSistema(out var escopo);
        using (escopo)
        {
            var c = await db.Chamados.SingleAsync(x => x.Id == id);
            Assert.Equal(StatusChamado.Concluido, c.Status);
            Assert.True(await db.Notificacoes.AnyAsync(n => n.UsuarioId == c.AutorId && n.Url == $"/Suporte/Detalhes/{id}"));
        }

        // Quem abriu não consegue mudar o status
        var tentativa = await cliente.PostFormAsync($"/Plataforma/AtualizarChamado/{id}", "/Suporte/Novo", new() { ["status"] = "Aberto" });
        Assert.NotEqual(HttpStatusCode.OK, tentativa.StatusCode);
        using var db2 = app.BancoSistema(out var escopo2);
        using (escopo2)
            Assert.Equal(StatusChamado.Concluido, (await db2.Chamados.SingleAsync(x => x.Id == id)).Status);
    }
}

[Collection("http")]
[Trait("Categoria", "Integracao")]
public class TestesLoginTokenVencido(AppMultiTenant app)
{
    [Fact]
    public async Task Login_com_token_de_outra_sessao_volta_ao_login_com_aviso_em_vez_de_400()
    {
        var nav = new Navegador(app.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true }));
        var r = await nav.Http.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = "admin@alpha.test", ["Senha"] = AppMultiTenant.Senha, ["__RequestVerificationToken"] = "token-invalido"
        }));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("/Account/Login", r.Headers.Location!.OriginalString);
        Assert.False(r.Headers.TryGetValues("Set-Cookie", out var c) && c.Any(x => x.StartsWith(".AspNetCore.Identity.Application")));
    }
}
